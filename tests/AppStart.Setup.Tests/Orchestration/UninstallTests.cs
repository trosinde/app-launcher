using System.Security;
using System.Security.Principal;
using AppStart.Core.Configuration;
using AppStart.Setup.Engine;
using AppStart.Setup.Engine.Removal;

namespace AppStart.Setup.Tests.Orchestration;

/// <summary>Records the system operations of the uninstallation in order.</summary>
internal sealed class FakeCleanup(List<string> log) : IUninstallCleanup
{
    public string? ProductCode { get; set; } = "{11111111-2222-3333-4444-555555555555}";
    public bool FailService { get; set; }

    public int StopProcessesOf(SecurityIdentifier account)
    {
        log.Add($"stop processes {account}");
        return 1;
    }

    public int SignOutSessionsOf(SecurityIdentifier account)
    {
        log.Add($"sign out sessions {account}");
        return 1;
    }

    public void StopAndDeleteService()
    {
        log.Add("service");
        if (FailService)
        {
            throw new InvalidOperationException("sc delete AppStart: 5 access denied");
        }
    }

    public void DeleteStartMenuFolder() => log.Add("start menu");
    public void RemoveVelopackLeftovers() => log.Add("velopack");
    public void DeleteEventSource() => log.Add("event source");
    public string? FindInstalledProductCode() => ProductCode;
    public void StartProductRemoval(string productCode) => log.Add($"msiexec /x {productCode}");
}

/// <summary>Accounts fake that also logs into the shared order log.</summary>
internal sealed class LoggingAccounts(List<string> log, FakeAccounts inner) : IAccountService
{
    public SecurityIdentifier EnsureAppAccount() => inner.EnsureAppAccount();
    public SecurityIdentifier EnsureOperatorGroup() => inner.EnsureOperatorGroup();
    public bool EnsureOperatorAccount(SecureString password) => inner.EnsureOperatorAccount(password);
    public bool AddOperator(string account) => inner.AddOperator(account);
    public bool RemoveOperator(string account) => inner.RemoveOperator(account);
    public IReadOnlyList<string> GetOperators() => inner.GetOperators();

    public string? RemoveAppAccount()
    {
        log.Add("remove appstart-app");
        return inner.RemoveAppAccount();
    }

    public string? RemoveOperatorAccount()
    {
        log.Add("remove appstart-user");
        return inner.RemoveOperatorAccount();
    }

    public void RemoveOperatorGroup()
    {
        log.Add("remove group");
        inner.RemoveOperatorGroup();
    }

    public AccountFacts GetFacts(string accountName) => inner.GetFacts(accountName);
    public IReadOnlyList<AdminPasswordFinding> FindAdministratorsWithoutPassword() => inner.FindAdministratorsWithoutPassword();
}

// spec: complete-uninstall/installation "Complete uninstallation in one step"
public sealed class UninstallTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"appstart-uninstall-{Guid.NewGuid():N}");
    private readonly List<string> _log = [];
    private readonly List<(int Id, string Text)> _events = [];
    private readonly FakeAccounts _accounts = new();
    private readonly FakeProtection _protection = new();
    private readonly FakeShortcuts _shortcuts = new();
    private readonly FakeState _state = new();
    private readonly FakeCleanup _cleanup;
    private readonly SetupEngine _engine;

    public UninstallTests()
    {
        Directory.CreateDirectory(DataDir);
        _cleanup = new FakeCleanup(_log);
        _engine = new SetupEngine(new LoggingAccounts(_log, _accounts), _protection, _shortcuts, new FakeVerifier(), _state,
            new SetupPaths(@"C:\Program Files\AppStart\current", Path.Combine(DataDir, "apps.json"), Path.Combine(DataDir, "Reports")),
            _ => [], null, (id, text) => _events.Add((id, text)), () => new SetupStepResult("Service AppStart is running, starts automatically", true),
            _cleanup);
    }

    // Stands for C:\ProgramData\AppStart.
    private string DataDir => Path.Combine(_root, "AppStart");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static AppCandidate App(string id, string? dataDir = null) => new(
        $@"C:\Apps\{id}\{id}.exe", $"App {id}", id, IntegrityCheck.Sha256, null, new string('A', 64), dataDir, null);

    private void SetUp()
    {
        _shortcuts.Direct[@"C:\Apps\appa\appa.exe"] = [@"C:\Users\Public\Desktop\AppA.lnk"];
        using var pw = new SecureString();
        pw.AppendChar('x');
        _engine.Apply(new SetupRequest([App("appa", @"C:\Data\A")], true, pw, []));
        Directory.CreateDirectory(Path.Combine(DataDir, "Reports"));
        File.WriteAllText(Path.Combine(DataDir, "Reports", "verify-2026-11-27-100000.html"), "report");
        Directory.CreateDirectory(Path.Combine(DataDir, "Logs"));
        Directory.CreateDirectory(Path.Combine(DataDir, "ShortcutBackup"));
        File.WriteAllText(Path.Combine(DataDir, "learn.json"), "{}");
        _log.Clear();
    }

    [Fact]
    public void Removes_setup_accounts_and_all_data_in_the_right_order()
    {
        SetUp();

        var results = _engine.Uninstall();

        Assert.All(results, r => Assert.True(r.Success, r.Text + r.Detail));
        Assert.Equal([@"C:\Data\A"], _protection.Restored);
        Assert.Equal([@"C:\Users\Public\Desktop\AppA.lnk"], _shortcuts.RestoredOriginals);
        Assert.True(_accounts.OperatorRemoved && _accounts.GroupRemoved && _accounts.AppAccountRemoved);
        Assert.False(Directory.Exists(DataDir), "C:\\ProgramData\\AppStart must be gone entirely");
        Assert.Equal(
        [
            $"stop processes {EngineFakes.AppSid}",
            // complete-uninstall 4.5: setup created appstart-user (the fake resolves every account to AppSid)
            $"sign out sessions {EngineFakes.AppSid}",
            $"stop processes {EngineFakes.AppSid}",
            "remove appstart-user",
            "remove group",
            "remove appstart-app",
            "start menu",
            "velopack",
            "event source",
        ], _log);
        Assert.Empty(_events);
        Assert.Equal(
        [
            "Applications running as appstart-app closed",
            "Sessions and programs of appstart-user ended",
            "Shortcuts restored, data folders and registry keys reset",
            "Accounts, group, their user rights and profiles removed",
            $"{DataDir} removed (configuration, verification reports, logs, shortcut backups)",
            "Start menu folder AppStart removed",
            "Event source AppStart removed",
        ], results.Select(r => r.Text));
    }

    [Fact]
    public void Account_created_by_hand_is_not_deleted()
    {
        _engine.Apply(new SetupRequest([App("appa")], false, null, []));

        _engine.Uninstall();

        Assert.False(_accounts.OperatorRemoved);
        Assert.True(_accounts.AppAccountRemoved);
    }

    // spec: complete-uninstall/installation "Profile held only by Windows"
    [Fact]
    public void Profile_held_by_windows_is_a_note_and_the_uninstallation_completes()
    {
        SetUp();
        _accounts.OperatorRemovalNote = "Note: Windows still holds the profile of appstart-user; it is deleted at the next restart.";

        var results = _engine.Uninstall();

        var accounts = Assert.Single(results, r => r.Text == "Accounts, group, their user rights and profiles removed");
        Assert.True(accounts.Success);
        Assert.Equal(_accounts.OperatorRemovalNote, accounts.Detail);
        Assert.All(results, r => Assert.True(r.Success, r.Text + r.Detail));
        Assert.False(Directory.Exists(DataDir));
        Assert.Contains("event source", _log);
    }

    // spec: complete-uninstall/installation "Operator account still in use" (only for an account setup created)
    [Fact]
    public void Sessions_of_an_operator_account_created_by_hand_are_not_signed_out()
    {
        _engine.Apply(new SetupRequest([App("appa")], false, null, []));
        _log.Clear();

        var results = _engine.Uninstall();

        Assert.DoesNotContain(_log, l => l.StartsWith("sign out sessions", StringComparison.Ordinal));
        Assert.DoesNotContain(results, r => r.Text == "Sessions and programs of appstart-user ended");
    }

    [Fact]
    public void Failed_restore_keeps_the_data_for_a_second_attempt_and_writes_event_1501()
    {
        SetUp();
        _protection.FailRestore = true;

        var results = _engine.Uninstall();

        Assert.Contains(results, r => !r.Success && r.Text == "Shortcuts restored, data folders and registry keys reset" && r.Detail!.Contains(@"C:\Data\A", StringComparison.Ordinal));
        Assert.Contains(results, r => !r.Success && r.Text.StartsWith($"{DataDir} kept", StringComparison.Ordinal));
        Assert.True(Directory.Exists(Path.Combine(DataDir, "ShortcutBackup")));
        Assert.Single(_state.Current.AclBackups); // still to be restored
        Assert.DoesNotContain("event source", _log);
        Assert.DoesNotContain("start menu", _log);
        var (id, text) = Assert.Single(_events);
        Assert.Equal(1501, id);
        Assert.Contains("could not be removed completely", text, StringComparison.Ordinal);
        Assert.Contains(DataDir, text, StringComparison.Ordinal);
    }

    [Fact]
    public void Failed_account_removal_keeps_the_data()
    {
        SetUp();
        _accounts.FailRemoveAppAccount = true;

        var results = _engine.Uninstall();

        Assert.Contains(results, r => !r.Success && r.Text == "Accounts, group, their user rights and profiles removed");
        Assert.True(Directory.Exists(DataDir));
        Assert.DoesNotContain("event source", _log);
        Assert.Equal(1501, Assert.Single(_events).Id);
        // Restored parts are no longer in the state; a second run does not restore them twice.
        Assert.Empty(_state.Current.AclBackups);
        Assert.Empty(_state.Current.ShortcutBackups);
    }

    [Fact]
    public void Second_run_after_success_changes_nothing_and_succeeds()
    {
        SetUp();
        _engine.Uninstall();
        _log.Clear();

        var results = _engine.Uninstall();

        Assert.All(results, r => Assert.True(r.Success, r.Text + r.Detail));
        Assert.Empty(_events);
    }

    [Fact]
    public void Unreadable_apps_json_does_not_prevent_the_uninstallation()
    {
        SetUp();
        File.WriteAllText(Path.Combine(DataDir, "apps.json"), "{ not json");

        var results = _engine.Uninstall();

        Assert.All(results, r => Assert.True(r.Success, r.Text + r.Detail));
        Assert.Equal([@"C:\Data\A"], _protection.Restored);
        Assert.False(Directory.Exists(DataDir));
    }

    [Fact]
    public void Completely_deletes_the_service_first_and_starts_the_program_removal_last()
    {
        SetUp();

        var results = _engine.UninstallCompletely();

        Assert.All(results, r => Assert.True(r.Success, r.Text + r.Detail));
        Assert.Equal("service", _log[0]);
        Assert.Equal("msiexec /x {11111111-2222-3333-4444-555555555555}", _log[^1]);
        Assert.Equal("Windows Installer is removing the program (C:\\Program Files\\AppStart) in the background", results[^1].Text);
    }

    [Fact]
    public void Completely_does_not_remove_the_program_when_a_step_failed()
    {
        SetUp();
        _protection.FailRestore = true;

        var results = _engine.UninstallCompletely();

        Assert.DoesNotContain(_log, l => l.StartsWith("msiexec", StringComparison.Ordinal));
        Assert.Equal("Program not uninstalled, so that the uninstallation can be repeated", results[^1].Text);
        Assert.False(results[^1].Success);
    }

    [Fact]
    public void Completely_stops_when_the_service_cannot_be_deleted()
    {
        SetUp();
        _cleanup.FailService = true;

        var results = _engine.UninstallCompletely();

        Assert.False(Assert.Single(results).Success);
        Assert.True(Directory.Exists(DataDir));
        Assert.False(_accounts.AppAccountRemoved);
    }

    [Fact]
    public void Completely_without_registered_program_only_reports_it()
    {
        SetUp();
        _cleanup.ProductCode = null;

        var results = _engine.UninstallCompletely();

        Assert.True(results[^1].Success);
        Assert.Equal("AppStart is not registered as an installed program; nothing else to uninstall", results[^1].Text);
        Assert.DoesNotContain(_log, l => l.StartsWith("msiexec", StringComparison.Ordinal));
    }
}
