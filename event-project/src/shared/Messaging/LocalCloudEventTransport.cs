using CloudNative.CloudEvents;
using Microsoft.Extensions.DependencyInjection;

namespace template.events.Messaging;

/// <summary>
/// No broker: hands each event to its handler in this process. It still goes through the wire format,
/// so an event that could not be read off a broker fails here first.
/// </summary>
public sealed class LocalCloudEventTransport(IServiceScopeFactory scopes) : ICloudEventTransport
{
    public async Task SendAsync(CloudEvent cloudEvent, string channel, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<CloudEventDispatcher>()
            .DispatchAsync(CloudEventFactory.Formatter.EncodeStructuredModeMessage(cloudEvent, out _), cancellationToken);
    }
}
