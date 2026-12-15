using Wolverine;

namespace template.events.Messaging;

/// <summary>
/// Takes an integration event off the outbox's durable queue and publishes it through the seam, so
/// nothing is sent until the transaction that raised it has committed.
/// </summary>
/// <remarks>
/// The Wolverine handler for every event type on every transport but Service Bus, which Wolverine
/// speaks itself. <see cref="ServiceBusTransport"/> registers one per event in events/asyncapi.yaml.
/// </remarks>
public sealed class IntegrationEventForwarder<T>(IIntegrationEventPublisher publisher) where T : notnull
{
    public Task HandleAsync(T data, Envelope envelope, CancellationToken cancellationToken) =>
        publisher.PublishAsync(data, envelope.ToEventContext(), cancellationToken);
}
