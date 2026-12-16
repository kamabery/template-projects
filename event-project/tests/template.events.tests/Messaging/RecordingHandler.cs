using System.Diagnostics;
using template.events.Contracts;
using template.events.Messaging;

namespace template.events.tests.Messaging;

/// <summary>Public, and named as Wolverine's handlers are, so that only a rule keeps Wolverine from running it.</summary>
public sealed class RecordingHandler : ICloudEventHandler<WidgetCompletedV1>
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
