using System.Security.Principal;
using AppStart.Setup.Engine.Accounts;

namespace AppStart.Setup.Tests.Accounts;

// spec: complete-uninstall/installation "Profile in use"
public class ProfileLocksTests
{
    [Fact]
    public void Message_names_the_programs_and_the_loaded_registry() =>
        Assert.Equal(
            "Files in the profile held by: SearchIndexer (PID 4321), powershell (PID 88); registry of the account loaded: yes.",
            ProfileLocks.Format([("SearchIndexer", 4321), ("powershell", 88)], hiveLoaded: true));

    [Fact]
    public void Message_says_when_no_program_was_found() =>
        Assert.Equal(
            "Files in the profile held by: no program found; registry of the account loaded: no.",
            ProfileLocks.Format([], hiveLoaded: false));

    // Real Restart Manager: a file this test holds open is reported with this process.
    [Fact]
    public void Restart_manager_finds_the_process_holding_a_file()
    {
        var file = Path.Combine(Path.GetTempPath(), $"appstart-lock-{Guid.NewGuid():N}.tmp");
        try
        {
            using (new FileStream(file, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                var holders = ProfileLocks.Holders([file]);

                Assert.Contains(holders, h => h.Id == Environment.ProcessId);
            }
        }
        finally
        {
            File.Delete(file);
        }
    }

    // Read-only against the real system: an account without a profile gives a message, never an exception.
    [Fact]
    public void Describe_of_an_unknown_account_does_not_throw() =>
        Assert.StartsWith("Files in the profile held by: no program found",
            ProfileLocks.Describe(new SecurityIdentifier("S-1-5-21-1-2-3-999999")), StringComparison.Ordinal);
}
