using Microsoft.Extensions.Logging;
using Template.Blazor.Maui.Pages.Abstractions;

namespace Template.Blazor.Maui.Pages.Providers;

/// <summary>
/// <see cref="IFlagClient"/> over <c>GET /api/flags</c>, asked on every call: the server caches the store (its TTL), so a
/// flag turned on reaches the next page load without an app restart.
/// </summary>
public sealed partial class ApiFlagClient(IApi api, ILogger<ApiFlagClient> logger) : IFlagClient
{
    public async Task<bool> IsEnabledAsync(string key, CancellationToken cancellationToken = default)
    {
        try
        {
            var flags = await api.GetFlags(cancellationToken);
            return flags.TryGetValue(key, out var on) && on;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Off is every flag's safe answer: the feature stays dark, the page still works.
            LogFlagsUnavailable(logger, key, ex);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Flag {FlagKey} read as off: the API could not evaluate it.")]
    private static partial void LogFlagsUnavailable(ILogger logger, string flagKey, Exception exception);
}
