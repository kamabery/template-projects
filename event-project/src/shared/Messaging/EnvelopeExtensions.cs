using Wolverine;

namespace template.events.Messaging;

public static class EnvelopeExtensions
{
    /// <summary>What a Wolverine envelope says about the one event inside it.</summary>
    public static EventContext ToEventContext(this Envelope envelope) => new(
        envelope.Id.ToString(),
        envelope.SentAt,
        TraceParent: envelope.ParentId,
        CorrelationId: envelope.CorrelationId,
        CausationId: envelope.ConversationId == Guid.Empty ? null : envelope.ConversationId.ToString(),
        // "*DEFAULT*" is how Wolverine says there is no tenant.
        TenantId: envelope.TenantId == "*DEFAULT*" ? null : envelope.TenantId);
}
