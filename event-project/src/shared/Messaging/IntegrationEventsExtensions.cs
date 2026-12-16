using Azure.Identity;
using Azure.Messaging.EventGrid;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace template.events.Messaging;

/// <summary>
/// The seam's services, for an events host and the Function alike: the dispatcher that reads events,
/// the publisher that writes them, and the transport <c>Events:Transport</c> names.
/// </summary>
public static class IntegrationEventsExtensions
{
    public static IServiceCollection AddIntegrationEvents(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddTransient<CloudEventDispatcher>();
        services.AddSingleton<IIntegrationEventPublisher, IntegrationEventPublisher>();

        var transport = configuration["Events:Transport"] ?? "local";
        switch (transport.ToLowerInvariant())
        {
            case "local":
                return services.AddSingleton<ICloudEventTransport, LocalCloudEventTransport>();

            case "http":
                services.AddHttpClient();
                return services.AddSingleton<ICloudEventTransport>(provider => new HttpCloudEventTransport(
                    provider.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(HttpCloudEventTransport)),
                    Endpoint(configuration)));

            case "eventgrid":
                return services.AddSingleton<ICloudEventTransport>(_ => new EventGridCloudEventTransport(
                    new EventGridPublisherClient(Endpoint(configuration), new DefaultAzureCredential())));

            case "azureservicebus":
                return services.AddSingleton<ICloudEventTransport>(_ => new ServiceBusCloudEventTransport(ServiceBus(configuration)));

            default:
                throw new InvalidOperationException(
                    $"Events:Transport is '{transport}'. It must be local, http, eventgrid or azureservicebus.");
        }
    }

    // The http transport's consumer, or the Event Grid topic.
    private static Uri Endpoint(IConfiguration configuration) =>
        new(configuration["Events:Endpoint"]
            ?? throw new InvalidOperationException("This Events:Transport needs Events:Endpoint, the address events are sent to."));

    // Deployed, a namespace and the managed identity; under the AppHost, the emulator's connection
    // string. The bare "servicebus" spellings are the Function trigger's own connection.
    private static ServiceBusClient ServiceBus(IConfiguration configuration) =>
        (configuration["AzureServiceBus:FullyQualifiedNamespace"] ?? configuration["servicebus:fullyQualifiedNamespace"]) is { Length: > 0 } ns
            ? new ServiceBusClient(ns, new DefaultAzureCredential())
            : new ServiceBusClient(configuration.GetConnectionString("servicebus") ?? configuration["servicebus"]
                ?? throw new InvalidOperationException("Events:Transport is azureservicebus, with no Service Bus connection configured."));
}
