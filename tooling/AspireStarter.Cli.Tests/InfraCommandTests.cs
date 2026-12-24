using AspireStarter.Cli.Commands;

namespace AspireStarter.Cli.Tests;

public sealed class InfraCommandTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("aspire-infra-").FullName;
    private readonly StringWriter _output = new();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string rel, string text = "") => WriteTo(_root, rel, text);

    private static void WriteTo(string dir, string rel, string text = "")
    {
        var path = Path.Combine(dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private string Read(string rel) => File.ReadAllText(Path.Combine(_root, rel));

    private bool Exists(string rel) => File.Exists(Path.Combine(_root, rel)) || Directory.Exists(Path.Combine(_root, rel));

    private const string DispatchOnly = "on:\n  workflow_dispatch:\n    inputs: {}\njobs:\n  apply:\n    uses: kamabery/ai-factory/.github/workflows/preview-terraform.yml@main\n";

    // A React + SQLite scaffold whose infrastructure is ready to preview.
    private void ReadyScaffold(string apphostResources = "")
    {
        Write(".aspirestarter.json", """
            { "name": "Shop", "resource": "Product", "dbProvider": "sqlite", "packVersion": "1.0.0",
              "addOns": [ { "id": "ui-react" } ] }
            """);
        Write(".aspire/apphost.cs", $$"""
            var builder = DistributedApplication.CreateBuilder(args);
            var api = builder.AddCSharpApp("api", "../src/shop.api/shop.api.csproj");
            var ui = builder.AddViteApp("ui", "../src/ui/react");
            {{apphostResources}}
            builder.Build().Run();
            """);
        Write("IaC/backend.tf", "terraform {\n  backend \"azurerm\" {}\n}\n");
        Write("IaC/guards.tf", "resource \"terraform_data\" \"no_production\" {}\n");
        Write("IaC/envs/dev.tfvars");
        Write("IaC/envs/ephemeral.tfvars");
        Write("IaC/database.tf", "module \"database\" {\n  source = \"./modules/database-sqlite\"\n}\n");
        Write("IaC/modules/database-sqlite/main.tf");
        Write("IaC/containerapp.api.tf");
        Write("IaC/frontend.react.tf");
        Write("src/ui/react/public/staticwebapp.config.json", """{ "navigationFallback": { "rewrite": "/index.html" } }""");
        Write(".github/workflows/deploy.yml", DispatchOnly);
        Write(".github/workflows/destroy.yml", DispatchOnly);
    }

    private int Check(bool json = false) =>
        new InfraCommand(new AddCommandTests.FakeRunner((_, _) => { }), _output).Check(_root, json);

    [Fact]
    public void AReadyScaffold_WithATwinForEveryResource_Passes()
    {
        ReadyScaffold();

        Check().ShouldBe(0, _output.ToString());
    }

    [Fact]
    public void LocalStateProductionAndAPushTrigger_AreEachReported()
    {
        ReadyScaffold();
        Write("IaC/backend.tf", "# local\n");
        Write("IaC/envs/prod.tfvars");
        File.Delete(Path.Combine(_root, "IaC/envs/ephemeral.tfvars"));
        File.Delete(Path.Combine(_root, "IaC/guards.tf"));
        Write(".github/workflows/deploy.yml", "on:\n  workflow_dispatch:\n  push:\n    branches: [main]\n");

        Check().ShouldBe(1);

        var text = _output.ToString();
        text.ShouldContain("IaC/backend.tf");
        text.ShouldContain("IaC/envs/prod.tfvars");
        text.ShouldContain("IaC/envs/ephemeral.tfvars");
        text.ShouldContain("IaC/guards.tf");
        text.ShouldContain("push");
        text.ShouldContain("infra adopt");
    }

    [Fact]
    public void AProdTfvarsThatOptsIntoProduction_IsNotReported()
    {
        ReadyScaffold();
        Write("IaC/envs/prod.tfvars", "environment = \"prod\"\nproduction  = true\n");

        Check().ShouldBe(0, _output.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("""{ "routes": [] }""")]
    public void AReactStaticWebAppWithoutANavigationFallback_IsReported(string? config)
    {
        // J-019: /todos and /archive answered 404 on the preview. Vite serves index.html for any
        // client-side route locally; a Static Web App does only with a navigationFallback.
        ReadyScaffold();
        var path = Path.Combine(_root, "src/ui/react/public/staticwebapp.config.json");
        if (config is null) File.Delete(path); else File.WriteAllText(path, config);

        Check().ShouldBe(1);

        var text = _output.ToString();
        text.ShouldContain("src/ui/react/public/staticwebapp.config.json");
        text.ShouldContain("navigationFallback");
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("""{ "routes": [] }""", 1)]
    [InlineData("""{ "navigationFallback": { "rewrite": "/index.html" } }""", 0)]
    public void ABlazorStaticWebApp_NeedsANavigationFallbackToo(string? config, int exit)
    {
        // J-062: /todos and /authentication/login-callback answered 404 until the service worker was installed.
        const string Config = "src/ui/blazor/Shop.Blazor.Maui.Web/wwwroot/staticwebapp.config.json";
        ReadyScaffold();
        Write("IaC/frontend.blazor-web.tf");
        Write("src/ui/blazor/Shop.Blazor.Maui.Web/wwwroot/index.html");
        if (config is not null) Write(Config, config);

        Check().ShouldBe(exit, _output.ToString());

        if (exit == 0) return;
        _output.ToString().ShouldContain(Config);
        _output.ToString().ShouldContain("navigationFallback");
    }

    private void TracePage(string path, string? resource = null) => Write("IaC/outputs.tf",
        "output \"trace_page_path\" {\n  description = \"The page.\"\n  value       = \"" + path + "\"\n}\n"
        + (resource is null ? "" : "\noutput \"trace_resource\" {\n  value = \"" + resource + "\"\n}\n"));

    [Theory]
    [InlineData("/products", 0)]
    [InlineData("/products/", 0)]
    [InlineData("/board/42", 0)]
    [InlineData("/reports", 0)]
    [InlineData("/tasks", 1)]
    [InlineData("/products/new", 1)]
    public void TheTracePage_NeedsAReactRouteThatAnswersIt(string page, int exit)
    {
        // J-068 moved its list to / and deleted the /tasks route that the factory's telemetry check opens.
        ReadyScaffold();
        Write("src/ui/react/src/routes/index.tsx", "export const Route = createFileRoute('/')({})");
        Write("src/ui/react/src/routes/products.tsx", "export const Route = createFileRoute('/products')({})");
        Write("src/ui/react/src/routes/board.$id.tsx", "export const Route = createFileRoute('/board/$id')({})");
        Write("src/ui/react/src/routes/_signed-in/reports.tsx", "export const Route = createFileRoute(\"/_signed-in/reports/\")({})");
        TracePage(page, "Products");

        Check().ShouldBe(exit, _output.ToString());
        if (exit == 1) _output.ToString().ShouldContain($"IaC/outputs.tf  trace_page_path is \"{page}\", which no React route answers");
    }

    [Theory]
    [InlineData("/products", 0)]
    [InlineData("/board/42", 0)]
    [InlineData("/tasks", 1)]
    public void TheTracePage_WithoutReact_NeedsABlazorPageThatAnswersIt(string page, int exit)
    {
        ReadyScaffold();
        Write("src/ui/blazor/Shop.Blazor.Maui.Pages/Pages/Products.razor", "@page \"/products\"\n<h1>Products</h1>");
        Write("src/ui/blazor/Shop.Blazor.Maui.Pages/Pages/Board.razor", "@page \"/board/{id:int}\"\n");
        TracePage(page, "Products");

        Check().ShouldBe(exit, _output.ToString());
        if (exit == 1) _output.ToString().ShouldContain("which no Blazor page answers");
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("", 1)]
    [InlineData("Tasks", 0)]
    public void ATracePageOfRoot_NeedsItsResourceNamed(string? resource, int exit)
    {
        ReadyScaffold();
        Write("src/ui/react/src/routes/index.tsx", "export const Route = createFileRoute('/')({})");
        TracePage("/", resource);

        Check().ShouldBe(exit, _output.ToString());
        if (exit == 1) _output.ToString().ShouldContain("trace_resource");
    }

    [Fact]
    public void AScaffoldWithNoFrontEnd_HasNoTracePageToAnswer()
    {
        ReadyScaffold();
        TracePage("/products");

        Check().ShouldBe(0, _output.ToString());
    }

    [Fact]
    public void ALocalResourceWithoutItsAzureTwin_NamesTheTwinAndTheFile()
    {
        ReadyScaffold("""var keycloak = builder.AddKeycloak("keycloak", 8080);""");

        Check().ShouldBe(1);

        var text = _output.ToString();
        text.ShouldContain("AddKeycloak(\"keycloak\")");
        text.ShouldContain("Entra External ID");
        text.ShouldContain("IaC/auth.entra-external.tf");
    }

    [Fact]
    public void ALocalResourceTheMapDoesNotKnow_IsReportedAsAMapGap()
    {
        ReadyScaffold("""var mongo = builder.AddMongoDB("mongo");""");

        Check().ShouldBe(1);

        var text = _output.ToString();
        text.ShouldContain("AddMongoDB(\"mongo\")");
        text.ShouldContain("RESOURCE-MAP");
    }

    [Fact]
    public void ASecondContainerApp_NeedsItsOwnFile()
    {
        ReadyScaffold("""var worker = builder.AddCSharpApp("worker", "../src/shop.worker/shop.worker.csproj");""");

        Check().ShouldBe(1);
        _output.ToString().ShouldContain("IaC/containerapp.worker.tf");

        Write("IaC/containerapp.worker.tf");
        _output.GetStringBuilder().Clear();
        Check().ShouldBe(0, _output.ToString());
    }
    [Fact]
    public void TheWidgetsTableAccount_IsTheDataStore_DatabaseTf()
    {
        // dbProvider none (App Service F1): the data store is an Azure Table, declared in database.tf.
        ReadyScaffold("""
            var appdb = builder.AddAzureStorage("datastorage").RunAsEmulator().AddTables("appdb");
            """);

        Check().ShouldBe(0, _output.ToString());
    }


    // Feature flags (docs/FLAGS.md): the Azurite flag store's twin is the shared Azure Table flags.tf lets the API read,
    // and `flags register` is not hosted - in Azure the deploy runs it.
    [Fact]
    public void TheFlagStore_IsFlagsTf_AndFlagsRegisterIsNotHosted()
    {
        ReadyScaffold("""
            var flags = builder.AddAzureStorage("flagstorage").RunAsEmulator().AddTables("flags");
            var register = builder.AddCSharpApp("flags-register", "../src/shop.api/shop.api.csproj");
            """);

        Check().ShouldBe(1);
        var text = _output.ToString();
        text.ShouldContain("IaC/flags.tf");
        text.ShouldNotContain("containerapp.flags-register.tf");

        Write("IaC/flags.tf");
        _output.GetStringBuilder().Clear();
        Check().ShouldBe(0, _output.ToString());
    }

    [Fact]
    public void AnotherStorageAccount_IsAMapGap()
    {
        ReadyScaffold("""var blobs = builder.AddAzureStorage("blobs");""");

        Check().ShouldBe(1);
        _output.ToString().ShouldContain("RESOURCE-MAP");
    }

    [Fact]
    public void TheDataStoreTwin_FollowsTheManifest()
    {
        ReadyScaffold();
        Write("IaC/database.tf", "module \"database\" {\n  source = \"./modules/database-postgres\"\n}\n");

        Check().ShouldBe(1);

        _output.ToString().ShouldContain("database-sqlite");
    }

    [Theory]
    [InlineData("resource \"azurerm_linux_virtual_machine\" \"box\" {}")]
    [InlineData("resource \"azurerm_kubernetes_cluster\" \"aks\" {}")]
    [InlineData("module \"vm\" {\n  source = \"Azure/avm-res-compute-virtualmachine/azurerm\"\n}")]
    public void VirtualMachinesAndClusters_AreRefused(string hcl)
    {
        ReadyScaffold();
        Write("IaC/compute.tf", hcl);

        Check().ShouldBe(1);

        _output.ToString().ShouldContain("IaC/compute.tf");
    }

    [Fact]
    public void Json_ListsTheFindings()
    {
        ReadyScaffold("""var cache = builder.AddRedis("cache");""");

        Check(json: true).ShouldBe(1);

        var text = _output.ToString();
        text.ShouldContain("\"findings\"");
        text.ShouldContain("IaC/cache.redis.tf");
    }

    [Fact]
    public void EveryMappedResource_IsInTheResourceMapDocument()
    {
        var doc = File.ReadAllText(RepoPaths.IaC("RESOURCE-MAP.md"));

        foreach (var kind in InfraMap.Kinds) doc.ShouldContain($"`Add{kind}`", customMessage: $"RESOURCE-MAP.md has no row for Add{kind}");
    }

    // aspire-base, as the installed pack would instantiate it, reduced to the infra files.
    private static AddCommandTests.FakeRunner BaseTemplate() => new((dir, _) =>
    {
        WriteTo(dir, "IaC/backend.tf", "terraform {\n  backend \"azurerm\" {}\n}\n");
        WriteTo(dir, "IaC/guards.tf", "resource \"terraform_data\" \"no_production\" {}\n");
        WriteTo(dir, "IaC/main.tf", "# fresh from the pack\n");
        WriteTo(dir, "IaC/envs/staging.tfvars", "include_events = false\n");
        WriteTo(dir, "IaC/envs/ephemeral.tfvars", "include_events = false\n");
        WriteTo(dir, "IaC/tests/ephemeral.tftest.hcl", "run \"x\" {}\n");
        WriteTo(dir, "IaC/RESOURCE-MAP.md", "map\n");
        WriteTo(dir, ".github/workflows/deploy.yml", DispatchOnly);
        WriteTo(dir, ".github/workflows/destroy.yml", DispatchOnly);
        WriteTo(dir, ".github/scripts/front-end-only.sh", "# from the pack\n");
        WriteTo(dir, "IaC/providers.tf", "# from the pack\n");
    });

    private void LocalStateScaffold(string addOns = "")
    {
        Write(".aspirestarter.json", $$"""
            { "name": "Shop", "resource": "Product", "dbProvider": "sqlite", "packVersion": "1.0.0",
              "addOns": [{{addOns}}] }
            """);
        Write("IaC/backend.tf", "# local state\n");
        Write("IaC/main.tf", "# the project's own\n");
        Write("IaC/envs/prod.tfvars");
        Write("IaC/bootstrap/main.tf");
        Write(".github/workflows/deploy.yml", "on:\n  push:\n    branches: [main]\n");
    }

    private int Adopt(AddCommandTests.FakeRunner runner) => new InfraCommand(runner, _output).Adopt(_root);

    [Fact]
    public void Adopt_InstantiatesTheBaseWithTheManifestsAnswers()
    {
        LocalStateScaffold();
        var runner = BaseTemplate();

        Adopt(runner).ShouldBe(0, _output.ToString());

        runner.ShortName.ShouldBe("aspire-base");
        runner.Args.ShouldBe(["-n", "Shop", "--resource", "Product", "--dbProvider", "sqlite"]);
    }

    [Fact]
    public void Adopt_ReplacesThePackOwnedFiles_AndLeavesTheProjectsOwnAlone()
    {
        LocalStateScaffold();

        Adopt(BaseTemplate()).ShouldBe(0, _output.ToString());

        Read("IaC/backend.tf").ShouldContain("backend \"azurerm\" {}");
        Exists("IaC/guards.tf").ShouldBeTrue();
        Read(".github/workflows/deploy.yml").ShouldNotContain("push:");
        // deploy.yml runs the script; without destroy.yml the preview cannot be taken down; an older providers.tf signs in
        // the way only HCP Terraform could.
        Read(".github/scripts/front-end-only.sh").ShouldBe("# from the pack\n");
        Exists(".github/workflows/destroy.yml").ShouldBeTrue();
        Read("IaC/providers.tf").ShouldBe("# from the pack\n");
        Exists("IaC/envs/ephemeral.tfvars").ShouldBeTrue();
        Exists("IaC/envs/staging.tfvars").ShouldBeTrue();
        Exists("IaC/tests/ephemeral.tftest.hcl").ShouldBeTrue();
        Exists("IaC/RESOURCE-MAP.md").ShouldBeTrue();
        Read("IaC/main.tf").ShouldBe("# the project's own\n");
    }

    [Fact]
    public void Adopt_RemovesProductionAndTheLocalStateBootstrap()
    {
        LocalStateScaffold();

        Adopt(BaseTemplate()).ShouldBe(0, _output.ToString());

        Exists("IaC/envs/prod.tfvars").ShouldBeFalse();
        Exists("IaC/bootstrap").ShouldBeFalse();
    }

    [Fact]
    public void Adopt_KeepsAProdTfvarsThatOptsIntoProduction()
    {
        LocalStateScaffold();
        Write("IaC/envs/prod.tfvars", "environment = \"prod\"\nproduction  = true\n");

        Adopt(BaseTemplate()).ShouldBe(0, _output.ToString());

        Exists("IaC/envs/prod.tfvars").ShouldBeTrue();
    }

    [Fact]
    public void Adopt_RemovesTheScriptsOnlyTheHcpDeployRan()
    {
        LocalStateScaffold();
        foreach (var f in new[] { "terraform-init.sh", "terraform-init.test.sh", "wait-for-outputs.sh", "wait-for-outputs.test.sh" })
            Write($".github/scripts/{f}");

        Adopt(BaseTemplate()).ShouldBe(0, _output.ToString());

        foreach (var f in new[] { "terraform-init.sh", "terraform-init.test.sh", "wait-for-outputs.sh", "wait-for-outputs.test.sh" })
            Exists($".github/scripts/{f}").ShouldBeFalse(f);
    }

    // HCP Terraform is gone (2026-12-09): state there, or a deploy that runs there, can never be applied again.
    [Fact]
    public void AScaffoldStillOnHcp_IsReported()
    {
        ReadyScaffold();
        Write("IaC/backend.tf", "terraform {\n  cloud {}\n}\n");
        Write("IaC/providers.tf", "variable \"tfc_azure_dynamic_credentials\" {}\n");
        Write(".github/workflows/deploy.yml", "on:\n  workflow_dispatch:\nenv:\n  TF_WORKSPACE: x\n");
        File.Delete(Path.Combine(_root, ".github/workflows/destroy.yml"));

        Check().ShouldBe(1);

        var report = _output.ToString();
        foreach (var file in new[] { "IaC/backend.tf", "IaC/providers.tf", ".github/workflows/deploy.yml", ".github/workflows/destroy.yml" })
            report.ShouldContain(file);
    }

    [Fact]
    public void Adopt_KeepsAStagingFileTheProjectAlreadyTuned()
    {
        LocalStateScaffold();
        Write("IaC/envs/staging.tfvars", "api_max_replicas = 4\n");

        Adopt(BaseTemplate()).ShouldBe(0, _output.ToString());

        Read("IaC/envs/staging.tfvars").ShouldBe("api_max_replicas = 4\n");
    }

    [Fact]
    public void Adopt_TurnsOnTheEventstoreInPreviews_WhenTheScaffoldHasEvents()
    {
        LocalStateScaffold("""{ "id": "events", "eventStore": "fisher" }""");

        Adopt(BaseTemplate()).ShouldBe(0, _output.ToString());

        Read("IaC/envs/ephemeral.tfvars").ShouldContain("include_events = true");
        Read("IaC/envs/staging.tfvars").ShouldContain("include_events = true");
    }

    [Fact]
    public void Adopt_WithoutAnyIaC_TakesTheWholeBaseTree()
    {
        LocalStateScaffold();
        Directory.Delete(Path.Combine(_root, "IaC"), recursive: true);

        Adopt(BaseTemplate()).ShouldBe(0, _output.ToString());

        Read("IaC/main.tf").ShouldBe("# fresh from the pack\n");
        Read("IaC/backend.tf").ShouldContain("backend \"azurerm\" {}");
    }

    [Fact]
    public void Adopt_WithoutAManifest_IsRefused()
    {
        Write("IaC/backend.tf", "# local state\n");

        Adopt(BaseTemplate()).ShouldBe(1);

        _output.ToString().ShouldContain("aspire-addon adopt");
    }
}
