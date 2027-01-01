using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;

namespace AspireStarter.Cli.Tests;

// `--resource Task` scaffolds an entity that hides .NET's Task, and `--resource Event` scaffolds
// `var event`. Neither result compiles.
// `dotnet new` cannot refuse a free-text value, so aspire-base warns instead. These run the real
// template.json through `dotnet new` in a temporary hive, so nothing installed on the machine changes.
public sealed class ResourceNameWarningTests : IDisposable
{
    private const string Warning = "clashes with a .NET type, a type of the scaffold or a C# keyword";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "aspire-starter-resource-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Theory]
    [InlineData("Task")]
    [InlineData("Case")]
    [InlineData("Event")]
    [InlineData("Class")]
    [InlineData("Param")]
    public async Task AClashingResourceName_PrintsAWarning(string resource)
    {
        var output = await Scaffold(resource);

        output.ShouldContain(Warning);
        output.ShouldContain("will not compile");
        output.ShouldContain("Scaffold again with another noun, such as WorkItem");
    }

    [Theory]
    [InlineData("Product")]
    [InlineData("TaskItem")]
    public async Task AnOrdinaryResourceName_PrintsNoWarning(string resource)
    {
        var output = await Scaffold(resource);

        output.ShouldNotContain(Warning);
        output.ShouldNotContain("will not compile");
    }

    [Fact]
    public void TheList_HoldsTheClashingNames()
    {
        var pattern = ClashPattern();

        string[] names =
        [
            "Action", "Activity", "Appearance", "Array", "Attribute", "Barrier", "Buffer", "Case", "Console",
            "Controller", "DateTime", "Delegate", "Directory", "Endpoint", "Enum", "Environment", "Exception", "File",
            "Flag", "Guid", "Host", "Index", "Lock", "Math", "Monitor", "Mutex", "Object", "Orientation", "Path",
            "Program", "Random", "Range", "Response", "Route", "Semaphore", "Stream", "String", "Task", "Thread",
            "Timer", "Type", "Uri", "Version",
        ];

        foreach (var name in names)
        {
            Regex.IsMatch(name, pattern).ShouldBeTrue(name);
            Regex.IsMatch(name + "Item", pattern).ShouldBeFalse(name + "Item");
            Regex.IsMatch("Work" + name, pattern).ShouldBeFalse("Work" + name);
        }
    }

    // The scaffold also uses the name in lower case, as in `var widget`, so casing does not save a keyword.
    [Fact]
    public void TheList_HoldsEveryCSharpKeyword()
    {
        var pattern = ClashPattern();
        var keywords = SyntaxFacts.GetReservedKeywordKinds().Select(SyntaxFacts.GetText).ToArray();

        keywords.ShouldContain("event");
        foreach (var keyword in keywords)
        {
            var pascal = char.ToUpperInvariant(keyword[0]) + keyword[1..];
            foreach (var name in new[] { keyword, pascal, keyword.ToUpperInvariant() })
            {
                Regex.IsMatch(name, pattern).ShouldBeTrue(name);
                Regex.IsMatch(name + "Item", pattern).ShouldBeFalse(name + "Item");
                Regex.IsMatch("Work" + name, pattern).ShouldBeFalse("Work" + name);
            }
        }

        Regex.IsMatch("ForEach", pattern).ShouldBeTrue();

        // Only the keywords and Param ignore case; the type names do not.
        Regex.IsMatch("task", pattern).ShouldBeFalse();
    }

    [Fact]
    public void TheWarning_ComesBeforeTheRestore()
    {
        using var template = JsonDocument.Parse(File.ReadAllText(TemplateJson));

        template.RootElement.GetProperty("postActions").EnumerateArray()
            .Select(a => (a.GetProperty("id").GetString(), a.GetProperty("condition").GetString()))
            .ShouldBe([("resourceClashWarning", "(resourceClashes)"), ("restore", "(!skipRestore)")]);
    }

    [Fact]
    public void TheReadme_SaysWhichNamesToAvoid()
    {
        // Through templating/, so a README.md nearer the test output cannot be found instead.
        var readme = File.ReadAllText(RepoPaths.File("templating/../README.md")).ReplaceLineEndings("\n");
        var paragraph = readme.Split("\n\n").Single(p => p.StartsWith("**A scaffold arrives with your noun"));

        paragraph.ReplaceLineEndings(" ").ShouldContain(
            "Do not pass the name of a .NET type, such as `Task`, or a C# keyword, such as `Event`");
    }

    private static string TemplateJson => RepoPaths.File("templating/aspire-base/template.json");

    private static string ClashPattern()
    {
        using var template = JsonDocument.Parse(File.ReadAllText(TemplateJson));
        return template.RootElement.GetProperty("symbols").GetProperty("resourceClashes")
            .GetProperty("parameters").GetProperty("pattern").GetString()!;
    }

    private async Task<string> Scaffold(string resource)
    {
        var template = Path.Combine(_root, "pack");
        Directory.CreateDirectory(Path.Combine(template, ".template.config"));
        File.Copy(TemplateJson, Path.Combine(template, ".template.config", "template.json"));
        await File.WriteAllTextAsync(Path.Combine(template, "Widget.cs"), "public class Widget;\n");

        var hive = Path.Combine(_root, "hive");
        var scaffold = Path.Combine(_root, "out");
        await DotnetNew("install", template, "--debug:custom-hive", hive);
        var output = await DotnetNew("aspire-base", "-n", "Probe", "-o", scaffold, "--resource", resource,
            "--skipRestore", "true", "--no-update-check", "--debug:custom-hive", hive);

        // Without this, a run that scaffolded nothing would pass as "no warning".
        (await File.ReadAllTextAsync(Path.Combine(scaffold, resource + ".cs"))).ShouldBe($"public class {resource};\n");
        return output;
    }

    private async Task<string> DotnetNew(params string[] args)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.ArgumentList.Add("new");
        foreach (var arg in args) info.ArgumentList.Add(arg);

        using var process = Process.Start(info)!;
        var stderr = process.StandardError.ReadToEndAsync();
        var output = await process.StandardOutput.ReadToEndAsync() + await stderr;
        await process.WaitForExitAsync();

        process.ExitCode.ShouldBe(0, output);
        return output;
    }
}
