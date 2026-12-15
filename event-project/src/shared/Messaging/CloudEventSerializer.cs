using System.Net.Mime;
using CloudNative.CloudEvents;
using Wolverine;
using Wolverine.Runtime.Serialization;

namespace template.events.Messaging;

/// <summary>
/// Makes the body of an outgoing Wolverine message a structured-mode CloudEvent.
/// </summary>
/// <remarks>
/// Wolverine's own <c>InteropWithCloudEvents</c> is not used because it cannot write
/// <c>dataschema</c>. Publish only: this service never listens on a broker, and the consumer is not a
/// Wolverine endpoint, so reading goes through <see cref="CloudEventDispatcher"/> instead.
/// </remarks>
public sealed class CloudEventSerializer : IMessageSerializer
{
    public string ContentType => "application/cloudevents+json";

    public byte[] Write(Envelope envelope)
    {
        var context = new EventContext(
            envelope.Id.ToString(),
            envelope.SentAt,
            TraceParent: envelope.ParentId,
            CorrelationId: envelope.CorrelationId,
            CausationId: envelope.ConversationId == Guid.Empty ? null : envelope.ConversationId.ToString(),
            // "*DEFAULT*" is how Wolverine says there is no tenant.
            TenantId: envelope.TenantId == "*DEFAULT*" ? null : envelope.TenantId);

        return CloudEventFactory.Formatter
            .EncodeStructuredModeMessage(CloudEventFactory.Create(envelope.Message!, context), out ContentType _)
            .ToArray();
    }

    public byte[] WriteMessage(object message) =>
        throw new NotSupportedException("A CloudEvent needs the envelope's id and trace, not the message alone.");

    public object ReadFromData(Type messageType, Envelope envelope) => throw PublishOnly();

    public object ReadFromData(byte[] data) => throw PublishOnly();

    private static NotSupportedException PublishOnly() => new("The events service publishes to the broker and never reads from it.");
}
