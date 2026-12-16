using Azure.Messaging.EventGrid;
using CloudNative.CloudEvents;

namespace template.events.Messaging;

/// <summary>Publishes to the environment's Event Grid topic, whose subscriptions decide who gets it.</summary>
public sealed class EventGridCloudEventTransport(EventGridPublisherClient topic) : ICloudEventTransport
{
    // Encoded here rather than by the client, so that every transport writes the same JSON. Event
    // Grid takes a batch, and this is a batch of one.
    public Task SendAsync(CloudEvent cloudEvent, string channel, CancellationToken cancellationToken) =>
        topic.SendEncodedCloudEventsAsync(
            CloudEventFactory.Formatter.EncodeBatchModeMessage([cloudEvent], out _), cancellationToken);
}
