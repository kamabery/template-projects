using CloudNative.CloudEvents;
using CloudNative.CloudEvents.Http;

namespace template.events.Messaging;

/// <summary>
/// Posts each event to a consumer's endpoint, with the CloudEvents HTTP binding. What
/// <c>Events:Transport=http</c> runs locally, where Event Grid has no emulator.
/// </summary>
public sealed class HttpCloudEventTransport(HttpClient http, Uri endpoint) : ICloudEventTransport
{
    public async Task SendAsync(CloudEvent cloudEvent, string channel, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsync(
            endpoint, cloudEvent.ToHttpContent(ContentMode.Structured, CloudEventFactory.Formatter), cancellationToken);

        response.EnsureSuccessStatusCode();
    }
}
