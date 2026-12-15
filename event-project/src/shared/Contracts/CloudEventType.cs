namespace template.events.Contracts;

/// <summary>One event type of events/asyncapi.yaml, as <c>CloudEventTypes.All</c> lists them.</summary>
public sealed record CloudEventType(Type ClrType, string Type, string Source, string DataSchema, string Channel);
