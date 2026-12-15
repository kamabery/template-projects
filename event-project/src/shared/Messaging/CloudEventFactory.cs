using System.Text.Json;
using CloudNative.CloudEvents;
using CloudNative.CloudEvents.SystemTextJson;
using template.events.Contracts;

namespace template.events.Messaging;

/// <summary>
/// Puts a generated contract into its CloudEvents envelope: what the type always carries comes from
/// events/asyncapi.yaml, and what this one occurrence carries comes from its context.
/// </summary>
public static class CloudEventFactory
{
    /// <summary>
    /// Strict about the payload, so a field the contract requires and the message lacks is refused
    /// rather than read as a default value.
    /// </summary>
    internal static readonly JsonSerializerOptions PayloadJson = new(JsonSerializerOptions.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    internal static readonly JsonEventFormatter Formatter = new(PayloadJson, default);

    public static CloudEvent Create(object data, EventContext context)
    {
        var type = TypeOf(data);

        var cloudEvent = new CloudEvent
        {
            Id = context.Id,
            Time = context.Time,
            Type = type.Type,
            Source = new Uri(type.Source, UriKind.RelativeOrAbsolute),
            DataSchema = new Uri(type.DataSchema),
            DataContentType = "application/json",
            Data = data,
        };

        // Extension names are lower case with no separators: the CloudEvents specification's rule.
        // A null is not set at all, so an absent value never travels.
        cloudEvent["traceparent"] = context.TraceParent;
        cloudEvent["tracestate"] = context.TraceState;
        cloudEvent["correlationid"] = context.CorrelationId;
        cloudEvent["causationid"] = context.CausationId;
        cloudEvent["tenantid"] = context.TenantId;

        return cloudEvent;
    }

    internal static CloudEventType TypeOf(object data) =>
        CloudEventTypes.All.FirstOrDefault(known => known.ClrType == data.GetType())
        ?? throw new InvalidOperationException(
            $"{data.GetType().Name} is not an integration event: events/asyncapi.yaml declares no message for it.");
}
