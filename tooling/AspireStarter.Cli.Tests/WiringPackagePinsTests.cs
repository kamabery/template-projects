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

    [Fact]
    public void AppHost_PinsBclCryptographyWhereverItUsesSqlServer()
    {
        // Only Aspire.Hosting.SqlServer brings it in, so the pin belongs in the same //#if block: an app without SQL
        // Server does not need it, and one with it must not lose it.
        var lines = AppHostLines();
        var pin = lines.Where(line => line.StartsWith("#:package Microsoft.Bcl.Cryptography@")).ShouldHaveSingleItem();
        var sqlServer = lines.Where(line => line.StartsWith("#:package Aspire.Hosting.SqlServer@")).ShouldHaveSingleItem();

        // 10.0.16 is the version base-project pins for GHSA-jhxf-6qff-p2jg.
        Version.Parse(pin.Split('@')[1]).ShouldBeGreaterThanOrEqualTo(new Version(10, 0, 16));
        EnclosingIf(lines, pin).ShouldBe(EnclosingIf(lines, sqlServer));
    }

    // The index of the //#if line whose block holds this line, or -1 outside every block. The blocks do not nest.
    private static int EnclosingIf(string[] lines, string line)
    {
        var last = Array.FindLastIndex(lines, Array.IndexOf(lines, line), other => other.StartsWith("//#if") || other.StartsWith("//#endif"));
        return last >= 0 && lines[last].StartsWith("//#if") ? last : -1;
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
