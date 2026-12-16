using Azure.Messaging.ServiceBus;
using Microsoft.Azure.Functions.Worker;
using template.events.Contracts;
using template.events.Messaging;

namespace template.events.functions;

/// <summary>
/// Consumes widget-completed off Azure Service Bus and hands each CloudEvent to its handler.
/// </summary>
/// <remarks>
/// <para>Deliberately an adapter and nothing more: <see cref="CloudEventDispatcher"/> reads the event
/// and picks the handler, and the unit suite covers it with no broker.</para>
/// <para>The connection name is the AppHost's resource name, <c>servicebus</c>. Aspire's Functions
/// integration injects the emulator's connection under it locally, and IaC/functions.tf sets
/// <c>servicebus__fullyQualifiedNamespace</c> plus the managed-identity settings once deployed - the
/// identity-based form, so no connection string exists in either place that matters.</para>
/// <para>An event that can never be read goes straight to the dead-letter queue, with the reason. Any
/// other throw abandons the message and Service Bus redelivers it, up to the queue's max delivery
/// count. That is at-least-once delivery, which is why a handler that does real work has to be
/// idempotent on the event's id.</para>
/// <para>Scaling: <c>maxConcurrentCalls</c> in host.json is the per-instance target. Flex
/// Consumption divides the queue length by it to decide how many instances to run, so lowering it
/// scales out sooner. 16 is the platform default, written down so the knob is visible.</para>
/// </remarks>
public sealed class WidgetCompletedV1Function(CloudEventDispatcher dispatcher)
{
    [Function(nameof(WidgetCompletedV1Function))]
    public async Task Run(
        [ServiceBusTrigger(CloudEventTypes.WidgetCompletedV1.Channel, Connection = "servicebus")] ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken cancellationToken)
    {
        try
        {
            await dispatcher.DispatchAsync(message.Body.ToMemory(), cancellationToken);
        }
        catch (InvalidCloudEventException e)
        {
            await actions.DeadLetterMessageAsync(
                message, deadLetterReason: "InvalidCloudEvent", deadLetterErrorDescription: e.Message, cancellationToken: cancellationToken);
        }
    }
}
