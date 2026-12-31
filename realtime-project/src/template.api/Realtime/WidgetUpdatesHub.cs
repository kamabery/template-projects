using Microsoft.AspNetCore.SignalR;

namespace template.api.Realtime;

/// <summary>What a browser is told: which Widget changed and how, never the Widget itself.</summary>
/// <remarks>The client refetches through the API, so contracts/api.openapi.json stays the only data contract.</remarks>
public sealed record WidgetChange(int Id, string Change);

public interface IWidgetUpdatesClient
{
    Task WidgetChanged(WidgetChange change);
}

/// <summary>
/// Server to browser only: it has no method a client can call. Open to anyone, as reads are, because a message carries
/// nothing the public list does not.
/// </summary>
public sealed class WidgetUpdatesHub : Hub<IWidgetUpdatesClient>;
