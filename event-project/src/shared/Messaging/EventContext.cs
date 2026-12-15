namespace template.events.Messaging;

/// <summary>What is true of one occurrence of an event, beside its payload.</summary>
public sealed record EventContext(
    string Id,
    DateTimeOffset Time,
    string? TraceParent = null,
    string? TraceState = null,
    string? CorrelationId = null,
    string? CausationId = null,
    string? TenantId = null);
