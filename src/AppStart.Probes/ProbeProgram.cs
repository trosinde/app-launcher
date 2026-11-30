namespace AppStart.Probes;

/// <summary>Result of <see cref="ProbeProgram.Run"/>.</summary>
public sealed record ProbeProgramResult(int ExitCode, ProbeRun? Run, string? Error);

/// <summary>Entry point of the probe mode of all three test applications.</summary>
public static class ProbeProgram
{
    /// <summary>All requested probes ran and the result file was written (whatever the verdict; see <see cref="ProbeRun.Passed"/>).</summary>
    public const int ExitDone = 0;

    /// <summary>Invalid command line; no result file.</summary>
    public const int ExitUsage = 2;

    /// <summary>The result file could not be written.</summary>
    public const int ExitWriteFailed = 3;

    public static ProbeProgramResult Run(ProbeProgramInfo program, IReadOnlyList<string> args, ProbeEnvironment env, string mode = ProbeModes.Headless)
    {
        if (!ProbeCommandLine.TryParse(args, program, out var commandLine, out var usageError))
        {
            return new ProbeProgramResult(ExitUsage, null, usageError);
        }

        var session = new ProbeSession(env, program, mode, commandLine.OutFile, commandLine.OutDirectory);
        if (program.WritesMarkerFirst)
        {
            // TestHelper.Blocked: the marker is the first thing written, before any other probe (spec "Never-allowed helper program").
            session.Execute(ProbeNames.Marker);
            if (session.Write() is { } markerError)
            {
                return new ProbeProgramResult(ExitWriteFailed, session.Snapshot(), markerError);
            }
        }

        foreach (var probe in commandLine.Probes)
        {
            session.Execute(probe);
        }

        var error = session.Write();
        return new ProbeProgramResult(error is null ? ExitDone : ExitWriteFailed, session.Snapshot(), error);
    }

    /// <summary>
    /// The console line of the TestHelper, shown by the TestApp under "Helper program (TestHelper)" (manual chapter Installation):
    /// "AppStart TestHelper running as X, admin rights: yes. Grandchild process cmd.exe: ended by AppStart."
    /// </summary>
    public static string HelperSummary(ProbeRun run)
    {
        var admin = run.Probes.FirstOrDefault(p => p.Name == ProbeNames.AdminRights)?.Actual == ProbeOutcome.Granted ? "yes" : "no";
        var grandchild = run.Probes.FirstOrDefault(p => p.Name == ProbeNames.StartGrandchild);
        var grandchildText = grandchild switch
        {
            null => "not probed",
            { Actual: ProbeOutcome.Started, ExitCode: null } => "still running",
            { Actual: ProbeOutcome.Started } => "started",
            { Actual: ProbeOutcome.Ended } => "ended by AppStart",
            { Actual: ProbeOutcome.Blocked } => "blocked by job object",
            { ExitCode: { } code } => $"ended with {code}",
            _ => "error " + grandchild.NativeErrorCode,
        };
        return $"AppStart TestHelper running as {run.Identity.Account}, admin rights: {admin}. Grandchild process cmd.exe: {grandchildText}.";
    }
}
