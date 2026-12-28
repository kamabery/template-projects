using System.Net;

namespace Template.Blazor.Maui.Pages.Auth;

/// <summary>
/// Makes a request again while the API wakes. One that scaled to zero fails its first requests, and a
/// failed <c>GET /auth/config</c> must not mean "no sign-in". For requests with no body only.
/// </summary>
/// <param name="wait">How long to go on asking. The first request is always made.</param>
/// <param name="retry">The pause between requests.</param>
public sealed class WakingApiHandler(TimeSpan wait, TimeSpan retry) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var until = TimeProvider.System.GetUtcNow() + wait;
        while (true)
        {
            var last = TimeProvider.System.GetUtcNow() + retry > until;
            try
            {
                var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (last || !IsStarting(response.StatusCode))
                {
                    return response;
                }

                response.Dispose();
            }
            catch (HttpRequestException) when (!last)
            {
                // Not reachable yet: the same as starting.
            }

            await Task.Delay(retry, cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool IsStarting(HttpStatusCode status) =>
        status is >= HttpStatusCode.InternalServerError or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests;
}
