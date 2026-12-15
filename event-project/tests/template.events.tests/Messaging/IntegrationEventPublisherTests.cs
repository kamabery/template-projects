using System.Diagnostics;
using AutoFixture.Xunit2;
using template.events.Contracts;
using template.events.Messaging;
using template.events.tests.Infrastructure;

namespace template.events.tests.Messaging;

[Trait(TestCategories.Category, TestCategories.Unit)]
public class IntegrationEventPublisherTests
{
    private readonly RecordingTransport transport = new();

    [Theory, AutoData]
    public async Task An_event_goes_to_its_own_channel_with_its_context(WidgetCompletedV1 data, string id)
    {
        await PublishAsync(data, new EventContext(id, FixedTimeProvider.DefaultNow, CorrelationId: "corr"));

        var (sent, channel) = await transport.Sent;
        channel.ShouldBe(CloudEventTypes.WidgetCompletedV1.Channel);
        sent.Id.ShouldBe(id);
        sent.Type.ShouldBe("widget.completed.v1");
        sent.Data.ShouldBe(data);
        sent["correlationid"].ShouldBe("corr");
    }

    [Theory, AutoData]
    public async Task The_producer_span_names_the_event_and_the_event_carries_the_span(WidgetCompletedV1 data, string id)
    {
        var spans = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == CloudEventDispatcher.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = span => { lock (spans) spans.Add(span); },
        };
        ActivitySource.AddActivityListener(listener);

        await PublishAsync(data, new EventContext(id, FixedTimeProvider.DefaultNow));

        // Other suites run beside this one and publish too, so find this event's own span.
        var producer = spans.ToArray().Single(span => span.GetTagItem("cloudevents.event_id") as string == id);
        producer.Kind.ShouldBe(ActivityKind.Producer);
        producer.OperationName.ShouldBe("widget.completed.v1 publish");
        producer.GetTagItem("cloudevents.event_type").ShouldBe("widget.completed.v1");
        producer.GetTagItem("cloudevents.event_source").ShouldBe(CloudEventTypes.WidgetCompletedV1.Source);
        (await transport.Sent).Event["traceparent"].ShouldBe(producer.Id);
    }

    private Task PublishAsync(WidgetCompletedV1 data, EventContext context) =>
        new IntegrationEventPublisher(transport).PublishAsync(data, context, CancellationToken.None);
}
