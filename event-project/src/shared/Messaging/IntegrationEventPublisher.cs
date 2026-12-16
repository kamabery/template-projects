using System.Diagnostics;

namespace template.events.Messaging;

/// <summary>
/// Puts an event in its envelope and hands it to the configured transport, inside a producer span the
/// event carries as its <c>traceparent</c> - so whoever consumes it continues the same trace.
/// </summary>
public sealed class IntegrationEventPublisher(ICloudEventTransport transport) : IIntegrationEventPublisher
{
    public async Task PublishAsync<T>(T data, EventContext context, CancellationToken cancellationToken) where T : notnull
    {
        var type = CloudEventFactory.TypeOf(data);

        using var span = CloudEventDispatcher.Source.StartActivity($"{type.Type} publish", ActivityKind.Producer);
        span?.SetTag("cloudevents.event_id", context.Id);
        span?.SetTag("cloudevents.event_type", type.Type);
        span?.SetTag("cloudevents.event_source", type.Source);

        var traced = span is null ? context : context with { TraceParent = span.Id, TraceState = span.TraceStateString };

        await transport.SendAsync(CloudEventFactory.Create(data, traced), type.Channel, cancellationToken);
    }
}
