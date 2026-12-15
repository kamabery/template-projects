namespace template.events.Messaging;

/// <summary>Publishes an integration event, whichever broker carries it.</summary>
/// <remarks>
/// For code with no outbox of its own: the Function, and an <see cref="ICloudEventHandler{T}"/> that
/// answers one event with the next. A command handler returns its event instead, and the outbox
/// publishes it once the transaction has committed.
/// </remarks>
public interface IIntegrationEventPublisher
{
    Task PublishAsync<T>(T data, EventContext context, CancellationToken cancellationToken) where T : notnull;
}
