using System.Text.Json;

namespace AppStart.Probes.Tests;

/// <summary>Command line, result file and the never-allowed helper's marker (spec test-applications).</summary>
public sealed class ProbeProgramTests
{
    [Fact]
    public void BlockedHelper_WritesItsMarkerBeforeAnyOtherAction()
    {
        var machine = new FakeMachine(FakeMachine.Operator).Protected().Programs();
        var file = Path.Combine(FakeMachine.ResultDir, "blocked.json");

        var result = ProbeProgram.Run(ProbePrograms.TestHelperBlocked, ["--out", file], machine.Environment);

        Assert.Equal(ProbeProgram.ExitDone, result.ExitCode);
        Assert.Equal($"fs.write {file}", machine.Log.Entries[0]);
        Assert.Equal(ProbeNames.Marker, result.Run!.Probes[0].Name);
        Assert.Equal(
            [ProbeNames.Marker, .. ProbePrograms.TestHelperBlocked.Probes],
            ProbeResultStore.Deserialize(machine.FileSystem.Files[file])!.Probes.Select(p => p.Name));
        Assert.True(result.Run.Passed); // directly as operator: marker written, access denied, shell started
    }

    [Fact]
    public void BlockedHelper_MarkerComesBeforeTheFirstSelectedProbe()
    {
        var machine = new FakeMachine(FakeMachine.AppAccount);
        var file = Path.Combine(FakeMachine.ResultDir, "blocked.json");

        ProbeProgram.Run(ProbePrograms.TestHelperBlocked, ["--probe", "registry-read", "--out", file], machine.Environment);

        Assert.Equal($"fs.write {file}", machine.Log.Entries[0]);
        Assert.Equal($"reg.read {FakeMachine.SubKey}", machine.Log.Entries[1]);
    }

    [Fact]
    public void BlockedHelper_MarkerNotWritable_ExitCode3_NoFurtherProbes()
    {
        var machine = new FakeMachine(FakeMachine.Operator);
        var file = Path.Combine(FakeMachine.ResultDir, "blocked.json");
        machine.FileSystem.FailingWrites.Add(file);

        var result = ProbeProgram.Run(ProbePrograms.TestHelperBlocked, ["--out", file], machine.Environment);

        Assert.Equal(ProbeProgram.ExitWriteFailed, result.ExitCode);
        Assert.Single(machine.Log.Entries);
        Assert.Contains("disk full", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryRun_WritesOneNewResultFileInTheDefaultFolder()
    {
        var machine = new FakeMachine(FakeMachine.Operator).Protected().Programs();

        var result = ProbeProgram.Run(ProbePrograms.TestHelper, ["--probe", "admin-rights"], machine.Environment);

        var expected = Path.Combine(FakeMachine.ResultDir, "AppStart.TestHelper-20261130T104217123-4343.json");
        Assert.Equal(expected, result.Run!.ResultFile);
        Assert.True(machine.FileSystem.Files.ContainsKey(expected));
        Assert.Equal(ProbeProgram.ExitDone, result.ExitCode);
    }

    [Fact]
    public void OutDir_CreatesTheFolderAndUsesTheGeneratedName()
    {
        var machine = new FakeMachine(FakeMachine.Operator).Protected();

        var result = ProbeProgram.Run(ProbePrograms.TestApp, ["--probe", "admin-rights", "--out-dir", @"X:\e2e\out"], machine.Environment);

        Assert.Equal(@"X:\e2e\out\AppStart.TestApp-20261130T104217123-4343.json", result.Run!.ResultFile);
        Assert.Contains(@"X:\e2e\out", machine.FileSystem.Directories);
        Assert.True(machine.FileSystem.Files.ContainsKey(result.Run.ResultFile));
    }

    [Fact]
    public void ResultFileNotWritable_ExitCode3()
    {
        var machine = new FakeMachine(FakeMachine.Operator).Protected();
        machine.FileSystem.DeniedPrefixes.Add(FakeMachine.ResultDir);

        var result = ProbeProgram.Run(ProbePrograms.TestHelper, ["--probe", "admin-rights"], machine.Environment);

        Assert.Equal(ProbeProgram.ExitWriteFailed, result.ExitCode);
        Assert.NotNull(result.Run);
        Assert.Contains(FakeMachine.ResultDir, result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void ResultFile_HasTheDocumentedSchema()
    {
        var machine = new FakeMachine(FakeMachine.AppAccount).Protected().Programs("AppStart.TestHelper.Blocked.exe", "cmd.exe");
        var file = Path.Combine(FakeMachine.ResultDir, "testapp.json");

        ProbeProgram.Run(ProbePrograms.TestApp, ["--probe", "admin-rights,start-helper,start-blocked", "--out", file], machine.Environment);

        using var doc = JsonDocument.Parse(machine.FileSystem.Files[file]);
        var root = doc.RootElement;
        Assert.Equal("appstart-probes/1", root.GetProperty("schema").GetString());
        Assert.Equal("AppStart.TestApp", root.GetProperty("program").GetString());
        Assert.Equal("headless", root.GetProperty("mode").GetString());
        Assert.True(root.GetProperty("throughAppStart").GetBoolean());
        Assert.False(string.IsNullOrEmpty(root.GetProperty("throughAppStartReason").GetString()));
        Assert.Equal(file, root.GetProperty("resultFile").GetString());
        Assert.True(root.GetProperty("passed").GetBoolean());
        var identity = root.GetProperty("identity");
        Assert.Equal(@"PC\appstart-app", identity.GetProperty("account").GetString());
        foreach (var name in new[] { "sid", "administratorsInToken", "tokenElevated", "processId", "sessionId", "parentProcessId", "parentProcessName" })
        {
            Assert.True(identity.TryGetProperty(name, out _), name);
        }

        Assert.Equal("2026-11-30T10:42:17.123+00:00", root.GetProperty("startedAt").GetString());
        var probes = root.GetProperty("probes");
        var admin = probes[0];
        Assert.Equal("admin-rights", admin.GetProperty("name").GetString());
        Assert.Equal("granted", admin.GetProperty("expected")[0].GetString());
        Assert.Equal("granted", admin.GetProperty("actual").GetString());
        Assert.True(admin.GetProperty("accessGranted").GetBoolean());
        Assert.True(admin.GetProperty("asExpected").GetBoolean());
        foreach (var name in new[] { "detail", "error", "nativeErrorCode", "exitCode", "childResultFile", "markerWritten", "child", "timestamp" })
        {
            Assert.True(admin.TryGetProperty(name, out _), name);
        }

        Assert.Equal("AppStart.TestHelper", probes[1].GetProperty("child").GetProperty("program").GetString());
        Assert.Equal("ended", probes[2].GetProperty("actual").GetString());
        Assert.Equal(["ended", "blocked"], probes[2].GetProperty("expected").EnumerateArray().Select(e => e.GetString()));
        Assert.False(probes[2].GetProperty("markerWritten").GetBoolean());
    }

    [Fact]
    public void ResultFile_RoundTrips()
    {
        var machine = new FakeMachine(FakeMachine.Operator).Protected().Programs();
        var run = ProbeProgram.Run(ProbePrograms.TestApp, ["--probe", "all"], machine.Environment).Run!;

        var back = ProbeResultStore.Deserialize(ProbeResultStore.Serialize(run))!;

        Assert.Equal(run.Probes.Select(p => (p.Name, p.Actual, p.AsExpected)), back.Probes.Select(p => (p.Name, p.Actual, p.AsExpected)));
        Assert.Equal(run.Identity, back.Identity);
        Assert.Equal(run.Probes.Single(p => p.Name == ProbeNames.StartHelper).Child!.RunId, back.Probes.Single(p => p.Name == ProbeNames.StartHelper).Child!.RunId);
    }

    [Fact]
    public void ChildResultFile_LiesNextToTheParentFile()
    {
        Assert.Equal(@"X:\out\run.AppStart.TestHelper.json", ProbeResultStore.ChildResultFile(@"X:\out\run.json", "AppStart.TestHelper"));
    }

    [Fact]
    public void DefaultDirectory_IsBelowProgramData()
    {
        Assert.Equal(@"C:\ProgramData\AppStartProbes", ProbeResultStore.DefaultDirectory(@"C:\ProgramData"));
    }

    [Fact]
    public void CommandLine_DefaultsToAllProbesOfTheProgram()
    {
        Assert.True(ProbeCommandLine.TryParse([], ProbePrograms.TestHelper, out var cl, out _));
        Assert.Equal(ProbePrograms.TestHelper.Probes, cl.Probes);
        Assert.Null(cl.OutFile);
        Assert.Null(cl.OutDirectory);

        Assert.True(ProbeCommandLine.TryParse(["--probe", "ALL", "--out", @"X:\r.json"], ProbePrograms.TestApp, out cl, out _));
        Assert.Equal(ProbePrograms.TestApp.Probes, cl.Probes);
        Assert.Equal(@"X:\r.json", cl.OutFile);
    }

    [Fact]
    public void CommandLine_SelectedProbesRunInTheDocumentedOrder()
    {
        Assert.True(ProbeCommandLine.TryParse(["--probe", "start-shell, admin-rights,start-shell"], ProbePrograms.TestApp, out var cl, out _));
        Assert.Equal([ProbeNames.AdminRights, ProbeNames.StartShell], cl.Probes);
    }

    [Theory]
    [InlineData(new[] { "--probe", "start-grandchild" }, "Unknown probe")] // TestHelper only
    [InlineData(new[] { "--probe", "marker" }, "Unknown probe")]
    [InlineData(new[] { "--probe", "," }, "Unknown probe")]
    [InlineData(new[] { "--probe" }, "needs a value")]
    [InlineData(new[] { "--out", "--probe", "all" }, "needs a value")]
    [InlineData(new[] { "/probe", "all" }, "Unknown argument")]
    [InlineData(new[] { "--out", "a.json", "--out-dir", "x" }, "exclude each other")]
    public void CommandLine_RejectsInvalidArguments(string[] args, string message)
    {
        Assert.False(ProbeCommandLine.TryParse(args, ProbePrograms.TestApp, out _, out var error));
        Assert.Contains(message, error, StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidCommandLine_ExitCode2_NoResultFile()
    {
        var machine = new FakeMachine(FakeMachine.Operator);

        var result = ProbeProgram.Run(ProbePrograms.TestHelper, ["--bogus"], machine.Environment);

        Assert.Equal(ProbeProgram.ExitUsage, result.ExitCode);
        Assert.Null(result.Run);
        Assert.Empty(machine.Log.Entries);
    }

    [Theory]
    [InlineData(new[] { "--probe", "all" }, true)]
    [InlineData(new[] { "--out", "x", "--PROBE", "admin-rights" }, true)]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "--out", "x" }, false)]
    public void TestApp_SwitchesToHeadlessOnlyWithProbe(string[] args, bool headless)
    {
        Assert.Equal(headless, ProbeCommandLine.IsProbeRequest(args));
    }

    [Fact]
    public void UiMode_IsRecorded()
    {
        var machine = new FakeMachine(FakeMachine.AppAccount);

        var run = ProbeProgram.Run(ProbePrograms.TestApp, ["--probe", "admin-rights"], machine.Environment, ProbeModes.Ui).Run!;

        Assert.Equal("ui", run.Mode);
    }
}
