using AspireStarter.Cli.Commands;

namespace AspireStarter.Cli.Tests;

/// <summary>
/// The realtime add-on: SignalR in the API and the React list. Its wiring edits files no other add-on touches, so the
/// fixtures are this workspace's own copies of them and the real wiring file.
/// </summary>
public sealed class RealtimeAddOnTests : IDisposable
{
    private const string Page = "src/ui/react/src/routes/widgets.tsx";
    private const string Vite = "src/ui/react/vite.config.ts";
    private const string PackageJson = "src/ui/react/package.json";
    private const string Program = "src/template.api/Program.cs";

    private readonly string _root = Directory.CreateTempSubdirectory("aspire-realtime-").FullName;
    private readonly StringWriter _output = new();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string rel, string text)
    {
        var path = Path.Combine(_root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private string Read(string rel) => File.ReadAllText(Path.Combine(_root, rel)).Replace("\r\n", "\n");

    private void Scaffold(string addOns)
    {
        Write(".aspirestarter.json", $$"""
            { "name": "template", "resource": "Widget", "dbProvider": "sqlite", "packVersion": "1.0.0", "addOns": [{{addOns}}] }
            """);
        Write(".aspire/apphost.cs", "var api = 1;\n// <<addon-resources>> - below this line.\n\nbuilder.Build().Run();\n");
        // The add-on's own region is live in this workspace; staging takes it out of a scaffold's copy.
        Write(Program, System.Text.RegularExpressions.Regex.Replace(
            File.ReadAllText(RepoPaths.File("base-project/" + Program)), @"//#if \(includeRealtime\)[\s\S]*?//#endif\r?\n", ""));
        foreach (var file in new[] { Page, Vite, PackageJson }) Write(file, File.ReadAllText(RepoPaths.File("base-project/" + file)));
    }

    private int Add()
    {
        var runner = new AddCommandTests.FakeRunner((dir, _) =>
        {
            Directory.CreateDirectory(Path.Combine(dir, ".scaffold"));
            File.Copy(RepoPaths.Wiring("aspire-realtime.wiring.md"), Path.Combine(dir, ".scaffold/aspire-realtime.wiring.md"));
        });
        return new AddCommand(runner, _output).Run(new AddOptions("realtime", _root));
    }

    [Fact]
    public void WithReact_WiresTheApiTheAppHostAndTheList()
    {
        Scaffold("""{ "id": "ui-react" }""");

        Add().ShouldBe(0, _output.ToString());

        var program = Read(Program);
        program.IndexOf("ConfigureRealtimeBuilder()", StringComparison.Ordinal).ShouldBeInRange(0, program.IndexOf("builder.Build()", StringComparison.Ordinal));
        program.IndexOf("app.MapRealtime()", StringComparison.Ordinal).ShouldBeGreaterThan(program.IndexOf("app.UseAuthorization()", StringComparison.Ordinal));
        Read(".aspire/apphost.cs").ShouldContain("Realtime__Enabled", Case.Sensitive);
        // Without it Vite answers the upgrade itself and SignalR falls back to a slower transport.
        Read(Vite).ShouldContain("ws: true,\n        changeOrigin: true,", Case.Sensitive);
        System.Text.Json.JsonDocument.Parse(Read(PackageJson)).RootElement.GetProperty("dependencies").TryGetProperty("@microsoft/signalr", out _).ShouldBeTrue();
        foreach (var piece in new[] { "from '@/components/widgets/live-updates'", "useLiveWidgets()", "<WidgetQuantity widget={widget} />" })
            Read(Page).ShouldContain(piece, Case.Sensitive);
        Read(".aspirestarter.json").ShouldContain("\"realtime\"", Case.Sensitive);
    }

    [Fact]
    public void WithoutReact_IsRefused()
    {
        Scaffold("""{ "id": "ui-blazor", "web": true, "maui": false }""");

        Add().ShouldBe(1);

        _output.ToString().ShouldContain("realtime needs the React front end");
        Read(Program).ShouldNotContain("Realtime");
    }

    // A scaffold made before the markers existed.
    [Fact]
    public void WithoutTheMarkers_IsRefusedAndNothingIsWritten()
    {
        Scaffold("""{ "id": "ui-react" }""");
        Write(Program, "var app = builder.Build();\n");

        Add().ShouldBe(1);

        _output.ToString().ShouldContain("<<addon-api-services>>");
        Read(PackageJson).ShouldNotContain("signalr");
        Read(".aspirestarter.json").ShouldNotContain("realtime");
    }

    [Fact]
    public void Adopt_RecordsIt()
    {
        Write("shop.slnx", "<Solution />");
        Write(".aspire/appsettings.json", """{ "Database": { "Provider": "sqlite" } }""");
        Write("src/shop.api/Controllers/ProductsController.cs", "");
        Write("src/shop.api/Realtime/RealtimeConfigurator.cs", "");

        new AdoptCommand(new AddCommandTests.FakeRunner((_, _) => { }), _output).Run(new AdoptOptions(_root, Name: "Shop")).ShouldBe(0, _output.ToString());

        Read(".aspirestarter.json").ShouldContain("\"realtime\"", Case.Sensitive);
    }
}
