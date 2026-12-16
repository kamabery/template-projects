namespace template.events.contractgen;

/// <summary>events/asyncapi.yaml, or a schema it names, cannot be turned into contracts.</summary>
public sealed class InvalidSpecException(string message) : Exception(message);
