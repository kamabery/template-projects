using Microsoft.Extensions.Logging;
using template.events.Contracts;
using template.events.Messaging;

namespace template.events.Handlers;

/// <summary>
/// Consumes the integration event this service publishes, whichever transport delivered it.
/// </summary>
/// <remarks>
/// <para>A stand-in for the other component that would consume this contract in a real system.
/// With no broker configured it runs in this process, after the durable local queue - so the whole
/// outbox path is still exercised, commit, store, dispatch, acknowledge - and the hop shows up as
/// its own span under the complete request in the dashboard's trace view. Under a broker the
/// Function runs it, and nothing about it changes.</para>
/// <para>Not a Wolverine handler: <see cref="CloudEventDispatcher"/> calls it on every transport. To
/// publish another event in answer, take an <see cref="IIntegrationEventPublisher"/> and give it
/// <c>context.Next(...)</c>.</para>
/// <para>Logging the fields rather than the whole message is deliberate: message bodies can carry
/// regulated data and do not belong in logs.</para>
/// </remarks>
public sealed partial class WidgetCompletedV1Handler(ILogger<WidgetCompletedV1Handler> logger) : ICloudEventHandler<WidgetCompletedV1>
{
    public Task HandleAsync(WidgetCompletedV1 data, EventContext context, CancellationToken cancellationToken)
    {
        // Queued work runs outside the request, so no filter names the entity here: the handler does.
        // A literal, not nameof(Widget): the Functions consumer links this file without the domain.
        using var scope = logger.ForEntity("Widget", data.WidgetId);

        Received(logger, data.WidgetId);
        return Task.CompletedTask;
    }

    // [LoggerMessage], not LogInformation: a scaffold's Directory.Build.props makes CA1848 an error.
    [LoggerMessage(Level = LogLevel.Information,
        Message = "Integration event widget.completed.v1 received: widget {WidgetId}.")]
    private static partial void Received(ILogger logger, Guid widgetId);
}
