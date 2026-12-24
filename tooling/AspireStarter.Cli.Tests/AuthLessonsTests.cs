using System.Text.RegularExpressions;

namespace AspireStarter.Cli.Tests;

/// <summary>What J-022 learned the sign-in add-on must do, where no offline plan or test run can see it.</summary>
public sealed class AuthLessonsTests
{
    private static readonly string Entra = File.ReadAllText(RepoPaths.File("IaC/auth.entra-external.tf"));
    private static readonly string Wiring = File.ReadAllText(RepoPaths.Wiring("aspire-auth.wiring.md"));
    private static readonly string Auth = File.ReadAllText(RepoPaths.File("base-project/src/ui/react/src/lib/auth.ts"));
    private static readonly string Root = File.ReadAllText(RepoPaths.File("base-project/src/ui/react/src/routes/__root.tsx"));
    private static readonly string BlazorIndex = File.ReadAllText(RepoPaths.File("base-project/src/ui/blazor/Template.Blazor.Maui.Web/wwwroot/index.html"));
    private static readonly string BlazorSignIn = File.ReadAllText(RepoPaths.File("base-project/src/ui/blazor/Template.Blazor.Maui.Web/Auth/WebSignIn.cs"));
    private static readonly string Skill = File.ReadAllText(RepoPaths.File(".claude/skills/deploy-app/SKILL.md"));

    // Any later update to the app clears the URI otherwise, and sign-in fails with AADSTS500011.
    [Fact]
    public void TheApp_LeavesItsIdentifierUriToTheResourceThatOwnsIt()
    {
        Entra.ShouldContain("ignore_changes = [single_page_application, identifier_uris]");
    }

    // Terraform destroys in reverse: with this, both URI settings are gone before the service principal starts to go.
    // Side by side, Entra answered the second one "404 Request_ResourceNotFound" in 5 of 12 teardowns (J-068).
    [Theory]
    [InlineData("IaC/auth.entra-external.tf", "resource \"azuread_application_identifier_uri\" \"spa\"")]
    [InlineData("IaC/auth.redirects.react.tf", "resource \"azuread_application_redirect_uris\" \"react\"")]
    [InlineData("IaC/auth.redirects.blazor-web.tf", "resource \"azuread_application_redirect_uris\" \"blazor_web\"")]
    public void TheAppsUris_AreRemoved_BeforeItsServicePrincipal(string file, string resource)
    {
        var tf = File.ReadAllText(RepoPaths.File(file)).ReplaceLineEndings("\n");
        var block = tf[tf.IndexOf(resource, StringComparison.Ordinal)..];

        block[..block.IndexOf("\n}", StringComparison.Ordinal)].ShouldContain("depends_on = [azuread_service_principal.spa]");
    }

    // Entra External ID puts email in a token only as a configured optional claim.
    [Fact]
    public void TheApp_AsksForTheEmailClaim_InBothTokens()
    {
        Entra.ShouldContain("optional_claims");
        Entra.ShouldContain("access_token");
        Entra.ShouldContain("id_token");
    }

    [Fact]
    public void AnAdminEmail_ReachesTheApi_OnlyWhenItIsSet()
    {
        Entra.ShouldContain("variable \"auth_admin_email\"");
        Wiring.ShouldContain("Auth__AdminEmail");
        Wiring.ShouldContain("dynamic \"env\"");
    }

    // An ignored error is a sign-in that "just refreshes the page".
    [Fact]
    public void AFailedSignIn_IsCaught_AndShown()
    {
        Auth.ShouldContain("params.has('error')");
        Auth.ShouldContain("catch (failure)");
        Auth.ShouldContain("Could not reach the sign-in page");
        Root.ShouldContain("Sign-in did not complete");
    }

    // J-062: the Blazor library's OIDC client asks the provider's userinfo endpoint for the profile after sign-in. Entra's
    // is Microsoft Graph, which refuses a token issued for this app's API (401), and the whole sign-in then fails with
    // "There was an error signing in". The id token already carries the name.
    [Fact]
    public void TheBlazorHost_DoesNotAskGraphForTheProfile()
    {
        var library = BlazorIndex.IndexOf("AuthenticationService.js\"></script>", StringComparison.Ordinal);
        var off = BlazorIndex.IndexOf("loadUserInfo: false", StringComparison.Ordinal);
        var app = BlazorIndex.IndexOf("_framework/blazor.webassembly", StringComparison.Ordinal);

        library.ShouldBeGreaterThan(0);
        off.ShouldBeGreaterThan(library);
        app.ShouldBeGreaterThan(off);
        BlazorIndex.ShouldContain("AuthenticationService.createUserManagerCore =");
    }

    // The factory's sign-in smoke passes only when the app's own GET /api/me answered 200.
    [Fact]
    public void TheApp_AsksTheApiWhoSignedIn()
    {
        Auth.ShouldContain("fetch('/api/me'");
    }

    // J-062 had to add the call itself: the Blazor host signed in and never told the API.
    [Fact]
    public void TheBlazorHost_AsksTheApiWhoSignedIn()
    {
        BlazorSignIn.ShouldContain("await _currentUser.SignInStateChangedAsync(");
    }

    // Canaries 16 and 24: the link raced the new app with "The application id ... is invalid" (AADB2C,
    // a 400 the provider does not retry on its own), and J-023's preview did the same link fine.
    [Fact]
    public void TheUserFlowLink_WaitsForTheNewAppToReplicate()
    {
        var link = Entra[Entra.IndexOf("resource \"msgraph_resource_action\" \"user_flow_link\"", StringComparison.Ordinal)..];
        link = link[..link.IndexOf("resource \"random_password\"", StringComparison.Ordinal)];

        link.ShouldContain("error_message_regex");
        link.ShouldContain("The application id");
        link.ShouldContain("azuread_service_principal.spa");
    }

    // The message canary 24 failed on, word for word: a retry that does not match it never fires.
    [Fact]
    public void TheUserFlowLinkRetry_MatchesTheRealError()
    {
        var pattern = Regex.Match(Entra, "error_message_regex = \\[\"(.*?)\"\\]").Groups[1].Value;

        pattern.ShouldNotBeEmpty();
        Regex.IsMatch("The application id be067116-791b-48d6-b059-6d7b03470f65 is invalid", pattern).ShouldBeTrue();
    }

    // The ids belong in the target's tfvars, one source (J-022): a -var-file overrides the set anyway.
    [Fact]
    public void TheEntraIds_AreSaidToLiveInTheTargetsTfvars()
    {
        Entra.ShouldNotContain("on the HCP project's variable set.");
        Wiring.ShouldNotContain("on the HCP project's variable set");
        Entra.ShouldContain("IaC/envs/");
    }

    // Sign-in needs a second identity, in the External tenant; without its client id the providers use the main one.
    [Theory]
    [InlineData("azuread")]
    [InlineData("msgraph")]
    public void TheExternalTenantsProviders_SignInAsItsOwnApp(string provider)
    {
        var block = Entra[Entra.IndexOf($"provider \"{provider}\" {{", StringComparison.Ordinal)..];
        block[..block.IndexOf("\n}", StringComparison.Ordinal)].ShouldContain("var.entra_external_client_id");
    }

    [Fact]
    public void NoTerraform_ReadsHcpsCredentials()
    {
        foreach (var tf in Directory.EnumerateFiles(Path.GetDirectoryName(RepoPaths.File("IaC/providers.tf"))!, "*.tf"))
            File.ReadAllText(tf).ShouldNotContain("tfc_azure_dynamic_credentials", customMessage: tf);
    }

    // [RequireRole] reads the access token's top-level roles claim, which Entra sends for app roles; Keycloak puts
    // client roles under resource_access unless a mapper copies them up (specs/app-roles.md).
    [Fact]
    public void TheLocalRealm_SendsTheSpaClientsRolesAsTheRolesClaim()
    {
        using var realm = System.Text.Json.JsonDocument.Parse(File.ReadAllText(RepoPaths.File(".aspire/keycloak/app-realm.json")));
        var spa = realm.RootElement.GetProperty("clients").EnumerateArray().Single(c => c.GetProperty("clientId").GetString() == "spa");
        var mapper = spa.GetProperty("protocolMappers").EnumerateArray()
            .Single(m => m.GetProperty("protocolMapper").GetString() == "oidc-usermodel-client-role-mapper");
        var config = mapper.GetProperty("config");

        config.GetProperty("usermodel.clientRoleMapping.clientId").GetString().ShouldBe("spa");
        config.GetProperty("claim.name").GetString().ShouldBe("roles");
        config.GetProperty("multivalued").GetString().ShouldBe("true");
        config.GetProperty("access.token.claim").GetString().ShouldBe("true");
    }

    [Fact]
    public void TheDeploySkill_SaysWhatToDoAboutAnOrphanFromACutOffApply()
    {
        Skill.ShouldContain("needs to be imported");
    }
}
