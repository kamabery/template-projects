using System.Diagnostics;
using System.Text;
using AutoFixture.Xunit2;
using Microsoft.Extensions.DependencyInjection;
using template.events.Contracts;
using template.events.Messaging;
using template.events.tests.Infrastructure;
using Wolverine;

namespace template.events.tests.Messaging;

[Trait(TestCategories.Category, TestCategories.Unit)]
public class CloudEventDispatcherTests
{
    private const string Trace = "0af7651916cd43dd8448eb211c80319c";

    private readonly RecordingHandler handler = new();

    [Theory, AutoData]
    public async Task A_published_event_reaches_its_handler_with_its_context(WidgetCompletedV1 sent)
    {
        var envelope = new Envelope(sent) { CorrelationId = "corr" };

        await DispatchAsync(new CloudEventSerializer().Write(envelope));

        handler.Data.ShouldBe(sent);
        handler.Context!.Id.ShouldBe(envelope.Id.ToString());
        handler.Context.CorrelationId.ShouldBe("corr");
    }

    [Theory, AutoData]
    public async Task The_consumer_span_continues_the_producers_trace_and_names_the_event(WidgetCompletedV1 sent)
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == CloudEventDispatcher.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        var envelope = new Envelope(sent) { ParentId = $"00-{Trace}-b7ad6b7169203331-01" };

        await DispatchAsync(new CloudEventSerializer().Write(envelope));

        handler.Span!.TraceId.ToString().ShouldBe(Trace);
        handler.Span.Kind.ShouldBe(ActivityKind.Consumer);
        handler.Span.GetTagItem("cloudevents.event_id").ShouldBe(envelope.Id.ToString());
        handler.Span.GetTagItem("cloudevents.event_type").ShouldBe("widget.completed.v1");
        handler.Span.GetTagItem("cloudevents.event_source").ShouldBe(CloudEventTypes.WidgetCompletedV1.Source);
    }

    [Theory]
    [InlineData("""{ "specversion": "1.0", "id": "1", "source": "/x", "type": "other.v1", "data": {} }""", "other.v1")]
    [InlineData("""{ "specversion": "1.0", "source": "/x", "type": "widget.completed.v1", "data": {} }""", "not a CloudEvent")]
    [InlineData("""{ "specversion": "1.0", "id": "1", "source": "/x", "type": "widget.completed.v1", "data": { "name": "no id" } }""", "data")]
    [InlineData("not json", "not a CloudEvent")]
    public async Task An_event_that_can_never_be_read_is_refused(string body, string reason)
    {
        var refusal = await Should.ThrowAsync<InvalidCloudEventException>(() => DispatchAsync(Encoding.UTF8.GetBytes(body)));

        refusal.Message.ShouldContain(reason);
        handler.Data.ShouldBeNull();
    }

    private async Task DispatchAsync(byte[] body)
    {
        await using var services = new ServiceCollection()
            .AddSingleton<ICloudEventHandler<WidgetCompletedV1>>(handler)
            .BuildServiceProvider();

        await new CloudEventDispatcher(services).DispatchAsync(body, CancellationToken.None);
    }

    private sealed class RecordingHandler : ICloudEventHandler<WidgetCompletedV1>
    {
        public WidgetCompletedV1? Data { get; private set; }
        public EventContext? Context { get; private set; }
        public Activity? Span { get; private set; }

        public Task HandleAsync(WidgetCompletedV1 data, EventContext context, CancellationToken cancellationToken)
        {
            (Data, Context, Span) = (data, context, Activity.Current);
            return Task.CompletedTask;
        }
    }
}
