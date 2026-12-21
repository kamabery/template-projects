using System.Text.Json;

namespace AspireStarter.Cli.Tests;

/// <summary>The Blazor WebAssembly host on an Azure Static Web App (J-062).</summary>
public sealed class BlazorStaticWebAppTests
{
    private const string Web = "base-project/src/ui/blazor/Template.Blazor.Maui.Web/wwwroot/";

    [Fact]
    public void ADeepLink_IsServedTheApp_AndAMissingAssetIsStillA404()
    {
        using var config = JsonDocument.Parse(File.ReadAllText(RepoPaths.File(Web + "staticwebapp.config.json")));
        var fallback = config.RootElement.GetProperty("navigationFallback");

        fallback.GetProperty("rewrite").GetString().ShouldBe("/index.html");
        var exclude = fallback.GetProperty("exclude").EnumerateArray().Select(e => e.GetString()).ToList();
        exclude.ShouldContain("/_framework/*");
        exclude.ShouldContain("/_content/*");
    }

    // The platform reads this file and never serves it. A worker that tried to precache it would fail to install, and
    // take the offline shell with it.
    [Fact]
    public void TheServiceWorker_DoesNotPrecacheTheConfig()
    {
        var worker = File.ReadAllText(RepoPaths.File(Web + "service-worker.published.js"));
        var exclude = worker.Split('\n').Single(l => l.Contains("const offlineAssetsExclude", StringComparison.Ordinal));

        exclude.ShouldContain(@"/^staticwebapp\.config\.json$/");
    }
}
