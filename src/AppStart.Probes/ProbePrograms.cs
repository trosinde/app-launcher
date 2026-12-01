namespace AppStart.Probes;

/// <summary>One test application and the probes it runs.</summary>
public sealed record ProbeProgramInfo(string Name, IReadOnlyList<string> Probes, bool WritesMarkerFirst)
{
    public string FileName => Name + ".exe";
}

/// <summary>The three test applications (spec test-applications, design D5).</summary>
public static class ProbePrograms
{
    /// <summary>Account the AppStart service starts approved applications as (only reachable through AppStart).</summary>
    public const string AppAccountName = "appstart-app";

    private static readonly string[] AccessProbes =
    [
        ProbeNames.AdminRights, ProbeNames.DataRead, ProbeNames.DataWrite, ProbeNames.RegistryRead, ProbeNames.RegistryWrite,
    ];

    /// <summary>Main application: access probes plus starting the allowed helper, the never-allowed helper and a shell.</summary>
    public static readonly ProbeProgramInfo TestApp = new(
        "AppStart.TestApp",
        [.. AccessProbes, ProbeNames.StartHelper, ProbeNames.StartBlocked, ProbeNames.StartShell],
        WritesMarkerFirst: false);

    /// <summary>Allowed helper: access probes plus a grandchild cmd.exe.</summary>
    public static readonly ProbeProgramInfo TestHelper = new(
        "AppStart.TestHelper",
        [.. AccessProbes, ProbeNames.StartGrandchild],
        WritesMarkerFirst: false);

    /// <summary>Never-allowed helper: writes its probe marker first, then the access probes and a shell.</summary>
    public static readonly ProbeProgramInfo TestHelperBlocked = new(
        "AppStart.TestHelper.Blocked",
        [.. AccessProbes, ProbeNames.StartShell],
        WritesMarkerFirst: true);
}
