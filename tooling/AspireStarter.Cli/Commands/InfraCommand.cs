using System.Text.Json;
using System.Text.RegularExpressions;
using AspireStarter.Cli.Templates;

namespace AspireStarter.Cli.Commands;

internal sealed record InfraFinding(string File, string Problem);

/// <summary>
/// The scaffold's infrastructure: <c>check</c> says whether every local resource has its Azure twin
/// and a preview is applied by the locked workflow, with no production and no VMs; <c>adopt</c> brings an
/// older scaffold's pack-owned infra files up to the installed pack.
/// </summary>
internal sealed partial class InfraCommand(ITemplateRunner runner, TextWriter output)
{
    private const string AdoptHint = "run `aspire-addon infra adopt`";

    // Files the pack owns outright. adopt overwrites them; a project changes them through the pack.
    private static readonly string[] PackOwned =
    [
        "IaC/backend.tf", "IaC/providers.tf", "IaC/guards.tf", "IaC/envs/ephemeral.tfvars", "IaC/tests/ephemeral.tftest.hcl", "IaC/RESOURCE-MAP.md",
        ".github/workflows/deploy.yml", ".github/workflows/destroy.yml", ".github/scripts/front-end-only.sh",
    ];

    // Files the pack seeds and the project then tunes. adopt writes them only when they are missing.
    private static readonly string[] PackSeeded = ["IaC/envs/staging.tfvars"];

    private static readonly string[] Leftovers = 
    [
        "IaC/envs/prod.tfvars", "IaC/bootstrap",
        // Only the deploy that ran on HCP Terraform used these.
        ".github/scripts/terraform-init.sh", ".github/scripts/terraform-init.test.sh",
        ".github/scripts/wait-for-outputs.sh", ".github/scripts/wait-for-outputs.test.sh",
    ];

    private const string LockedWorkflow = "kamabery/ai-factory/.github/workflows/preview-terraform.yml@main";

    private static readonly JsonSerializerOptions JsonOutput = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    [GeneratedRegex("""builder\s*\.\s*Add(\w+)\(\s*"([^"]+)""")]
    private static partial Regex AppHostResource();

    [GeneratedRegex("""resource\s+"(azurerm_(linux_|windows_)?virtual_machine(_scale_set)?|azurerm_orchestrated_virtual_machine_scale_set|azurerm_kubernetes_cluster)"|avm-res-compute-virtualmachine|avm-res-containerservice-managedcluster""")]
    private static partial Regex Forbidden();

    [GeneratedRegex(@"^\s*backend\s+""azurerm""", RegexOptions.Multiline)]
    private static partial Regex AzureBackend();

    [GeneratedRegex(@"^\s*push\s*:", RegexOptions.Multiline)]
    private static partial Regex PushTrigger();

    // A hand-applied production opts in (IaC/guards.tf's production variable); anything else in prod.tfvars is a leftover.
    [GeneratedRegex(@"^\s*production\s*=\s*true\b", RegexOptions.Multiline)]
    private static partial Regex ProductionOptIn();

    [GeneratedRegex("""createFileRoute\(\s*['"]([^'"]*)['"]""")]
    private static partial Regex ReactRoute();

    [GeneratedRegex("""^\s*@page\s+"([^"]*)["]""", RegexOptions.Multiline)]
    private static partial Regex BlazorPage();

    [GeneratedRegex("""output\s+"(\w+)"\s*\{[^}]*?^\s*value\s*=\s*"([^"]*)["]""", RegexOptions.Multiline)]
    private static partial Regex LiteralOutput();

    private static bool OptsIntoProduction(string root) =>
        File.Exists(Path.Combine(root, "IaC/envs/prod.tfvars")) && ProductionOptIn().IsMatch(File.ReadAllText(Path.Combine(root, "IaC/envs/prod.tfvars")));

    public int Check(string startDirectory, bool json)
    {
        var root = ManifestStore.FindRoot(startDirectory);
        if (root is null) return Refuse($"No {ManifestStore.FileName} at or above {startDirectory}. Run `aspire-addon adopt` in the scaffold's root first.");

        var findings = Findings(root, ManifestStore.Load(root));
        if (json) output.WriteLine(JsonSerializer.Serialize(new { findings }, JsonOutput));
        else if (findings.Count == 0) output.WriteLine("infra check: every local resource has its Azure twin, state is in Azure, no production, no VMs.");
        else
        {
            output.WriteLine($"infra check: {findings.Count} finding(s)");
            foreach (var f in findings) output.WriteLine($"  {f.File}  {f.Problem}");
        }
        return findings.Count == 0 ? 0 : 1;
    }

    private static List<InfraFinding> Findings(string root, Manifest manifest)
    {
        var findings = new List<InfraFinding>();
        bool Has(string rel) => File.Exists(Path.Combine(root, rel)) || Directory.Exists(Path.Combine(root, rel));
        string Text(string rel) => File.Exists(Path.Combine(root, rel)) ? File.ReadAllText(Path.Combine(root, rel)) : "";

        if (!Has("IaC")) return [new("IaC/", $"missing; {AdoptHint}")];

        if (!AzureBackend().IsMatch(Text("IaC/backend.tf")))
            findings.Add(new("IaC/backend.tf", $"state is not in Azure Storage (no azurerm backend); {AdoptHint}"));
        if (Text("IaC/providers.tf").Contains("tfc_azure_dynamic_credentials"))
            findings.Add(new("IaC/providers.tf", $"signs in as only HCP Terraform could; {AdoptHint}"));
        if (!Has("IaC/envs/ephemeral.tfvars"))
            findings.Add(new("IaC/envs/ephemeral.tfvars", $"missing, so a job preview has nothing to apply; {AdoptHint}"));
        if (Has("IaC/envs/prod.tfvars") && !OptsIntoProduction(root))
            findings.Add(new("IaC/envs/prod.tfvars", $"production is out of scope unless it sets production = true; {AdoptHint}, which removes it"));
        if (!Text("IaC/guards.tf").Contains("\"no_production\""))
            findings.Add(new("IaC/guards.tf", $"missing its no_production guard, so nothing refuses a prod plan; {AdoptHint}"));

        var workflow = Text(".github/workflows/deploy.yml");
        if (workflow.Length == 0)
            findings.Add(new(".github/workflows/deploy.yml", $"missing; {AdoptHint}"));
        else if (PushTrigger().IsMatch(workflow))
            findings.Add(new(".github/workflows/deploy.yml", $"deploys on push; it must be dispatch-only; {AdoptHint}"));
        else if (!workflow.Contains(LockedWorkflow))
            findings.Add(new(".github/workflows/deploy.yml", $"does not run Terraform in the locked workflow, so Azure refuses its sign-in; {AdoptHint}"));
        if (!Has(".github/workflows/destroy.yml"))
            findings.Add(new(".github/workflows/destroy.yml", $"missing, so a preview cannot be taken down; {AdoptHint}"));

        foreach (var tf in Directory.EnumerateFiles(Path.Combine(root, "IaC"), "*.tf", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, tf).Replace('\\', '/');
            if (rel.Contains("/.terraform/")) continue;
            if (Forbidden().Match(File.ReadAllText(tf)) is { Success: true } m)
                findings.Add(new(rel, $"declares {m.Value.Trim()}; compute is Container Apps or Function Apps, never VMs or clusters"));
        }

        var module = $"database-{manifest.DbProvider}";
        if (!Has($"IaC/modules/{module}") || !Text("IaC/database.tf").Contains($"./modules/{module}\""))
            findings.Add(new("IaC/database.tf", $"the data store is {manifest.DbProvider}, so database.tf must use ./modules/{module}"));

        var apphost = Text(".aspire/apphost.cs");
        var seen = new HashSet<string>();
        foreach (Match call in AppHostResource().Matches(apphost))
        {
            var (kind, name) = (call.Groups[1].Value, call.Groups[2].Value);
            var label = $"Add{kind}(\"{name}\")";
            var twin = InfraMap.Resolve(kind, name);
            if (twin is null)
                findings.Add(new(".aspire/apphost.cs", $"{label} has no Azure twin in IaC/RESOURCE-MAP.md; add a row and a twin, and record the gap as a lesson"));
            else if (twin.File is not null && seen.Add(twin.File) && !Has($"IaC/{twin.File}"))
                findings.Add(new($"IaC/{twin.File}", $"missing; {label} needs its {twin.Azure} twin"));
        }

        // Vite serves index.html for any client-side route; a Static Web App does only with a
        // navigationFallback, and without one a deep link or a refresh is a 404 (J-019).
        const string SwaConfig = "src/ui/react/public/staticwebapp.config.json";
        if (Has("IaC/frontend.react.tf") && !Text(SwaConfig).Contains("\"navigationFallback\""))
            findings.Add(new(SwaConfig, "has no navigationFallback, so opening or refreshing a client-side route is a 404 on the Static Web App"));

        // The Blazor host's service worker hides it once installed; a first visit to a deep link is still a 404 (J-062).
        var blazorUi = Path.Combine(root, "src", "ui", "blazor");
        if (Has("IaC/frontend.blazor-web.tf") && Directory.Exists(blazorUi))
            foreach (var host in Directory.GetDirectories(blazorUi, "*.Blazor.Maui.Web"))
            {
                var config = $"src/ui/blazor/{Path.GetFileName(host)}/wwwroot/staticwebapp.config.json";
                if (!Text(config).Contains("\"navigationFallback\""))
                    findings.Add(new(config, "has no navigationFallback, so opening a client-side route directly is a 404 on the Static Web App"));
            }

        findings.AddRange(TracePage(root, Text("IaC/outputs.tf")));
        return findings;
    }

    /// <summary>
    /// The factory's telemetry check opens <c>trace_page_path</c> on every preview and follows its call for
    /// <c>trace_resource</c>. A job that moved the page left the check on a "Page not found" (J-068).
    /// </summary>
    private static IEnumerable<InfraFinding> TracePage(string root, string hcl)
    {
        string? Output(string name) => LiteralOutput().Matches(hcl).FirstOrDefault(m => m.Groups[1].Value == name)?.Groups[2].Value;

        // An expression, or an older scaffold without the output, is not judged.
        if (Output("trace_page_path") is not { Length: > 0 } page || page.Contains('$')) yield break;

        // The preview's front end is React when there is one.
        var react = Routes(Path.Combine(root, "src", "ui", "react", "src", "routes"), "*.tsx", ReactRoute());
        var routes = react.Count > 0 ? react : Routes(Path.Combine(root, "src", "ui", "blazor"), "*.razor", BlazorPage());
        if (routes.Count == 0) yield break;

        if (!routes.Any(route => Answers(route, page)))
            yield return new("IaC/outputs.tf", $"trace_page_path is \"{page}\", which no {(react.Count > 0 ? "React route" : "Blazor page")} answers; name the page that lists the resource, and the resource in trace_resource");
        else if (Segments(page).Length == 0 && string.IsNullOrEmpty(Output("trace_resource")))
            yield return new("IaC/outputs.tf", "trace_page_path is \"/\", which names no API resource; add a trace_resource output with the one it reads");
    }

    private static List<string> Routes(string directory, string pattern, Regex route) => !Directory.Exists(directory) ? [] :
        [.. Directory.EnumerateFiles(directory, pattern, SearchOption.AllDirectories).SelectMany(f => route.Matches(File.ReadAllText(f))).Select(m => m.Groups[1].Value)];

    // TanStack's pathless segments (_layout) are not in the address; $id and {id:int} answer any one segment.
    private static bool Answers(string route, string page)
    {
        var (want, have) = (Segments(page), Segments(route).Where(s => s[0] != '_').ToArray());
        return want.Length == have.Length && want.Zip(have).All(p => p.Second[0] is '$' or '{' || p.First.Equals(p.Second, StringComparison.OrdinalIgnoreCase));
    }

    private static string[] Segments(string path) => path.Split('?', '#')[0].Split('/', StringSplitOptions.RemoveEmptyEntries);

    public int Adopt(string startDirectory)
    {
        var root = ManifestStore.FindRoot(startDirectory);
        if (root is null) return Refuse($"No {ManifestStore.FileName} at or above {startDirectory}. Run `aspire-addon adopt` in the scaffold's root first.");
        var manifest = ManifestStore.Load(root);

        // The installed pack, not the one the scaffold was made with: bringing the infra forward is
        // the point. Only pack-owned infra files are taken from it.
        var installed = runner.InstalledPackVersion();
        if (installed is null) return Refuse($"{DotnetNewRunner.PackageId} is not installed.");

        var temp = Directory.CreateTempSubdirectory("aspire-infra-").FullName;
        try
        {
            runner.Instantiate("aspire-base", temp,
                ["-n", manifest.Name, "--resource", manifest.Resource, "--dbProvider", manifest.DbProvider]);

            var written = new List<string>();
            if (!Directory.Exists(Path.Combine(root, "IaC")))
            {
                foreach (var file in Directory.EnumerateFiles(Path.Combine(temp, "IaC"), "*", SearchOption.AllDirectories))
                    written.Add(Copy(temp, root, Path.GetRelativePath(temp, file).Replace('\\', '/')));
            }
            else
            {
                written.AddRange(PackOwned.Where(rel => rel.StartsWith("IaC/") && File.Exists(Path.Combine(temp, rel)))
                    .Select(rel => Copy(temp, root, rel)));
                written.AddRange(PackSeeded.Where(rel => !File.Exists(Path.Combine(root, rel)) && File.Exists(Path.Combine(temp, rel)))
                    .Select(rel => Copy(temp, root, rel)));
            }
            written.AddRange(PackOwned.Where(rel => !rel.StartsWith("IaC/") && File.Exists(Path.Combine(temp, rel)))
                .Select(rel => Copy(temp, root, rel)));

            // The pack's tfvars say include_events = false; a scaffold with the events slice needs the
            // eventstore in its previews and staging too.
            if (manifest.AddOns.Any(a => a.Id == "events"))
            {
                foreach (var rel in written.Where(r => r.EndsWith(".tfvars")))
                {
                    var path = Path.Combine(root, rel);
                    File.WriteAllText(path, File.ReadAllText(path).Replace("include_events = false", "include_events = true"));
                }
            }

            var removed = new List<string>();
            foreach (var rel in Leftovers)
            {
                if (rel == "IaC/envs/prod.tfvars" && OptsIntoProduction(root)) continue;
                var path = Path.Combine(root, rel);
                if (File.Exists(path)) File.Delete(path);
                else if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                else continue;
                removed.Add(rel);
            }

            output.WriteLine($"aspire-addon infra adopt  (from {DotnetNewRunner.PackageId} {installed})");
            foreach (var rel in written) output.WriteLine($"  wrote    {rel}");
            foreach (var rel in removed) output.WriteLine($"  removed  {rel}");
            output.WriteLine("Run `aspire-addon infra check` next.");
            return 0;
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    private static string Copy(string from, string to, string rel)
    {
        var target = Path.Combine(to, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(Path.Combine(from, rel), target, overwrite: true);
        return rel;
    }

    private int Refuse(string message)
    {
        output.WriteLine($"Refused: {message}");
        return 1;
    }
}
