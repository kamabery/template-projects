using System.Text.Json;

namespace template.events.contractgen;

/// <summary>One message of the spec: its CloudEvents attributes, its channel and its payload schema.</summary>
internal sealed record EventMessage(
    string Type,
    string Source,
    string DataSchema,
    string Channel,
    string SchemaFile,
    JsonElement Schema)
{
    /// <summary>widget.completed.v1 -> WidgetCompletedV1.</summary>
    public string ClrName => string.Concat(
        Type.Split('.', '-').Select(part => char.ToUpperInvariant(part[0]) + part[1..]));
}
