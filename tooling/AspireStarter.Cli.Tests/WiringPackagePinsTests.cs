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

    [Fact]
    public void AppHost_PinsYamlDotNetAtOrAboveThePatchedVersion()
    {
        var pins = AppHostLines().Where(IsYamlDotNetDirective);

        Version.Parse(pins.ShouldHaveSingleItem().Split('@')[1]).ShouldBeGreaterThanOrEqualTo(new Version(18, 1, 2));
    }

    [Fact]
    public void AppHost_PinsYamlDotNetForEveryTemplateOption()
    {
        // A directive inside a //#if block is dropped from every app scaffolded without that option.
        var before = AppHostLines().TakeWhile(line => !IsYamlDotNetDirective(line)).ToList();

        before.Count.ShouldBeLessThan(AppHostLines().Length, "apphost.cs has no YamlDotNet directive");
        before.Count(line => line.StartsWith("//#if")).ShouldBe(before.Count(line => line.StartsWith("//#endif")));
    }

    private static string[] AppHostLines() =>
        [.. File.ReadAllLines(RepoPaths.File(".aspire/apphost.cs")).Select(line => line.Trim())];

    private static bool IsYamlDotNetDirective(string line) => line.StartsWith("#:package YamlDotNet@");

    private static Version YamlDotNetPin(string file)
    {
        var pins = Regex.Matches(File.ReadAllText(RepoPaths.File(file)), "<PackageVersion Include=\"YamlDotNet\" Version=\"([^\"]+)\"");
        return Version.Parse(pins.ShouldHaveSingleItem().Groups[1].Value);
    }
}
