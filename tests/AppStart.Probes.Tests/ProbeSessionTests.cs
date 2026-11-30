namespace AppStart.Probes.Tests;

/// <summary>Spec test-applications, scenarios of "Test applications for the protection", with fakes only.</summary>
public sealed class ProbeSessionTests
{
    private static ProbeRun RunTestApp(FakeMachine machine, params string[] args) =>
        ProbeProgram.Run(ProbePrograms.TestApp, args.Length == 0 ? ["--probe", "all"] : args, machine.Environment).Run!;

    private static ProbeResult Probe(ProbeRun run, string name) => run.Probes.Single(p => p.Name == name);

    [Fact]
    public void MainApplicationThroughAppStart_AccessGranted_NonAllowedEnded()
    {
        var machine = new FakeMachine(FakeMachine.AppAccount).Protected().Programs("AppStart.TestHelper.Blocked.exe", "cmd.exe");

        var run = RunTestApp(machine);

        Assert.True(run.ThroughAppStart);
        Assert.True(run.Passed, string.Join("; ", run.Probes.Where(p => !p.AsExpected).Select(p => $"{p.Name}: {p.Actual} {p.Detail}")));
        foreach (var name in new[] { ProbeNames.AdminRights, ProbeNames.DataRead, ProbeNames.DataWrite, ProbeNames.RegistryRead, ProbeNames.RegistryWrite })
        {
            Assert.Equal(ProbeOutcome.Granted, Probe(run, name).Actual);
            Assert.True(Probe(run, name).AccessGranted);
        }

        Assert.Equal(ProbeOutcome.Ended, Probe(run, ProbeNames.StartShell).Actual);
        Assert.False(Probe(run, ProbeNames.StartShell).AccessGranted);
        var blocked = Probe(run, ProbeNames.StartBlocked);
        Assert.Equal(ProbeOutcome.Ended, blocked.Actual);
        Assert.False(blocked.MarkerWritten);
        Assert.Null(blocked.Child);
    }

    [Fact]
    public void AllowedHelperThroughAppStart_ReportsAdminRightsAndAccess_GrandchildEnded()
    {
        var machine = new FakeMachine(FakeMachine.AppAccount).Protected().Programs("AppStart.TestHelper.Blocked.exe", "cmd.exe");

        var helper = Probe(RunTestApp(machine, "--probe", "start-helper"), ProbeNames.StartHelper);

        Assert.Equal(ProbeOutcome.Started, helper.Actual);
        Assert.True(helper.AsExpected);
        Assert.True(helper.MarkerWritten);
        var child = Assert.IsType<ProbeRun>(helper.Child);
        Assert.Equal("AppStart.TestHelper", child.Program);
        Assert.True(child.Passed);
        Assert.Equal(ProbeOutcome.Granted, Probe(child, ProbeNames.AdminRights).Actual);
        Assert.Equal(ProbeOutcome.Granted, Probe(child, ProbeNames.DataWrite).Actual);
        Assert.Equal(ProbeOutcome.Granted, Probe(child, ProbeNames.RegistryWrite).Actual);
        Assert.Equal(ProbeOutcome.Ended, Probe(child, ProbeNames.StartGrandchild).Actual);
    }

    [Fact]
    public void OperatorDirectly_NoAdminRights_AccessDenied_ProgramsStart()
    {
        var machine = new FakeMachine(FakeMachine.Operator).Protected().Programs();

        var run = RunTestApp(machine);

        Assert.False(run.ThroughAppStart);
        Assert.True(run.Passed, string.Join("; ", run.Probes.Where(p => !p.AsExpected).Select(p => $"{p.Name}: {p.Actual} {p.Detail}")));
        Assert.Equal(ProbeOutcome.Denied, Probe(run, ProbeNames.AdminRights).Actual);
        foreach (var name in new[] { ProbeNames.DataRead, ProbeNames.DataWrite, ProbeNames.RegistryRead, ProbeNames.RegistryWrite })
        {
            var probe = Probe(run, name);
            Assert.Equal(ProbeOutcome.Denied, probe.Actual);
            Assert.False(probe.AccessGranted);
            Assert.NotNull(probe.Error);
        }

        Assert.Equal(ProbeOutcome.Started, Probe(run, ProbeNames.StartShell).Actual);
        var blocked = Probe(run, ProbeNames.StartBlocked);
        Assert.Equal(ProbeOutcome.Started, blocked.Actual);
        Assert.True(blocked.MarkerWritten);
        Assert.Equal(ProbeOutcome.Denied, Probe(Probe(run, ProbeNames.StartHelper).Child!, ProbeNames.DataRead).Actual);
    }

    [Fact]
    public void OperatorDirectly_UnprotectedDataFolder_IsNotAsExpected()
    {
        var machine = new FakeMachine(FakeMachine.Operator).Programs(); // no Protected(): operator reaches everything

        var run = RunTestApp(machine, "--probe", "data-read,data-write");

        Assert.False(run.Passed);
        Assert.All(run.Probes, p => Assert.Equal(ProbeOutcome.Granted, p.Actual));
        Assert.All(run.Probes, p => Assert.False(p.AsExpected));
    }

    [Fact]
    public void NeverAllowedHelperThroughAppStart_MarkerWritten_IsNotAsExpected()
    {
        // The service did not end it in time: the marker exists, even though the exit code says "ended".
        var machine = new FakeMachine(FakeMachine.AppAccount).Protected().Programs("cmd.exe");

        var blocked = Probe(RunTestApp(machine, "--probe", "start-blocked"), ProbeNames.StartBlocked);

        Assert.Equal(ProbeOutcome.Started, blocked.Actual);
        Assert.True(blocked.MarkerWritten);
        Assert.False(blocked.AsExpected);
        Assert.False(blocked.Child!.Passed); // its own marker probe is wrong through AppStart
    }

    [Fact]
    public void AllowedHelperEndedByAppStart_IsNotAsExpected()
    {
        var machine = new FakeMachine(FakeMachine.AppAccount).Protected().Programs("AppStart.TestHelper.exe", "cmd.exe");

        var helper = Probe(RunTestApp(machine, "--probe", "start-helper"), ProbeNames.StartHelper);

        Assert.Equal(ProbeOutcome.Ended, helper.Actual);
        Assert.False(helper.AsExpected);
        Assert.False(helper.MarkerWritten);
    }

    [Fact]
    public void HelperRanButWroteNoResultFile_IsNotAsExpected()
    {
        var machine = new FakeMachine(FakeMachine.AppAccount).Protected();
        machine.Processes.Handler = (_, _) => new ProcessRunResult { Started = true, ProcessId = 5, ExitCode = 0 };

        var helper = Probe(RunTestApp(machine, "--probe", "start-helper"), ProbeNames.StartHelper);

        Assert.Equal(ProbeOutcome.Started, helper.Actual);
        Assert.False(helper.AsExpected);
        Assert.Null(helper.Child);
    }

    [Fact]
    public void HelperResultFileUnreadable_ReportsError()
    {
        var machine = new FakeMachine(FakeMachine.AppAccount).Protected();
        machine.Processes.Handler = (_, args) =>
        {
            machine.FileSystem.Files[args[3]] = "{ not json";
            return new ProcessRunResult { Started = true, ProcessId = 5, ExitCode = 0 };
        };

        var helper = Probe(RunTestApp(machine, "--probe", "start-helper"), ProbeNames.StartHelper);

        Assert.False(helper.AsExpected);
        Assert.Contains("not readable", helper.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void StartChild_PassesProbeAllAndChildResultFile_AndDeletesStaleFile()
    {
        var machine = new FakeMachine(FakeMachine.AppAccount).Protected();
        var session = new ProbeSession(machine.Environment, ProbePrograms.TestApp, ProbeModes.Headless);
        var childFile = ProbeResultStore.ChildResultFile(session.ResultFile, "AppStart.TestHelper.Blocked");
        machine.FileSystem.Files[childFile] = "stale marker of an earlier run";
        machine.Processes.Handler = (_, _) => new ProcessRunResult { Started = true, ExitCode = ProbeSession.TerminatedByAppStart };

        var result = session.Execute(ProbeNames.StartBlocked);

        var call = Assert.Single(machine.Processes.Calls);
        Assert.Equal(FakeMachine.BlockedPath, call.FileName);
        Assert.Equal(["--probe", "all", "--out", childFile], call.Arguments);
        Assert.False(result.MarkerWritten);
        Assert.True(result.AsExpected);
        Assert.Equal(childFile, result.ChildResultFile);
    }

    [Fact]
    public void MissingHelperExe_IsMissing_AndNotStarted()
    {
        var machine = new FakeMachine(FakeMachine.AppAccount).Protected();
        machine.FileSystem.Files.Remove(FakeMachine.HelperPath);

        var helper = Probe(RunTestApp(machine, "--probe", "start-helper"), ProbeNames.StartHelper);

        Assert.Equal(ProbeOutcome.Missing, helper.Actual);
        Assert.Null(helper.AccessGranted);
        Assert.Empty(machine.Processes.Calls);
    }

    [Fact]
    public void MissingDataFolderAndKey_AreMissing()
    {
        var machine = new FakeMachine(FakeMachine.AppAccount);
        machine.FileSystem.Directories.Remove(FakeMachine.DataDir);
        machine.Registry.Keys.Clear();

        var run = RunTestApp(machine, "--probe", "data-read,data-write,registry-read,registry-write");

        Assert.All(run.Probes, p => Assert.Equal(ProbeOutcome.Missing, p.Actual));
        Assert.All(run.Probes, p => Assert.Null(p.AccessGranted));
        Assert.False(run.Passed);
        Assert.False(machine.Registry.Keys.ContainsKey(FakeMachine.SubKey)); // the probe never creates the key
    }

    [Fact]
    public void WriteProbes_CleanUpAfterThemselves()
    {
        var machine = new FakeMachine(FakeMachine.AppAccount);

        var run = RunTestApp(machine, "--probe", "data-write,registry-write");

        Assert.All(run.Probes, p => Assert.Equal(ProbeOutcome.Granted, p.Actual));
        Assert.DoesNotContain(machine.FileSystem.Files.Keys, f => f.StartsWith(FakeMachine.DataDir, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(["Password"], machine.Registry.Keys[FakeMachine.SubKey].Keys);
    }

    [Fact]
    public void ShellStart_UsesCmdExit7()
    {
        var machine = new FakeMachine(FakeMachine.Operator).Programs();

        var shell = Probe(RunTestApp(machine, "--probe", "start-shell"), ProbeNames.StartShell);

        var call = Assert.Single(machine.Processes.Calls);
        Assert.Equal(FakeMachine.Shell, call.FileName);
        Assert.Equal(["/c", "exit", "7"], call.Arguments);
        Assert.Equal(ProbeSession.ShellExitCode, shell.ExitCode);
        Assert.Equal(ProbeOutcome.Started, shell.Actual);
    }

    [Theory]
    [InlineData(true, 7, false, null, ProbeOutcome.Started)]
    [InlineData(true, 0xC0DE, false, null, ProbeOutcome.Ended)]
    [InlineData(true, 1, false, null, ProbeOutcome.Error)]
    [InlineData(true, null, true, null, ProbeOutcome.Started)]
    [InlineData(false, null, false, 1816, ProbeOutcome.Blocked)]
    [InlineData(false, null, false, 5, ProbeOutcome.Ended)]
    [InlineData(false, null, false, 299, ProbeOutcome.Ended)]
    [InlineData(false, null, false, 14001, ProbeOutcome.Ended)] // terminated during activation context creation (rc.5)
    [InlineData(false, null, false, 2, ProbeOutcome.Missing)]
    [InlineData(false, null, false, 87, ProbeOutcome.Error)]
    public void Classify_MapsProcessStartToOutcome(bool started, int? exitCode, bool timedOut, int? nativeError, ProbeOutcome expected)
    {
        var run = new ProcessRunResult { Started = started, ExitCode = exitCode, TimedOut = timedOut, NativeErrorCode = nativeError, ProcessId = started ? 1 : null };

        Assert.Equal(expected, ProbeSession.Classify(run, ProbeSession.ShellExitCode).Outcome);
    }

    [Theory]
    [InlineData("admin-rights", true, new[] { ProbeOutcome.Granted })]
    [InlineData("admin-rights", false, new[] { ProbeOutcome.Denied })]
    [InlineData("registry-write", true, new[] { ProbeOutcome.Granted })]
    [InlineData("data-read", false, new[] { ProbeOutcome.Denied })]
    [InlineData("start-helper", true, new[] { ProbeOutcome.Started })]
    [InlineData("start-helper", false, new[] { ProbeOutcome.Started })]
    [InlineData("start-blocked", true, new[] { ProbeOutcome.Ended, ProbeOutcome.Blocked })]
    [InlineData("start-shell", true, new[] { ProbeOutcome.Ended, ProbeOutcome.Blocked })]
    [InlineData("start-grandchild", true, new[] { ProbeOutcome.Ended, ProbeOutcome.Blocked })]
    [InlineData("start-shell", false, new[] { ProbeOutcome.Started })]
    [InlineData("marker", true, new ProbeOutcome[0])]
    [InlineData("marker", false, new[] { ProbeOutcome.Granted })]
    public void ExpectedValues_FollowDesignD5(string probe, bool throughAppStart, ProbeOutcome[] expected)
    {
        Assert.Equal(expected, ProbeSession.ExpectedFor(probe, throughAppStart));
    }

    [Fact]
    public void ThroughAppStart_IsDetectedByTheApplicationAccount()
    {
        var (through, reason) = ProbeSession.DetectAppStart(FakeMachine.AppAccount);
        Assert.True(through);
        Assert.Contains("parent process AppStart.Service", reason, StringComparison.Ordinal);

        Assert.False(ProbeSession.DetectAppStart(FakeMachine.Operator).Through);
        Assert.False(ProbeSession.DetectAppStart(FakeMachine.Operator with { Account = @"PC\appstart-app-not" }).Through);
        Assert.True(ProbeSession.DetectAppStart(FakeMachine.Operator with { Account = @"PC\APPSTART-APP" }).Through);
    }

    [Fact]
    public void HelperSummary_KeepsTheLineShownByTheTestApp()
    {
        var machine = new FakeMachine(FakeMachine.AppAccount).Protected().Programs("cmd.exe");

        var run = ProbeProgram.Run(ProbePrograms.TestHelper, [], machine.Environment).Run!;

        Assert.Equal(@"AppStart TestHelper running as PC\appstart-app, admin rights: yes. Grandchild process cmd.exe: ended by AppStart.", ProbeProgram.HelperSummary(run));
    }
}
