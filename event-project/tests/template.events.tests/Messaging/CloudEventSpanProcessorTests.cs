using System.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Trace;
using template.events.Contracts;
using template.events.Messaging;
using template.events.tests.Infrastructure;

namespace template.events.tests.Messaging;

/// <summary>Wolverine's own send span, as it tags it, and what the processor adds to it.</summary>
[Trait(TestCategories.Category, TestCategories.Unit)]
public class CloudEventSpanProcessorTests
{
    private const string EventId = "08df5ae9-1e9e-ec38-3c9c-0fca2e850000";

    [Fact]
    public void Sending_an_integration_event_names_it_on_the_producer_span()
    {
        var span = Run(ActivityKind.Producer, "widget.completed.v1");

        span.GetTagItem("cloudevents.event_id").ShouldBe(EventId);
        span.GetTagItem("cloudevents.event_type").ShouldBe("widget.completed.v1");
        span.GetTagItem("cloudevents.event_source").ShouldBe(CloudEventTypes.WidgetCompletedV1.Source);
    }

    [Theory]
    [InlineData(ActivityKind.Producer, "SomethingInternal")]
    [InlineData(ActivityKind.Internal, "widget.completed.v1")]
    public void Any_other_span_is_left_alone(ActivityKind kind, string messageType) =>
        Run(kind, messageType).GetTagItem("cloudevents.event_id").ShouldBeNull();

    private static Activity Run(ActivityKind kind, string messageType)
    {
        using var source = new ActivitySource($"Wolverine.{Guid.NewGuid()}");
        using var provider = Sdk.CreateTracerProviderBuilder()
            .AddSource(source.Name)
            .AddProcessor(new CloudEventSpanProcessor())
            .Build();

        var span = source.StartActivity("send", kind)!;
        span.SetTag("messaging.message_id", EventId);
        span.SetTag("messaging.message_type", messageType);
        span.Stop();
        return span;
    }
}
