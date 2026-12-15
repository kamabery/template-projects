using template.events.Contracts;
using template.events.Handlers;
using template.events.Messaging;

namespace template.events.functions;

/// <summary>Hands the event to the handler Wolverine runs in-process under the local transport.</summary>
public sealed class WidgetCompletedV1CloudEventHandler(WidgetCompletedV1Handler handler) : ICloudEventHandler<WidgetCompletedV1>
{
    public Task HandleAsync(WidgetCompletedV1 data, EventContext context, CancellationToken cancellationToken)
    {
        handler.Handle(data);
        return Task.CompletedTask;
    }
}
