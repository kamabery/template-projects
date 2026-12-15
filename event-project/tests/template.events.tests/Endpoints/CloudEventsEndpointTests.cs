using System.Net;
using System.Text;
using AutoFixture.Xunit2;
using CloudNative.CloudEvents;
using CloudNative.CloudEvents.Http;
using CloudNative.CloudEvents.SystemTextJson;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using template.events.Contracts;
using template.events.Endpoints;
using template.events.Messaging;
using template.events.tests.Infrastructure;
using template.events.tests.Messaging;

namespace template.events.tests.Endpoints;

/// <summary>The http transport and its consumer, over a real socket in this process.</summary>
[Trait(TestCategories.Category, TestCategories.Unit)]
public sealed class CloudEventsEndpointTests : IAsyncLifetime
{
    private readonly RecordingHandler handler = new();
    private readonly HttpClient http = new();
    private WebApplication app = null!;
    private Uri endpoint = null!;

    public async Task InitializeAsync()
    {
        app = await ServeAsync("http");
        endpoint = new Uri(app.Urls.Single() + CloudEventsEndpoint.Path);
    }

    public async Task DisposeAsync()
    {
        http.Dispose();
        await app.DisposeAsync();
    }

    [Theory, AutoData]
    public async Task The_http_transport_reaches_the_handler(WidgetCompletedV1 data)
    {
        await new HttpCloudEventTransport(http, endpoint).SendAsync(Event(data), "widget-completed", CancellationToken.None);

        handler.Data.ShouldBe(data);
        handler.Context!.Id.ShouldBe("evt-1");
    }

    [Theory, InlineAutoData(ContentMode.Structured), InlineAutoData(ContentMode.Binary)]
    public async Task Either_content_mode_is_read(ContentMode mode, WidgetCompletedV1 data)
    {
        var response = await http.PostAsync(endpoint, Event(data).ToHttpContent(mode, new JsonEventFormatter(System.Text.Json.JsonSerializerOptions.Web, default)));

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        handler.Data.ShouldBe(data);
    }

    [Theory]
    [InlineData("""{ "specversion": "1.0", "id": "1", "source": "/x", "type": "other.v1", "data": {} }""")]
    [InlineData("""{ "specversion": "1.0", "source": "/x", "type": "widget.completed.v1", "data": {} }""")]
    [InlineData("not json")]
    public async Task An_event_that_can_never_be_read_is_a_bad_request(string body)
    {
        var response = await http.PostAsync(endpoint, new StringContent(body, Encoding.UTF8, "application/cloudevents+json"));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        handler.Data.ShouldBeNull();
    }

    [Fact]
    public async Task A_request_that_is_no_event_at_all_is_a_bad_request() =>
        (await http.PostAsync(endpoint, new StringContent("{}", Encoding.UTF8, "application/json")))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);

    [Fact]
    public async Task The_transport_fails_when_the_consumer_refuses()
    {
        var elsewhere = new Uri(endpoint, "/nothing-here");

        await Should.ThrowAsync<HttpRequestException>(() => new HttpCloudEventTransport(http, elsewhere)
            .SendAsync(Event(new WidgetCompletedV1(Guid.NewGuid(), "a", 1)), "", CancellationToken.None));
    }

    // https://github.com/cloudevents/spec/blob/main/cloudevents/http-webhook.md#41-validation-request
    [Fact]
    public async Task The_webhook_handshake_allows_the_origin_that_asked()
    {
        var request = new HttpRequestMessage(HttpMethod.Options, endpoint);
        request.Headers.Add("WebHook-Request-Origin", "eventgrid.azure.net");

        var response = await http.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.GetValues("WebHook-Allowed-Origin").ShouldBe(["eventgrid.azure.net"]);
        response.Headers.GetValues("WebHook-Allowed-Rate").ShouldBe(["*"]);
    }

    [Fact]
    public async Task Nothing_listens_under_another_transport()
    {
        await using var other = await ServeAsync("local");

        (await http.PostAsync(other.Urls.Single() + CloudEventsEndpoint.Path, null)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private async Task<WebApplication> ServeAsync(string transport)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration["Events:Transport"] = transport;
        builder.Services.AddTransient<CloudEventDispatcher>();
        builder.Services.AddSingleton<ICloudEventHandler<WidgetCompletedV1>>(handler);

        var served = builder.Build();
        served.MapCloudEvents();
        await served.StartAsync();
        return served;
    }

    private static CloudEvent Event(WidgetCompletedV1 data) =>
        CloudEventFactory.Create(data, new EventContext("evt-1", FixedTimeProvider.DefaultNow));
}
