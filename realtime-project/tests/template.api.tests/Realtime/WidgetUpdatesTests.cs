using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using template.api.Realtime;
using template.api.tests.Infrastructure;
using template.data;

namespace template.api.tests.Realtime;

/// <summary>The one write that triggers a live update, and the switch that maps the hub.</summary>
[Trait(TestCategories.Category, TestCategories.Integration)]
public sealed class WidgetUpdatesTests : IAsyncLifetime
{
    private readonly ApiFactory factory = new();
    private readonly IWidgetUpdatesClient browsers = Substitute.For<IWidgetUpdatesClient>();
    private int id;

    public Task InitializeAsync() => factory.WithWidgetsAsync(async widgets =>
        id = (await widgets.AddAsync(new Widget { Name = "Sprocket", Quantity = 1, UpdatedOn = new DateOnly(2020, 1, 1) })).Id);

    public async Task DisposeAsync() => await factory.DisposeAsync();

    [Fact]
    public async Task A_change_is_saved_and_every_browser_is_told_which_one()
    {
        var response = await Put(id, 7);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var saved = await Saved();
        saved.Quantity.ShouldBe(7);
        saved.UpdatedOn.ShouldBe(DateOnly.FromDateTime(DateTime.Now)); // the seeder's clock
        await browsers.Received(1).WidgetChanged(new WidgetChange(id, "updated"));
    }

    [Fact]
    public async Task A_send_that_fails_does_not_fail_the_write()
    {
        browsers.WidgetChanged(Arg.Any<WidgetChange>()).ThrowsAsync(new IOException("no backplane"));

        (await Put(id, 7)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await Saved()).Quantity.ShouldBe(7);
    }

    [Fact]
    public async Task A_missing_widget_is_a_404_problem_and_nobody_is_told()
    {
        var response = await Put(0, 7);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        browsers.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_negative_quantity_is_refused()
    {
        (await Put(id, -1)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        (await Saved()).Quantity.ShouldBe(1);
        browsers.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_body_without_a_quantity_is_refused_rather_than_read_as_zero()
    {
        var response = await factory.CreateClient().PutAsJsonAsync($"/Widgets/{id}/quantity", new { qty = 7 });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await Saved()).Quantity.ShouldBe(1);
    }

    [Fact]
    public async Task The_write_needs_sign_in_once_the_API_has_it()
    {
        (await Put(id, 7, ("Auth:Authority", "https://login.example.test/realms/app"))).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        browsers.ReceivedCalls().ShouldBeEmpty();
    }

    // Off by default is what a deployed API gets: Static Web Apps does not proxy WebSockets.
    [Theory]
    [InlineData(null, HttpStatusCode.NotFound)]
    [InlineData("false", HttpStatusCode.NotFound)]
    [InlineData("true", HttpStatusCode.OK)]
    public async Task The_hub_is_there_only_when_it_is_turned_on(string? enabled, HttpStatusCode expected)
    {
        var client = factory.WithWebHostBuilder(builder =>
        {
            if (enabled is not null) builder.UseSetting("Realtime:Enabled", enabled);
        }).CreateClient();

        (await client.PostAsync("/api/hubs/widgets/negotiate?negotiateVersion=1", null)).StatusCode.ShouldBe(expected);
    }

    private Task<HttpResponseMessage> Put(int target, int quantity, params (string Key, string Value)[] settings) =>
        factory.WithWebHostBuilder(builder =>
        {
            foreach (var (key, value) in settings) builder.UseSetting(key, value);
            builder.ConfigureTestServices(services =>
            {
                var hub = Substitute.For<IHubContext<WidgetUpdatesHub, IWidgetUpdatesClient>>();
                hub.Clients.All.Returns(browsers);
                services.AddSingleton(hub);
            });
        }).CreateClient().PutAsJsonAsync($"/Widgets/{target}/quantity", new { quantity });

    private async Task<Widget> Saved()
    {
        Widget? saved = null;
        await factory.WithWidgetsAsync(async widgets => saved = await widgets.GetByIdAsync(id));
        return saved!;
    }
}
