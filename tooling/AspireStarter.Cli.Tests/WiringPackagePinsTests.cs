using System.Text.RegularExpressions;

namespace AspireStarter.Cli.Tests;

// A new app gets its pins from the wiring files, while event-project builds the same code here on its own pins.
public class WiringPackagePinsTests
{
    [Theory]
    [InlineData("event-project/Directory.Packages.props")]
    [InlineData("templating/wiring/aspire-events.marten.wiring.md")]
    [InlineData("templating/wiring/aspire-events.polecat.wiring.md")]
    [InlineData("templating/wiring/aspire-events.fisher.wiring.md")]
    public void YamlDotNet_IsPinnedAtOrAboveThePatchedVersion(string file)
    {
        // GHSA-r5w3-c3gf-w53h covers every version below 18.1.2.
        YamlDotNetPin(file).ShouldBeGreaterThanOrEqualTo(new Version(18, 1, 2));

        // A different pin here would mean this repo tests a version that new apps do not get.
        YamlDotNetPin(file).ShouldBe(YamlDotNetPin("event-project/Directory.Packages.props"));
    }

    private static Version YamlDotNetPin(string file)
    {
        var pins = Regex.Matches(File.ReadAllText(RepoPaths.File(file)), "<PackageVersion Include=\"YamlDotNet\" Version=\"([^\"]+)\"");
        return Version.Parse(pins.ShouldHaveSingleItem().Groups[1].Value);
    }
}
