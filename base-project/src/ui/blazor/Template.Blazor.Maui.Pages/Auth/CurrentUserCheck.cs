using Microsoft.Extensions.Logging;

namespace Template.Blazor.Maui.Pages.Auth;

/// <summary>
/// Asks the API who is signed in (<c>GET api/me</c>) once per sign-in, with the access token, so a
/// sign-in that reached the app is proven to reach the API too.
/// </summary>
/// <remarks>
/// <para>
/// The deploy's sign-in check signs in on the preview and waits for this request to answer 200. A
/// token the API does not accept (wrong audience, wrong issuer) shows up here as a 401, where the
/// list page alone would only show its sign-in prompt again.
/// </para>
/// <para>
/// Sent through an HTTP client registered beside the generated one, with the same base address and
/// the same <c>configureApi</c> pipeline, so the web host's bearer-token handler adds the token. Not
/// the generated <c>GetCurrentUser</c>: that asks for <c>/me</c>, and the check names <c>/api/me</c>,
/// which the API serves too (<c>UsePathBase("/api")</c>).
/// </para>
/// <para>
/// Only the web host calls it, from its <c>WebSignIn</c>; with sign-in off nothing does. Whatever
/// the answer, nothing changes: a failed call never signs anyone out or breaks the page.
/// </para>
/// </remarks>
public sealed partial class CurrentUserCheck(HttpClient http, ILogger<CurrentUserCheck> logger)
{
    private bool _asked;

    /// <summary>Tell it the sign-in state each time it is learned; it asks once per sign-in.</summary>
    public async Task SignInStateChangedAsync(bool? isSignedIn)
    {
        if (isSignedIn != true)
        {
            // Signed out (or not known yet): the next sign-in asks again.
            if (isSignedIn == false) _asked = false;
            return;
        }

        if (_asked) return;
        _asked = true;

        try
        {
            using var response = await http.GetAsync(MeAddress(http.BaseAddress));
            if (!response.IsSuccessStatusCode) LogRefused(logger, (int)response.StatusCode);
        }
        catch (Exception ex)
        {
            LogUnreachable(logger, ex);
        }
    }

    // Appended, not resolved: a base address with a path and no trailing slash would lose its last
    // segment to a relative "api/me".
    private static Uri MeAddress(Uri? baseAddress) => baseAddress is null
        ? new Uri("api/me", UriKind.Relative)
        : new Uri(baseAddress.AbsoluteUri.TrimEnd('/') + "/api/me");

    [LoggerMessage(Level = LogLevel.Warning, Message = "The API refused the signed-in user with {StatusCode}.")]
    private static partial void LogRefused(ILogger logger, int statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The API could not be asked who is signed in.")]
    private static partial void LogUnreachable(ILogger logger, Exception exception);
}
