namespace template.events.Messaging;

/// <summary>Handles one integration event type, whichever broker delivered it.</summary>
public interface ICloudEventHandler<in T>
{
    Task HandleAsync(T data, EventContext context, CancellationToken cancellationToken);
}
