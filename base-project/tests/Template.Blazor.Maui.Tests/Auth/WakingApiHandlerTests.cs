using System.Net;
using Template.Blazor.Maui.Pages.Auth;

namespace Template.Blazor.Maui.Tests.Auth;

/// <summary>A preview's API scales to zero; the first request must not decide that there is no sign-in (J-070).</summary>
public sealed class WakingApiHandlerTests
{
    private static async Task<(HttpStatusCode? Status, int Calls)> Get(TimeSpan wait, params HttpStatusCode?[] replies)
    {
        var inner = new Replies(replies);
        using var client = new HttpClient(new WakingApiHandler(wait, TimeSpan.FromMilliseconds(1)) { InnerHandler = inner });
        try
        {
            using var response = await client.GetAsync(new Uri("https://api/auth/config"));
            return (response.StatusCode, inner.Calls);
        }
        catch (HttpRequestException)
        {
            return (null, inner.Calls);
        }
    }

    [Fact]
    public async Task It_asks_again_while_the_api_wakes() =>
        Assert.Equal((HttpStatusCode.OK, 3), await Get(TimeSpan.FromSeconds(5), HttpStatusCode.ServiceUnavailable, null, HttpStatusCode.OK));

    [Fact]
    public async Task It_does_not_ask_again_when_the_api_is_awake_and_says_no() =>
        Assert.Equal((HttpStatusCode.NotFound, 1), await Get(TimeSpan.FromSeconds(5), HttpStatusCode.NotFound, HttpStatusCode.OK));

    [Fact]
    public async Task It_gives_up_when_the_time_is_over()
    {
        var (status, calls) = await Get(TimeSpan.FromMilliseconds(100), [null]);

        Assert.Null(status);
        Assert.True(calls > 1);
    }

    /// <summary>Answers in order, the last one again and again; null is a server that cannot be reached.</summary>
    private sealed class Replies(HttpStatusCode?[] replies) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            replies[Math.Min(Calls++, replies.Length - 1)] is { } status
                ? Task.FromResult(new HttpResponseMessage(status))
                : throw new HttpRequestException("unreachable");
    }
}
