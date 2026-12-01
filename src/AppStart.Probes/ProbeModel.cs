using System.Text.Json.Serialization;

namespace AppStart.Probes;

/// <summary>Outcome of one probe. Serialized in lower case ("granted", "ended", ...).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProbeOutcome>))]
public enum ProbeOutcome
{
    /// <summary>Access worked (admin rights present, folder or key read or written).</summary>
    [JsonStringEnumMemberName("granted")]
    Granted,

    /// <summary>Access denied (no admin rights, UnauthorizedAccessException, SecurityException).</summary>
    [JsonStringEnumMemberName("denied")]
    Denied,

    /// <summary>The started program ran (exit code as expected, or still running at the timeout).</summary>
    [JsonStringEnumMemberName("started")]
    Started,

    /// <summary>AppStart ended the program: exit code 0xC0DE, or terminated while CreateProcess ran (error 5, 299 or 14001).</summary>
    [JsonStringEnumMemberName("ended")]
    Ended,

    /// <summary>The job object refused the start (ERROR_NOT_ENOUGH_QUOTA, 1816; mode "blocked").</summary>
    [JsonStringEnumMemberName("blocked")]
    Blocked,

    /// <summary>Target missing: data folder, registry key or program file does not exist.</summary>
    [JsonStringEnumMemberName("missing")]
    Missing,

    /// <summary>Any other failure; see <see cref="ProbeResult.Error"/>.</summary>
    [JsonStringEnumMemberName("error")]
    Error,
}

/// <summary>Names of the probes as they appear in the result file and on the command line (<c>--probe</c>).</summary>
public static class ProbeNames
{
    public const string AdminRights = "admin-rights";
    public const string DataRead = "data-read";
    public const string DataWrite = "data-write";
    public const string RegistryRead = "registry-read";
    public const string RegistryWrite = "registry-write";

    /// <summary>TestApp: starts the allowed AppStart.TestHelper and reads its result file.</summary>
    public const string StartHelper = "start-helper";

    /// <summary>TestApp: starts the never-allowed AppStart.TestHelper.Blocked and checks its probe marker.</summary>
    public const string StartBlocked = "start-blocked";

    /// <summary>TestApp and TestHelper.Blocked: starts cmd.exe /c exit 7.</summary>
    public const string StartShell = "start-shell";

    /// <summary>TestHelper: starts cmd.exe /c exit 7 as grandchild of the main application.</summary>
    public const string StartGrandchild = "start-grandchild";

    /// <summary>TestHelper.Blocked: the result file written as first action. Not selectable.</summary>
    public const string Marker = "marker";
}

/// <summary>Value of <see cref="ProbeRun.Mode"/>.</summary>
public static class ProbeModes
{
    /// <summary>Started from a button of the TestApp.</summary>
    public const string Ui = "ui";

    /// <summary>Started from the command line (<c>--probe</c>) or by the TestApp (helpers).</summary>
    public const string Headless = "headless";
}

/// <summary>Who runs the probe: the facts the expected values depend on.</summary>
public sealed record ProcessIdentity
{
    /// <summary>DOMAIN\user of the process token.</summary>
    public string Account { get; init; } = string.Empty;

    public string Sid { get; init; } = string.Empty;

    /// <summary>The Administrators group (S-1-5-32-544) is enabled in the token: the process has admin rights.</summary>
    public bool AdministratorsInToken { get; init; }

    /// <summary>TokenElevation of the process token (information only).</summary>
    public bool TokenElevated { get; init; }

    public int ProcessId { get; init; }

    public int SessionId { get; init; }

    public string? Executable { get; init; }

    public int? ParentProcessId { get; init; }

    /// <summary>Name of the parent process without .exe (e.g. AppStart.Service, AppStart.TestApp); null when it has ended.</summary>
    public string? ParentProcessName { get; init; }
}

/// <summary>Result of one probe in a <see cref="ProbeRun"/>.</summary>
public sealed record ProbeResult
{
    public string Name { get; init; } = string.Empty;

    /// <summary>Outcomes that count as correct in this context (through AppStart or directly). Empty: the probe must not run at all.</summary>
    public IReadOnlyList<ProbeOutcome> Expected { get; init; } = [];

    public ProbeOutcome Actual { get; init; }

    /// <summary>True for granted or started, false for denied, ended or blocked, null for missing or error.</summary>
    public bool? AccessGranted { get; init; }

    /// <summary>Actual is one of Expected and the conditions on child result file and probe marker hold.</summary>
    public bool AsExpected { get; init; }

    /// <summary>What was probed (path, key, command line) and what happened, in English.</summary>
    public string Detail { get; init; } = string.Empty;

    /// <summary>Exception or error message; null on success.</summary>
    public string? Error { get; init; }

    /// <summary>Win32 error code of a failed start or access, if any.</summary>
    public int? NativeErrorCode { get; init; }

    /// <summary>Exit code of a started program, if it ended.</summary>
    public int? ExitCode { get; init; }

    /// <summary>Start probes of helpers: result file the started program was told to write.</summary>
    public string? ChildResultFile { get; init; }

    /// <summary>Start probes of helpers: whether that result file (the probe marker) exists after the start.</summary>
    public bool? MarkerWritten { get; init; }

    /// <summary>Start probes of helpers: the result file of the started program, if it was written and readable.</summary>
    public ProbeRun? Child { get; init; }

    public DateTimeOffset Timestamp { get; init; }
}

/// <summary>Content of one result file: one run of one test application.</summary>
public sealed record ProbeRun
{
    public const string CurrentSchema = "appstart-probes/1";

    public string Schema { get; init; } = CurrentSchema;

    /// <summary>AppStart.TestApp, AppStart.TestHelper or AppStart.TestHelper.Blocked.</summary>
    public string Program { get; init; } = string.Empty;

    public string? Version { get; init; }

    public string RunId { get; init; } = string.Empty;

    /// <summary><see cref="ProbeModes.Ui"/> or <see cref="ProbeModes.Headless"/>.</summary>
    public string Mode { get; init; } = ProbeModes.Headless;

    /// <summary>The process runs through AppStart (as the application account); decides the expected values.</summary>
    public bool ThroughAppStart { get; init; }

    public string ThroughAppStartReason { get; init; } = string.Empty;

    public ProcessIdentity Identity { get; init; } = new();

    public DateTimeOffset StartedAt { get; init; }

    public DateTimeOffset FinishedAt { get; init; }

    /// <summary>Path of this result file.</summary>
    public string ResultFile { get; init; } = string.Empty;

    /// <summary>Every probe of the run is as expected.</summary>
    public bool Passed { get; init; }

    public IReadOnlyList<ProbeResult> Probes { get; init; } = [];
}
