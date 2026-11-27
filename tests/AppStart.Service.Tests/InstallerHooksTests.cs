using System.Diagnostics;
using AppStart.Service.Installation;

namespace AppStart.Service.Tests;

// spec: complete-uninstall/installation "Installer hooks without user interface", "Complete uninstallation in one step"
public class InstallerHooksTests
{
    private sealed class FakeSystem : IHookSystem
    {
        public bool IsAdministrator { get; set; } = true;
        public int ActivePolls { get; set; }
        public bool ServiceExists { get; set; } = true;
        public List<string> Calls { get; } = [];
        public TimeSpan Slept { get; private set; }

        public int Sc(string arguments)
        {
            Calls.Add("sc " + arguments);
            return arguments.StartsWith("query", StringComparison.Ordinal) && !ServiceExists ? 1060 : 0;
        }

        // Active for the first ActivePolls queries, then stopped.
        public bool ServiceIsActive()
        {
            Calls.Add("active?");
            return ActivePolls-- > 0;
        }

        public void EnsureEventSource() => Calls.Add("event source");
        public void WriteEvent(int id, EventLogEntryType type, string text) => Calls.Add($"event {id} {type}");

        public bool RunSetup(string arguments, TimeSpan wait, bool killOnTimeout)
        {
            Calls.Add($"setup {arguments} wait={wait.TotalSeconds} kill={killOnTimeout}");
            return true;
        }

        public void Sleep(TimeSpan duration) => Slept += duration;
        public void DeleteOwnVelopackLog() => Calls.Add("velopack log");
    }

    [Theory]
    [InlineData(new[] { "--veloapp-install", "1.0.0" }, true)]
    [InlineData(new[] { "--VELOAPP-UNINSTALL", "1.0.0" }, true)]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "--desktop-access-helper" }, false)]
    [InlineData(new[] { "--squirrel-install", "1.0.0" }, false)]
    public void Velopack_runs_only_for_hook_arguments(string[] args, bool expected) =>
        Assert.Equal(expected, InstallerHooks.IsHookInvocation(args));

    [Fact]
    public void Uninstall_as_administrator_deletes_the_service_then_removes_setup_and_data()
    {
        var system = new FakeSystem { ActivePolls = 2 };

        new InstallerHooks(system).Uninstalling();

        var relevant = system.Calls.Where(c => c != "active?").ToList();
        Assert.Equal(
        [
            "sc stop AppStart",
            "sc delete AppStart",
            "setup uninstall --from-installer wait=45 kill=True",
            "velopack log",
        ], relevant);
    }

    [Fact]
    public void Uninstall_without_administrator_rights_changes_nothing_and_writes_event_1500()
    {
        var system = new FakeSystem { IsAdministrator = false, ActivePolls = 100 };

        new InstallerHooks(system).Uninstalling();

        Assert.Equal(["event 1500 Warning"], system.Calls);
    }

    [Fact]
    public void Uninstall_hook_stays_within_the_velopack_limit()
    {
        // Velopack kills the uninstall hook after 60 s; worst case: service never stops, removal hits its wait.
        var system = new FakeSystem { ActivePolls = int.MaxValue };

        new InstallerHooks(system).Uninstalling();

        Assert.True(system.Slept + InstallerHooks.RemoveWait < TimeSpan.FromSeconds(58), $"{system.Slept} + {InstallerHooks.RemoveWait}");
    }

    [Fact]
    public void Install_hook_restarts_a_still_running_old_service_from_the_new_file()
    {
        var system = new FakeSystem { ActivePolls = 3 };

        new InstallerHooks(system).Installed(@"C:\Program Files\AppStart\current\AppStart.Service.exe");

        var relevant = system.Calls.Where(c => c != "active?").ToList();
        Assert.Equal("sc stop AppStart", relevant[0]);
        Assert.Contains(@"sc config AppStart binPath= ""\""C:\Program Files\AppStart\current\AppStart.Service.exe\"""" start= auto obj= LocalSystem", relevant);
        Assert.True(relevant.IndexOf("sc start AppStart") > relevant.IndexOf("event source"));
        Assert.Equal("setup verify wait=10 kill=False", relevant[^1]);
        Assert.Equal("setup startmenu --create wait=8 kill=True", relevant[^2]);
    }

    [Fact]
    public void Install_hook_creates_a_missing_service_without_stopping()
    {
        var system = new FakeSystem { ServiceExists = false };

        new InstallerHooks(system).Installed(@"C:\Program Files\AppStart\current\AppStart.Service.exe");

        Assert.DoesNotContain("sc stop AppStart", system.Calls);
        Assert.Contains(system.Calls, c => c.StartsWith("sc create AppStart", StringComparison.Ordinal) && c.Contains("DisplayName= \"AppStart\"", StringComparison.Ordinal));
    }

    [Fact]
    public void Install_hook_stays_within_the_velopack_limit()
    {
        // Velopack kills the install hook after 30 s (sc.exe calls take well under a second each).
        var system = new FakeSystem { ActivePolls = int.MaxValue };

        new InstallerHooks(system).Installed(@"C:\x\AppStart.Service.exe");

        Assert.True(system.Slept + InstallerHooks.StartMenuWait + InstallerHooks.VerifyWait < TimeSpan.FromSeconds(28));
    }
}
