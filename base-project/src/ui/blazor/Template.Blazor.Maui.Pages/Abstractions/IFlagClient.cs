namespace Template.Blazor.Maui.Pages.Abstractions;

/// <summary>
/// Feature flags for the UI (docs/FLAGS.md): the server evaluates them (<c>GET /api/flags</c>), so the browser and the
/// MAUI app never reach the flag store. Name the key as a literal at the call site, as
/// <c>IsEnabledAsync("widgets.low-stock-filter")</c>: <c>factory check flags</c> finds flags by that spelling.
/// </summary>
public interface IFlagClient
{
    /// <summary>Whether <paramref name="key"/> is on for this caller. Off when the API cannot say.</summary>
    Task<bool> IsEnabledAsync(string key, CancellationToken cancellationToken = default);
}
