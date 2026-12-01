using AppStart.Setup.Cli;
using AppStart.Setup.Engine;
using AppStart.Setup.Tests.Orchestration;

namespace AppStart.Setup.Tests.Cli;

// spec: complete-uninstall/installation "Uninstall via the command line", "Restoring fails"
[Collection("Console")]
public sealed class UninstallCommandTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"appstart-cli-uninstall-{Guid.NewGuid():N}");
    private readonly List<string> _log = [];
    private readonly FakeProtection _protection = new();
    private readonly SetupEngine _engine;

    public UninstallCommandTests()
    {
        Directory.CreateDirectory(_dir);
        _engine = new SetupEngine(new FakeAccounts(), _protection, new FakeShortcuts(), new FakeVerifier(), new FakeState(),
            new SetupPaths(@"C:\Program Files\AppStart\current", Path.Combine(_dir, "apps.json"), Path.Combine(_dir, "Reports")),
            _ => [], null, (_, _) => { }, () => new SetupStepResult("Service AppStart is running, starts automatically", true),
            new FakeCleanup(_log));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private (int Code, string Out) Run(params string[] args)
    {
        var oldOut = Console.Out;
        using var output = new StringWriter();
        Console.SetOut(output);
        try
        {
            return (CommandLine.Build(() => _engine).Parse(args).Invoke(), output.ToString());
        }
        finally
        {
            Console.SetOut(oldOut);
        }
    }

    private void Released() =>
        _engine.Apply(new SetupRequest([new AppCandidate(@"C:\Apps\a\a.exe", "App a", "appa", AppStart.Core.Configuration.IntegrityCheck.Sha256, null, new string('A', 64), @"C:\Data\A", null)], false, null, []));

    [Fact]
    public void Uninstall_removes_everything_and_starts_the_program_removal()
    {
        Released();

        var (code, output) = Run("uninstall");

        Assert.Equal(0, code);
        Assert.Contains("✓ Service AppStart stopped and deleted", output, StringComparison.Ordinal);
        Assert.Contains("✓ Event source AppStart removed", output, StringComparison.Ordinal);
        Assert.Contains("✓ Windows Installer is removing the program", output, StringComparison.Ordinal);
        Assert.Equal("msiexec /x {11111111-2222-3333-4444-555555555555}", _log[^1]);
        Assert.False(Directory.Exists(_dir));
    }

    [Fact]
    public void Uninstall_from_installer_does_not_touch_service_or_program()
    {
        Released();

        var (code, _) = Run("uninstall", "--from-installer");

        Assert.Equal(0, code);
        Assert.DoesNotContain("service", _log);
        Assert.DoesNotContain(_log, l => l.StartsWith("msiexec", StringComparison.Ordinal));
        Assert.Contains("event source", _log);
    }

    [Fact]
    public void Uninstall_with_a_failed_step_ends_with_exit_code_1_and_keeps_the_program()
    {
        Released();
        _protection.FailRestore = true;

        var (code, output) = Run("uninstall");

        Assert.Equal(1, code);
        Assert.Contains("✗ Shortcuts restored, data folders and registry keys reset", output, StringComparison.Ordinal);
        Assert.Contains("✗ Program not uninstalled", output, StringComparison.Ordinal);
        Assert.True(Directory.Exists(_dir));
    }

    [Fact]
    public void From_installer_option_is_hidden()
    {
        var uninstall = CommandLine.Build(() => _engine).Subcommands.Single(c => c.Name == "uninstall");
        Assert.True(uninstall.Options.Single(o => o.Name == "--from-installer").Hidden);
    }
}
