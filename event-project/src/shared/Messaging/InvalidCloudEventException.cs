namespace template.events.Messaging;

/// <summary>The message is not an event this service can ever read, so retrying it is pointless.</summary>
public sealed class InvalidCloudEventException(string message, Exception? inner = null) : Exception(message, inner);
