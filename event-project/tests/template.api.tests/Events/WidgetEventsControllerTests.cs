using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using template.api.tests.Infrastructure;

namespace template.api.tests.Events;

/// <summary>
/// The API is the only way in to the events service, whose ingress is internal. A stand-in for that
/// service runs in this process and records what reaches it.
/// </summary>
[Trait(TestCategories.Category, TestCategories.Integration)]
public sealed class WidgetEventsControllerTests : IAsyncLifetime
{
    private static readonly Guid Id = Guid.NewGuid();

    private readonly ApiFactory factory = new();
    private readonly List<string> received = [];
    private WebApplication events = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        events = builder.Build();
        events.Run(async context =>
        {
            var body = await new StreamReader(context.Request.Body).ReadToEndAsync();
            received.Add($"{context.Request.Method} {context.Request.Path} {context.Request.ContentType} {body} trace={context.Request.Headers.TraceParent.Count > 0}");
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            await context.Response.WriteAsJsonAsync(new { from = "events" });
        });
        await events.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await events.DisposeAsync();
        await factory.DisposeAsync();
    }

    [Fact]
    public async Task A_create_reaches_the_events_service_and_its_answer_comes_back()
    {
        var response = await Client(events.Urls.Single()).PostAsync("/events/widgets",
            new StringContent("""{"name":"Sprocket"}""", System.Text.Encoding.UTF8, "application/json"));

        received.ShouldHaveSingleItem().ShouldStartWith("""POST /widgets application/json; charset=utf-8 {"name":"Sprocket"}""");
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadFromJsonAsync<Dictionary<string, string>>())!["from"].ShouldBe("events");
    }

    [Fact]
    public async Task A_complete_and_a_read_go_to_the_widget_they_name()
    {
        var client = Client(events.Urls.Single());

        await client.PostAsync($"/events/widgets/{Id}/complete", null);
        await client.GetAsync($"/events/widgets/{Id}");

        received[0].ShouldStartWith($"POST /widgets/{Id}/complete ");
        received[1].ShouldStartWith($"GET /widgets/{Id} ");
    }

    // The events service's other routes - the event receiver above all - stay internal.
    [Fact]
    public async Task Only_the_widget_routes_are_forwarded()
    {
        (await Client(events.Urls.Single()).PostAsync("/events/integration-events", null))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);

        received.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_write_needs_sign_in_once_the_API_has_it()
    {
        var response = await Client(events.Urls.Single(), authority: "https://login.example.test/realms/app")
            .PostAsync("/events/widgets", JsonContent.Create(new { name = "Sprocket" }));

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        received.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null, HttpStatusCode.ServiceUnavailable)]
    [InlineData("http://127.0.0.1:1", HttpStatusCode.BadGateway)]
    public async Task An_events_service_that_is_not_there_is_said_so(string? address, HttpStatusCode expected) =>
        (await Client(address).GetAsync($"/events/widgets/{Id}")).StatusCode.ShouldBe(expected);

    private HttpClient Client(string? address, string? authority = null) => factory.WithWebHostBuilder(builder =>
    {
        if (address is not null) builder.UseSetting("Services:events", address);
        if (authority is not null) builder.UseSetting("Auth:Authority", authority);
    }).CreateClient();
}
