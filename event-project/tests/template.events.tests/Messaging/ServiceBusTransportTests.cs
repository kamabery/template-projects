using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using template.events.Messaging;
using template.events.Contracts;
using template.events.tests.Infrastructure;
using Wolverine;
using Wolverine.AzureServiceBus;
using Wolverine.Runtime;

namespace template.events.tests.Messaging;

/// <summary>
/// Guards the one rule about the queue that fails silently: the events service must not consume it.
/// </summary>
/// <remarks>
/// The Azure Function is widget-completed's consumer. A Wolverine listener in the events service
/// would be a second competing consumer, and each would quietly receive about half the messages -
/// nothing errors, the Function just stops seeing some of them.
/// </remarks>
[Trait(TestCategories.Category, TestCategories.Unit)]
public class ServiceBusTransportTests
{
    [Fact]
    public void Service_Bus_transport_publishes_to_the_queue_and_does_not_listen_on_it()
    {
        var options = new WolverineOptions();

        options.UseConfiguredTransport(Configuration(new()
        {
            ["Events:Transport"] = "azureservicebus",
            ["AzureServiceBus:FullyQualifiedNamespace"] = "sb-test.servicebus.windows.net",
        }));

        var queue = options.Transports.GetOrCreate<AzureServiceBusTransport>()
                           .Queues[CloudEventTypes.WidgetCompletedV1.Channel];

        queue.Subscriptions.ShouldNotBeEmpty();
        queue.IsListener.ShouldBeFalse();
    }

    [Theory]
    [InlineData("local")]
    [InlineData("azureservicebus")]
    public void Wolverines_own_health_check_is_not_traced(string transport)
    {
        var options = new WolverineOptions();

        options.UseConfiguredTransport(Configuration(new()
        {
            ["Events:Transport"] = transport,
            ["AzureServiceBus:FullyQualifiedNamespace"] = "sb-test.servicebus.windows.net",
        }));

        options.Durability.NodeAssignmentHealthCheckTracingEnabled.ShouldBeFalse();
    }

    // Wolverine applies an endpoint's settings when the host starts, so this needs a started one. Its
    // external transports are stubbed: nothing connects to Service Bus.
    [Fact]
    public async Task Service_Bus_transport_writes_CloudEvents()
    {
        using var host = await Host.CreateDefaultBuilder()
            .UseWolverine(options =>
            {
                options.Discovery.DisableConventionalDiscovery();
                options.Services.DisableAllExternalWolverineTransports();
                options.UseConfiguredTransport(Configuration(new()
                {
                    ["Events:Transport"] = "azureservicebus",
                    ["AzureServiceBus:FullyQualifiedNamespace"] = "sb-test.servicebus.windows.net",
                }));
            })
            .StartAsync();

        host.Services.GetRequiredService<IWolverineRuntime>().Options.Transports
            .GetOrCreate<AzureServiceBusTransport>()
            .Queues[CloudEventTypes.WidgetCompletedV1.Channel]
            .DefaultSerializer.ShouldBeOfType<CloudEventSerializer>();
    }

    // The AppHost publishes the emulator on whatever ports it is given and declares the queues itself.
    // Wolverine's emulator mode assumes fixed ports, and provisioning needs the management one.
    [Fact]
    public void The_AppHosts_connection_string_is_used_and_nothing_is_provisioned_over_it()
    {
        const string emulator = "Endpoint=sb://localhost:61234;SharedAccessKeyName=k;SharedAccessKey=v;UseDevelopmentEmulator=true;";
        var options = new WolverineOptions();

        options.UseConfiguredTransport(Configuration(new()
        {
            ["Events:Transport"] = "azureservicebus",
            ["ConnectionStrings:servicebus"] = emulator,
        }));

        var transport = options.Transports.GetOrCreate<AzureServiceBusTransport>();
        transport.ConnectionString.ShouldBe(emulator);
        transport.AutoProvision.ShouldBeFalse();
        transport.SystemQueuesEnabled.ShouldBeFalse();
    }

    [Fact]
    public void Local_transport_is_the_default_and_declares_no_Service_Bus_queue()
    {
        var options = new WolverineOptions();

        options.UseConfiguredTransport(Configuration(new()));

        options.Transports.OfType<AzureServiceBusTransport>().ShouldBeEmpty();
    }

    private static IConfiguration Configuration(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}
