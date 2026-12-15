using System.Net;
using Azure;
using Azure.Identity;
using Microsoft.Extensions.Configuration;
using template.events.Contracts;
using Wolverine;
using Wolverine.AzureServiceBus;
using Wolverine.ErrorHandling;

namespace template.events.Messaging;

/// <summary>
/// The one place that decides how <see cref="WidgetCompletedV1"/> leaves the events service.
/// </summary>
/// <remarks>
/// <para>Store-agnostic, so it lives in shared/ and compiles into all three hosts: the transport is
/// the same whether the outbox behind it is Marten's, Polecat's or Fisher's. Each host's
/// Program.cs calls it once.</para>
/// <para><c>Events:Transport</c> is read the same way <c>Database:Provider</c> is - one
/// configuration value decides the shape of the run, and both branches are live code rather than
/// scaffolding conditionals.</para>
/// <list type="bullet">
/// <item><c>local</c>, the default under <c>aspire run</c>: durable local queues, backed by the event
/// store's own outbox tables, and <c>WidgetCompletedV1Handler</c> consumes in-process. No broker and
/// no extra containers, which is what keeps the sqlite branch free of Docker.</item>
/// <item><c>http</c> and <c>eventgrid</c>: the same durable queue, and then
/// <see cref="IntegrationEventForwarder{T}"/> sends the event to <c>Events:Endpoint</c> - a consumer's
/// endpoint, or the environment's Event Grid topic.</item>
/// <item><c>azureservicebus</c>, the default once deployed: published to the widget-completed queue,
/// where the Azure Function in template.events.functions consumes it and scales with queue length.
/// The outbox still holds the message until Service Bus acknowledges it.</item>
/// </list>
/// <para>This service publishes and deliberately does NOT listen on widget-completed. The Function is
/// the queue's only consumer; a Wolverine listener here would compete with it for messages, and each
/// would see roughly half of them.</para>
/// </remarks>
public static class ServiceBusTransport
{
    private static readonly TimeSpan[] Backoff = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5)];

    public static void UseConfiguredTransport(this WolverineOptions options, IConfiguration configuration)
    {
        // An ICloudEventHandler is the transport's to call. Wolverine would find one by its name and
        // consume the event itself, before it had been published anywhere.
        options.Discovery.CustomizeHandlerDiscovery(query => query.Excludes.WithCondition(
            "Integration event handlers, which CloudEventDispatcher calls",
            type => type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICloudEventHandler<>))));

        // Wolverine's nodes check on each other every few seconds, and each check would be a root trace in
        // Application Insights (specs/events-telemetry.md, E8).
        options.Durability.NodeAssignmentHealthCheckTracingEnabled = false;

        var transport = configuration["Events:Transport"] ?? "local";

        if (!transport.Equals("azureservicebus", StringComparison.OrdinalIgnoreCase))
        {
            options.Policies.UseDurableLocalQueues();

            foreach (var type in CloudEventTypes.All)
            {
                options.Discovery.IncludeType(typeof(IntegrationEventForwarder<>).MakeGenericType(type.ClrType));
            }

            // As patient as Wolverine's own broker senders: a broker that is down, or a role that has
            // not reached it yet, holds the event in the outbox. A refusal no retry can fix does not.
            options.OnException<HttpRequestException>(e => e.StatusCode is null or >= HttpStatusCode.InternalServerError)
                .ScheduleRetryIndefinitely(Backoff);
            options.OnException<RequestFailedException>(e => e.Status is not (400 or 413))
                .ScheduleRetryIndefinitely(Backoff);
            return;
        }

        // Deployed, IaC/containerapp.events.tf names the namespace and the container app's managed
        // identity (AZURE_CLIENT_ID) signs in, so there is no connection string or SAS key to carry.
        // Under the AppHost, the emulator's connection string arrives under its resource name.
        var fullyQualifiedNamespace = configuration["AzureServiceBus:FullyQualifiedNamespace"];

        if (string.IsNullOrWhiteSpace(fullyQualifiedNamespace))
        {
            // Not UseAzureServiceBusEmulator(): it assumes fixed ports, and the AppHost may publish the
            // emulator on others. Nothing is provisioned either, since that needs the emulator's
            // management port; the AppHost has already declared the queues.
            options.UseAzureServiceBus(configuration.GetConnectionString("servicebus")
                    ?? throw new InvalidOperationException(
                        "Events:Transport is azureservicebus, with neither AzureServiceBus:FullyQualifiedNamespace nor ConnectionStrings:servicebus set."))
                .SystemQueuesAreEnabled(false);
        }
        else
        {
            // Declares the queue if it is not already there. Terraform declares it too, so this is belt
            // and braces - and it is why the identity holds Data Owner rather than Sender. Drop
            // AutoProvision and the role together, or not at all.
            options.UseAzureServiceBus(fullyQualifiedNamespace, new DefaultAzureCredential()).AutoProvision();
        }

        // Every event the spec declares, each on its own channel, as a CloudEvent. Adding an event to
        // events/asyncapi.yaml routes it here with no change to this file.
        foreach (var type in CloudEventTypes.All)
        {
            options.Publish(publish =>
            {
                publish.Message(type.ClrType);
                publish.ToAzureServiceBusQueue(type.Channel).DefaultSerializer(new CloudEventSerializer());
            });
        }
    }
}
