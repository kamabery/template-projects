namespace AspireStarter.Cli.Tests;

/// <summary>What a failed first deploy taught (J-070).</summary>
public sealed class RegistryLessonsTests
{
    // A container app pulls its image as soon as it is created. Side by side with the assignment that lets it, Azure
    // answered "unable to pull image using Managed identity", and the half-made app then blocked the next apply.
    [Theory]
    [InlineData("IaC/containerapp.api.tf", "resource \"azurerm_container_app\" \"api\"")]
    [InlineData("IaC/containerapp.events.tf", "resource \"azurerm_container_app\" \"events\"")]
    public void AContainerApp_WaitsForItsPullPermission(string file, string resource)
    {
        var tf = File.ReadAllText(RepoPaths.File(file)).ReplaceLineEndings("\n");
        var block = tf[tf.IndexOf(resource, StringComparison.Ordinal)..];

        block[..block.IndexOf("\n}", StringComparison.Ordinal)].ShouldContain("depends_on = [azurerm_role_assignment.acr_pull]");
    }
}
