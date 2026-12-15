using System.Diagnostics;
using OpenTelemetry;
using template.events.Contracts;

namespace template.events.Messaging;

/// <summary>
/// Puts the CloudEvents attributes on the span Wolverine sends an integration event under, so the
/// producer names the event exactly as <see cref="CloudEventDispatcher"/>'s consumer span does.
/// </summary>
/// <remarks>
/// Wolverine tags that span itself: the message id is the event's id, and the message type is its
/// CloudEvents type. Register it before AddServiceDefaults - processors run in order, and the
/// exporters must see the finished span.
/// </remarks>
public sealed class CloudEventSpanProcessor : BaseProcessor<Activity>
{
    public override void OnEnd(Activity span)
    {
        if (span.Kind != ActivityKind.Producer
            || CloudEventTypes.All.FirstOrDefault(known => known.Type == span.GetTagItem("messaging.message_type") as string) is not { } type)
        {
            return;
        }

        span.SetTag("cloudevents.event_id", span.GetTagItem("messaging.message_id"));
        span.SetTag("cloudevents.event_type", type.Type);
        span.SetTag("cloudevents.event_source", type.Source);
    }
}
