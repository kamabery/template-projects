using AutoFixture.Xunit2;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using template.events.Contracts;
using template.events.Messaging;
using template.events.tests.Infrastructure;
using Wolverine;

namespace template.events.tests.Messaging;

/// <summary>Events:Transport decides where an event goes; no other code changes with it.</summary>
[Trait(TestCategories.Category, TestCategories.Unit)]
public class IntegrationEventsTests
{
    [Theory]
    [InlineData(null, typeof(LocalCloudEventTransport))]
    [InlineData("local", typeof(LocalCloudEventTransport))]
    [InlineData("http", typeof(HttpCloudEventTransport))]
    [InlineData("eventgrid", typeof(EventGridCloudEventTransport))]
    [InlineData("AzureServiceBus", typeof(ServiceBusCloudEventTransport))]
    public async Task The_setting_picks_the_transport(string? setting, Type transport)
    {
        await using var services = new ServiceCollection().AddIntegrationEvents(Configuration(setting)).BuildServiceProvider();

        services.GetRequiredService<ICloudEventTransport>().ShouldBeOfType(transport);
        services.GetRequiredService<IIntegrationEventPublisher>().ShouldNotBeNull();
    }

    [Fact]
    public void An_unknown_transport_is_refused_by_name() =>
        Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddIntegrationEvents(Configuration("kafka")))
            .Message.ShouldContain("kafka");

    // Wolverine would otherwise find RecordingHandler by its name and run it beside the transport.
    [Theory]
    [InlineAutoData("local")]
    [InlineAutoData("http")]
    [InlineAutoData("eventgrid")]
    public async Task An_event_from_the_outbox_goes_out_through_the_transport_only(string setting, WidgetCompletedV1 data)
    {
        var transport = new RecordingTransport();
        var handler = new RecordingHandler();
        using var host = await Host.CreateDefaultBuilder()
            .UseWolverine(options =>
            {
                options.ApplicationAssembly = typeof(IntegrationEventsTests).Assembly;
                options.UseConfiguredTransport(Configuration(setting));
                options.Services.AddIntegrationEvents(Configuration(setting));
                options.Services.AddSingleton<ICloudEventTransport>(transport);
                options.Services.AddSingleton(handler);
            })
            .StartAsync();

        await host.MessageBus().PublishAsync(data);

        var (sent, channel) = await transport.Sent;
        sent.Data.ShouldBe(data);
        channel.ShouldBe("widget-completed");
        handler.Data.ShouldBeNull();
    }

    private static IConfiguration Configuration(string? transport) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Events:Transport"] = transport,
            ["Events:Endpoint"] = "https://events.example/integration-events",
            ["AzureServiceBus:FullyQualifiedNamespace"] = "sb-test.servicebus.windows.net",
        }).Build();
}
