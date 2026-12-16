using CloudNative.CloudEvents;

namespace template.events.Messaging;

/// <summary>Carries a finished CloudEvent to one broker. A new broker is one of these, and nothing else.</summary>
public interface ICloudEventTransport
{
    /// <param name="channel">The event's channel in events/asyncapi.yaml, for a broker that addresses by queue.</param>
    Task SendAsync(CloudEvent cloudEvent, string channel, CancellationToken cancellationToken);
}
