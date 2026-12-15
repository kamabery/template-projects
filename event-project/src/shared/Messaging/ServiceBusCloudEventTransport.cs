using System.Collections.Concurrent;
using Azure.Messaging.ServiceBus;
using CloudNative.CloudEvents;

namespace template.events.Messaging;

/// <summary>Sends each event to its channel's queue, for the code that has no Wolverine outbox: the Function.</summary>
public sealed class ServiceBusCloudEventTransport(ServiceBusClient client) : ICloudEventTransport
{
    private readonly ConcurrentDictionary<string, ServiceBusSender> senders = new();

    public Task SendAsync(CloudEvent cloudEvent, string channel, CancellationToken cancellationToken)
    {
        var body = CloudEventFactory.Formatter.EncodeStructuredModeMessage(cloudEvent, out _);

        return senders.GetOrAdd(channel, client.CreateSender).SendMessageAsync(
            // The event's own id, so a queue with duplicate detection drops a redelivery's copy.
            new ServiceBusMessage(body) { MessageId = cloudEvent.Id, ContentType = "application/cloudevents+json" },
            cancellationToken);
    }
}
