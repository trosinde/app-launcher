using System.Security.Principal;
using System.Text;
using System.Xml.Linq;
using AppStart.Setup.Engine.Accounts;

namespace AppStart.Setup.Tests.Accounts;

// spec: complete-uninstall/installation "Profile held only by Windows"
public class ProfileCleanupAtRestartTests
{
    private static readonly SecurityIdentifier Sid = new("S-1-5-21-1-2-3-1014");
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    [Theory]
    [InlineData(true, "System:4,Registry:104", true)]   // found on the test VM: a Windows service keeps the hive open
    [InlineData(true, "System:4", true)]
    [InlineData(true, "System:4,powershell:88", false)] // a program holds files: the technician must close it
    [InlineData(false, "System:4,Registry:104", false)] // hive not loaded: something else
    [InlineData(true, "", false)]                         // nothing found: no proof, keep failing
    public void Only_windows_holding_a_loaded_hive_allows_the_deferred_deletion(bool hiveLoaded, string holders, bool expected)
    {
        var list = holders.Length == 0
            ? []
            : holders.Split(',').Select(h => (h.Split(':')[0], int.Parse(h.Split(':')[1], System.Globalization.CultureInfo.InvariantCulture))).ToList();

        Assert.Equal(expected, ProfileLocks.HeldOnlyByWindows(new ProfileLocks.Locks(list, hiveLoaded)));
    }

    [Fact]
    public void Startup_task_runs_once_at_boot_as_system()
    {
        var xml = ProfileCleanupAtRestart.TaskXml(Sid);
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-16\"?>", xml, StringComparison.Ordinal);

        var task = XDocument.Parse(xml).Root!;
        Assert.NotNull(task.Element(Ns + "Triggers")!.Element(Ns + "BootTrigger"));
        Assert.Equal("S-1-5-18", task.Descendants(Ns + "UserId").Single().Value);
        Assert.Equal(@"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe", task.Descendants(Ns + "Command").Single().Value);
    }

    [Fact]
    public void Script_deletes_the_profile_and_then_the_task_itself()
    {
        var arguments = XDocument.Parse(ProfileCleanupAtRestart.TaskXml(Sid)).Descendants(Ns + "Arguments").Single().Value;
        var encoded = arguments.Split(' ').Last();
        var script = Encoding.Unicode.GetString(Convert.FromBase64String(encoded));

        Assert.Equal(ProfileCleanupAtRestart.Script(Sid), script);
        Assert.Contains("SID='S-1-5-21-1-2-3-1014'", script, StringComparison.Ordinal);
        Assert.Contains("$ErrorActionPreference = 'Stop'", script, StringComparison.Ordinal); // task stays if deleting fails
        Assert.True(script.IndexOf("Remove-CimInstance", StringComparison.Ordinal) < script.IndexOf("/Delete /TN 'AppStart profile cleanup S-1-5-21-1-2-3-1014'", StringComparison.Ordinal));
    }
}
