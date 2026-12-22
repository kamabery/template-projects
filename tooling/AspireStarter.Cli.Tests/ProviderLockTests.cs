using System.Text.RegularExpressions;

namespace AspireStarter.Cli.Tests;

/// <summary>The one committed lock file ships in every scaffold, so it must be right whatever that scaffold leaves out.</summary>
public sealed class ProviderLockTests
{
    // J-061: only database-none's and the events add-on's storage module needs hashicorp/time, so in a postgres
    // scaffold `terraform init` rewrote the lock file, which left the job's clone dirty.
    [Fact]
    public void EveryLockedProvider_IsDeclaredAtTheRoot_SoNoScaffoldsInitChangesTheLockFile()
    {
        var versions = File.ReadAllText(RepoPaths.File("IaC/versions.tf"));
        var declared = Regex.Matches(versions, "source\\s*=\\s*\"([^\"]+)\"").Select(m => m.Groups[1].Value.ToLowerInvariant());
        var locked = Regex.Matches(File.ReadAllText(RepoPaths.File("IaC/.terraform.lock.hcl")), "provider \"registry\\.terraform\\.io/([^\"]+)\"")
            .Select(m => m.Groups[1].Value.ToLowerInvariant()).ToList();

        locked.ShouldNotBeEmpty();
        locked.Except(declared).ShouldBeEmpty();
    }
}
