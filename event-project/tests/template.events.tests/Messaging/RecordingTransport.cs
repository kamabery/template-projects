using CloudNative.CloudEvents;
using template.events.Messaging;

namespace template.events.tests.Messaging;

public sealed class RecordingTransport : ICloudEventTransport
{
    private readonly TaskCompletionSource<(CloudEvent Event, string Channel)> sent = new();

    public Task<(CloudEvent Event, string Channel)> Sent => sent.Task.WaitAsync(TimeSpan.FromSeconds(20));

    public Task SendAsync(CloudEvent cloudEvent, string channel, CancellationToken cancellationToken)
    {
        sent.TrySetResult((cloudEvent, channel));
        return Task.CompletedTask;
    }
}
