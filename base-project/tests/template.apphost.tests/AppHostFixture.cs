using System.Text.Json;

namespace template.apphost.tests;

/// <summary>
/// One AppHost for the whole run: <c>aspire start --isolated</c> (random ports, so it does not
/// collide with an <c>aspire run</c> already up), wait for the API, and stop it at the end.
/// </summary>
public sealed class AppHostFixture : IAsyncLifetime
{
    private static readonly TimeSpan Slow = TimeSpan.FromMinutes(10);

    internal AspireCli Cli { get; } = new(FindAppHost());

    public HttpClient Api { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await Cli.JsonAsync(Slow, "start", "--isolated");
        await Cli.RunAsync(Slow, "wait", "api");
        Api = new HttpClient { BaseAddress = await OriginOfAsync("api") };
    }

    public async Task DisposeAsync()
    {
        Api?.Dispose();
        await Cli.RunAsync(TimeSpan.FromMinutes(2), "stop");
    }

    internal async Task<Uri> OriginOfAsync(string resource)
    {
        var described = await Cli.JsonAsync(TimeSpan.FromMinutes(1), "describe", resource);
        var url = described.GetProperty("resources")[0].GetProperty("urls")
            .EnumerateArray()
            .Select(u => new Uri(u.GetProperty("url").GetString()!))
            .First(u => u.Scheme == Uri.UriSchemeHttp);
        return new Uri(url.GetLeftPart(UriPartial.Authority));
    }

    /// <summary>Polls until the dashboard has a trace matching <paramref name="match"/>: export is batched.</summary>
    internal async Task<JsonElement> TraceAsync(string resource, Func<JsonElement, bool> match)
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            var traces = await Cli.JsonAsync(TimeSpan.FromMinutes(1), "otel", "traces", resource, "-n", "200");
            foreach (var trace in traces.EnumerateArray())
            {
                if (match(trace))
                {
                    return trace;
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(2));
        }

        throw new ShouldAssertException($"No {resource} trace matched in 60 s.");
    }

    private static string FindAppHost()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, ".aspire", "apphost.cs");
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new FileNotFoundException("No .aspire/apphost.cs above the test output directory.");
    }
}
