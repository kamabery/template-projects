using System.Diagnostics;
using System.Text.RegularExpressions;

namespace AspireStarter.Cli.Tests;

public sealed class DeployWorkflowTests
{
    private static readonly string Workflow = File.ReadAllText(RepoPaths.File("base-project/.github/workflows/deploy.yml"));

    // J-026: a redeploy that changed only src/ui/ takes 1 min 23 s, against about 10 for a full one.
    // The factory passes `since` only when the branch's deploy.yml declares it (5813a47).
    [Fact]
    public void TheWorkflow_DeclaresSince_AndChecksOutEnoughHistoryToUseIt()
    {
        Workflow.ShouldContain("      since:");
        Workflow.ShouldContain("fetch-depth: 0");
        Workflow.ShouldContain("bash .github/scripts/front-end-only.sh");
    }

    private const string Locked = "    uses: kamabery/ai-factory/.github/workflows/preview-terraform.yml@main\n";

    // This file is on the job's branch, where an agent can edit it, so it holds no identity that can apply. Azure lets
    // that one sign in only from the locked workflow.
    [Theory]
    [InlineData("current", "outputs")]
    [InlineData("registry", "registry")]
    [InlineData("apply", "apply")]
    public void Terraform_RunsOnlyInTheLockedWorkflow(string job, string action)
    {
        Job(job).ShouldContain(Locked);
        Job(job).ShouldContain($"      action: {action}\n");
        Workflow.ShouldNotContain("setup-terraform");
        Workflow.ShouldNotContain("TF_API_TOKEN");
        Workflow.ShouldNotContain("terraform output -");
    }

    // The preview is torn down by Terraform too, at the commit it was applied at and never beside an apply of it.
    [Fact]
    public void TheDestroy_RunsInTheLockedWorkflow_AtTheCommitItIsGiven()
    {
        var destroy = File.ReadAllText(RepoPaths.File("base-project/.github/workflows/destroy.yml")).ReplaceLineEndings("\n");

        destroy.ShouldContain(Locked);
        destroy.ShouldContain("      action: destroy\n");
        destroy.ShouldContain("      commit: ${{ inputs.commit }}\n");
        // Every preview's destroy runs on main, so the factory tells its own run from another's by this name.
        destroy.ShouldContain("\nrun-name: destroy ${{ inputs.environment }}\n");
        destroy.ShouldContain("  group: deploy-${{ inputs.environment }}\n");
        Workflow.ReplaceLineEndings("\n").ShouldContain("  group: deploy-${{ inputs.environment }}\n");
    }

    // build and everything after it hang off registry, which is skipped only when `current` found the preview up: a
    // fresh or swept preview has no front end to publish to, so it must take the full path whatever changed.
    [Fact]
    public void AFrontEndOnlyDeploy_SkipsTheApplies_OnlyWhenThePreviewIsUp()
    {
        Job("current").ShouldContain("if: needs.decide.outputs.front_end_only == 'true'");
        Job("registry").ShouldContain("!contains(needs.current.outputs.outputs, '\"react_url\"')");
        Job("registry").ShouldContain("!contains(needs.current.outputs.outputs, '\"blazor_web_url\"')");
        Job("build").ShouldContain("needs.registry.result == 'success'");
        Job("apply").ShouldContain("needs.build.result == 'success'");
        Job("publish").ShouldContain("(needs.registry.result == 'skipped' && needs.current.result == 'success')");
    }

    // A failed `current` (Azure refusing the sign-in, say) says nothing about whether the preview is up.
    [Fact]
    public void AFailedReadOfThePreview_StopsTheDeploy()
    {
        Job("registry").ShouldContain("needs.current.result != 'failure'");
    }

    // The locked workflow leaves secrets out of its outputs, so the publish reads them from Azure, masked.
    [Theory]
    [InlineData("publish the React front end", "react")]
    [InlineData("publish the Blazor WebAssembly front end", "blazor")]
    public void AStaticWebAppsToken_IsReadFromAzure_AndMasked(string step, string app)
    {
        Step(step).ShouldContain($"ends_with(name, '-{app}-$TF_ENV')");
        Step(step).ShouldContain("az staticwebapp secrets list");
        Step(step).ShouldContain("echo \"::add-mask::$token\"");
        File.ReadAllText(RepoPaths.File($"IaC/frontend.{(app == "react" ? "react" : "blazor-web")}.tf"))
            .ShouldContain($"\"stapp-${{local.base_name}}-{app}-${{var.environment}}\"");
    }

    [Theory]
    [InlineData("j012", true)]
    [InlineData("dev", false)]
    [InlineData("prod", false)]
    public void OnlyAJobPreview_IsDeployed(string environment, bool allowed)
    {
        var pattern = Regex.Match(Step("refuse anything but a job preview"), @"=~ (\S+) \]\]").Groups[1].Value;
        pattern.ShouldNotBeEmpty();
        Regex.IsMatch(environment, pattern).ShouldBe(allowed);
    }

    // An `echo "X=$(terraform output -raw x)"` cannot fail the step: echo succeeds whatever the read did,
    // and the empty value fails three steps later (DB_SERVER_RG, 2026-11-18). One read, and an empty
    // required output fails here.
    // 2026-11-20, factory J-003 (the first SQLite preview): `az storage file ... --auth-mode login` failed, first on
    // "--enable-file-backup-request-intent is required", then for want of a file-share data role the deployer doesn't
    // hold. The account keeps shared keys on for the Container Apps mount, and Contributor can list them.
    [Fact]
    public void TheSqliteSeed_ReachesTheShareWithTheAccountKey()
    {
        var seed = Step("seed the SQLite file if the share is empty");
        seed.ShouldNotContain("--auth-mode login");
        seed.Split("az storage file ").Length.ShouldBe(3);
        seed.Split("--auth-mode key").Length.ShouldBe(3);
    }

    [Fact]
    public void ReadOutputs_ReadsOnce_AndFailsOnAnEmptyRequiredOutput()
    {
        var step = Step("read outputs");
        step.ShouldNotContain("terraform output -raw");
        step.ShouldContain("for k in $required resource_group_name key_vault_name database_provider appdb_connection_secret_name; do");
    }

    // appservice-free (spec B) has no registry, so acr_name is null there and required only on Container Apps.
    [Fact]
    public void ReadOutputs_RequiresTheRegistry_OnlyOnContainerApps()
    {
        var step = Step("read outputs");
        step.ShouldContain("""if [ "$HOSTING" = "appservice-free" ]; then required=web_app_name; else required=acr_name; fi""");
        step.ShouldContain("echo \"WEB_APP_NAME=$(out web_app_name)\"");
    }

    // The hosting is a tfvars setting (IaC/README.md, "Hosting on App Service F1"), read before anything branches on it.
    [Fact]
    public void TheDeployPath_ReadsTheHostingFromTheEnvironmentsTfvars()
    {
        var step = Step("decide the deploy path");
        step.ShouldContain("""hosting=$(sed -nE 's/^[[:space:]]*hosting[[:space:]]*=[[:space:]]*"([^"]*)".*/\1/p' IaC/envs/ephemeral.tfvars | tail -1)""");
        step.ShouldContain("echo \"hosting=${hosting:-containerapps}\" >> \"$GITHUB_OUTPUT\"");
    }

    // On App Service the UI ships inside the API's zip, so a front-end-only deploy is the full deploy.
    [Fact]
    public void AnAppServiceDeploy_AlwaysTakesTheFullPath()
    {
        var step = Step("decide the deploy path");
        step.ShouldContain("""elif [ "${hosting:-containerapps}" = "appservice-free" ]; then""");
        step.IndexOf("appservice-free\" ]; then", StringComparison.Ordinal)
            .ShouldBeLessThan(step.IndexOf("front_end_only=true", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("build and push images")]
    [InlineData("publish the React front end")]
    [InlineData("publish the Blazor WebAssembly front end")]
    public void AnAppServiceDeploy_SkipsTheImagesAndTheStaticWebApps(string step)
    {
        Condition(step).ShouldContain("env.HOSTING != 'appservice-free'");
    }

    // dbProvider none has no server and no migrations project: the table is the IaC's.
    [Theory]
    [InlineData("open the database firewall for this runner")]
    [InlineData("apply the schema")]
    [InlineData("close the database firewall")]
    public void ANoneStore_SkipsTheDatabaseSteps(string step)
    {
        Condition(step).ShouldContain("env.DB_PROVIDER != 'none'");
    }

    // The spike's shape (specs/appservice-free-hosting.md): code on the .NET 10 stack, the UI in the API's wwwroot
    // (SpaHostingConfigurator serves it once index.html is there), a zip through az webapp deploy.
    [Fact]
    public void AnAppServiceDeploy_PublishesTheApiAsAZip_WithTheUiInItsWwwroot()
    {
        Condition("publish the API to App Service").ShouldBe("if: env.HOSTING == 'appservice-free'");
        var step = Step("publish the API to App Service");
        step.ShouldContain("dotnet publish \"$api_project\" -c Release -r linux-x64 --self-contained false -o \"$out\"");
        step.ShouldContain("cp -r src/ui/react/dist/. \"$out/wwwroot/\"");
        step.ShouldContain("cp -r \"$RUNNER_TEMP/blazor/wwwroot/.\" \"$out/wwwroot/\"");
        step.ShouldContain("az webapp deploy --resource-group \"$RG_NAME\" --name \"$WEB_APP_NAME\" --src-path \"$RUNNER_TEMP/api.zip\" --type zip");
    }

    // F1's first request after a start took 35-45 s in the spike. The deploy waits it out, so the factory's smoke meets
    // a warm app rather than timing out on a cold one.
    [Fact]
    public void AnAppServiceDeploy_WaitsForTheColdStart()
    {
        var step = Step("publish the API to App Service");
        step.ShouldContain("for i in $(seq 1 24); do");
        step.ShouldContain("curl -fsS --max-time 30 \"$api_url/alive\"");
    }

    // GitHub's OIDC token lives five minutes and the full apply takes longer; with dbProvider none nothing signs in
    // between, so az webapp deploy would present an expired assertion (AADSTS700024, as the schema step once did).
    [Fact]
    public void AnAppServiceDeploy_SignsInAgain_BeforeTheZip()
    {
        var workflow = Workflow.ReplaceLineEndings("\n");
        var publish = workflow.IndexOf("- name: publish the API to App Service", StringComparison.Ordinal);
        var login = workflow.LastIndexOf("- if: env.HOSTING == 'appservice-free'\n        uses: azure/login@v2", publish, StringComparison.Ordinal);
        login.ShouldBeGreaterThan(-1);
        workflow[login..publish].ShouldNotContain("- name: ");
    }

    // The events hosts create no schema outside Development, so on an empty store one dies at startup with
    // 42P01, relation "event_store.wolverine_nodes" does not exist. Found before the first events deploy, 2026-12-15.
    [Fact]
    public void AnEventsDeploy_AppliesTheEventStoresSchema_WhileTheFirewallIsOpen()
    {
        var step = Step("apply the event store's schema");
        Condition("apply the event store's schema").ShouldBe("if: env.EVENTSTORE_SECRET != '' && env.DB_PROVIDER != 'sqlite'");
        step.ShouldContain("ConnectionStrings__eventstore=\"$conn\" dotnet run --project \"$events_project\" --no-launch-profile -c Release -- schema");
        Workflow.ShouldContain("echo \"EVENTSTORE_SECRET=$(out eventstore_connection_secret_name)\"");
        File.ReadAllText(RepoPaths.File("IaC/outputs.tf")).ShouldContain("output \"eventstore_connection_secret_name\"");

        var at = Workflow.IndexOf("- name: apply the event store's schema", StringComparison.Ordinal);
        at.ShouldBeGreaterThan(Workflow.IndexOf("- name: apply the schema", StringComparison.Ordinal));
        at.ShouldBeLessThan(Workflow.IndexOf("- name: close the database firewall", StringComparison.Ordinal));
    }

    [Fact]
    public void ASqliteEventStore_IsSeededOnce_LikeTheApisFile()
    {
        var step = Step("seed the SQLite event store if the share has none");
        Condition("seed the SQLite event store if the share has none").ShouldBe("if: env.EVENTSTORE_SECRET != '' && env.DB_PROVIDER == 'sqlite'");
        step.ShouldContain("--path eventstore.db --auth-mode key --query exists");
        step.ShouldContain("-- schema");
        step.Split("--auth-mode key").Length.ShouldBe(3);
    }

    [Theory]
    [InlineData("template.events")]
    [InlineData("template.events.polecat")]
    [InlineData("template.events.fisher")]
    public void EveryEventsHost_HasTheSchemaCommand(string host)
    {
        File.ReadAllText(RepoPaths.File($"event-project/src/{host}/Program.cs")).ShouldContain("if (args is [\"schema\"])");
    }

    // A step's `if:` line.
    private static string Condition(string name) =>
        Step(name).Split('\n').Select(l => l.Trim()).First(l => l.StartsWith("if:", StringComparison.Ordinal));

    [Theory]
    [InlineData("base-project/.github/scripts/front-end-only.sh")]
    [InlineData("base-project/.github/scripts/front-end-only.test.sh")]
    public void TheDecisionScripts_Ship_WithoutACarriageReturn(string rel)
    {
        File.ReadAllText(RepoPaths.File(rel)).ShouldNotContain("\r");
    }

    // The shared server's isolation, which only tooling/verify/postgres-roles.ps1 can run: without the
    // REVOKE any login can connect to any preview's database.
    [Fact]
    public void APreviewsDatabases_AreClosedToEveryOtherLogin()
    {
        LoginStep().ShouldContain("REVOKE ALL ON DATABASE %I FROM PUBLIC");
    }

    // Without the name filter this drops every role that owns no database, on a server previews share.
    [Fact]
    public void TheSweep_OnlyTouchesPreviewRoles()
    {
        LoginStep().ShouldContain(@"r.rolname LIKE 'preview\_%' AND");
    }

    // Unlocked, a sweep dropped a role another deploy had just created, and 12 of 20 pairs of sweeps
    // failed with "could not find tuple for role". See tooling/verify/postgres-roles.ps1.
    [Theory]
    [InlineData("CREATE ROLE")]
    [InlineData("DROP ROLE")]
    public void RolesChange_InOneTransaction_UnderTheOneLock(string statement)
    {
        LoginStep().ShouldContain($"""
            BEGIN;
            SELECT pg_advisory_xact_lock(7242001);
            SELECT format('{statement}
            """.ReplaceLineEndings("\n").Replace("\n", "\n          "));
    }

    // A job's text, from its id to the next job's.
    private static string Job(string id)
    {
        var workflow = Workflow.ReplaceLineEndings("\n");
        var jobs = workflow[workflow.IndexOf("\njobs:\n", StringComparison.Ordinal)..];
        var job = Regex.Match(jobs, $@"^  {id}:\n(?:(?!  \w+:\n).*\n?)*", RegexOptions.Multiline).Value;
        job.ShouldNotBeEmpty(id);
        return job;
    }

    // A step's text, from its name to the next step's.
    private static string Step(string name)
    {
        var workflow = Workflow.ReplaceLineEndings("\n");
        var marker = $"- name: {name}\n";
        var from = workflow.IndexOf(marker, StringComparison.Ordinal);
        from.ShouldBeGreaterThan(-1, name);
        var next = workflow.IndexOf("- name: ", from + marker.Length, StringComparison.Ordinal);
        return workflow[from..(next < 0 ? workflow.Length : next)];
    }

    private static string LoginStep()
    {
        var workflow = Workflow.ReplaceLineEndings("\n");
        var from = workflow.IndexOf("- name: create the preview's database login", StringComparison.Ordinal);
        return workflow[from..workflow.IndexOf("# Migrations are Development-only", from, StringComparison.Ordinal)];
    }

    // The decision itself, not its text: the script's own cases run against a throwaway git repo.
    [Fact]
    public async Task TheDecisionScript_PassesItsOwnCases()
    {
        var output = await RunTest("base-project/.github/scripts/front-end-only.test.sh");

        output.ShouldContain("ok   file renamed into src/ui/", Case.Sensitive, output);
    }

    // Runs a script's own test file under bash; it must exit 0.
    private static async Task<string> RunTest(string rel)
    {
        var info = new ProcessStartInfo(Bash())
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.ArgumentList.Add(RepoPaths.File(rel).Replace('\\', '/'));

        using var process = Process.Start(info)!;
        var stderr = process.StandardError.ReadToEndAsync();
        var stdout = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        var output = stdout + await stderr;

        process.ExitCode.ShouldBe(0, output);
        return output;
    }

    // On Windows a bare "bash" can resolve to WSL, which cannot see this path.
    private static string Bash()
    {
        var git = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin", "bash.exe");
        return OperatingSystem.IsWindows() && File.Exists(git) ? git : "bash";
    }

    // A Windows checkout with core.autocrlf would otherwise give bash a CRLF script.
    [Theory]
    [InlineData(".gitattributes")]
    [InlineData("base-project/.gitattributes")]
    public void ShellScripts_StayLf_InTheTemplateAndInAScaffold(string rel)
    {
        File.ReadAllText(RepoPaths.File(rel)).ShouldContain("*.sh text eol=lf");
    }
}
