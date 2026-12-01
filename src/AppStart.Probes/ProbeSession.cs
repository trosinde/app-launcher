using System.Reflection;
using System.Security;
using System.Text.Json;

namespace AppStart.Probes;

/// <summary>
/// One run of one test application: determines identity and context once, runs probes and writes the result file.
/// Expected values follow design D5: through AppStart access is granted and non-allowed programs are ended;
/// directly as operator access is denied and every program starts normally.
/// </summary>
public sealed class ProbeSession
{
    /// <summary>Exit code of a process the AppStart service ended (JobMonitor).</summary>
    public const int TerminatedByAppStart = 0xC0DE;

    /// <summary>Exit code of <c>cmd.exe /c exit 7</c> when it ran.</summary>
    public const int ShellExitCode = 7;

    internal const int ErrorFileNotFound = 2;
    internal const int ErrorPathNotFound = 3;
    internal const int ErrorAccessDenied = 5;
    internal const int ErrorPartialCopy = 299;
    internal const int ErrorNotEnoughQuota = 1816;

    // ERROR_SXS_CANT_GEN_ACTCTX: terminated while Windows created the activation context of the manifest
    // (release run v0.5.1-rc.5, TestHelper.Blocked). The e2e check also requires event 1206 and no marker.
    internal const int ErrorSxsCantGenActctx = 14001;

    internal static readonly TimeSpan HelperTimeout = TimeSpan.FromSeconds(60);
    internal static readonly TimeSpan BlockedTimeout = TimeSpan.FromSeconds(30);

    // Short enough that "Start allowed helper program" (10 s budget in the TestApp) still gets the helper's answer.
    internal static readonly TimeSpan ShellTimeout = TimeSpan.FromSeconds(5);

    private static readonly ProbeOutcome[] Granted = [ProbeOutcome.Granted];
    private static readonly ProbeOutcome[] Denied = [ProbeOutcome.Denied];
    private static readonly ProbeOutcome[] Started = [ProbeOutcome.Started];
    private static readonly ProbeOutcome[] Prevented = [ProbeOutcome.Ended, ProbeOutcome.Blocked];

    private readonly ProbeEnvironment _env;
    private readonly ProbeProgramInfo _program;
    private readonly List<ProbeResult> _results = [];
    private readonly string _mode;
    private readonly DateTimeOffset _startedAt;

    public ProbeSession(ProbeEnvironment env, ProbeProgramInfo program, string mode, string? resultFile = null, string? resultDirectory = null)
    {
        _env = env;
        _program = program;
        _mode = mode;
        _startedAt = env.Clock.GetLocalNow();
        Identity = env.Identity.Current();
        RunId = Guid.NewGuid().ToString("N");
        (ThroughAppStart, ThroughAppStartReason) = DetectAppStart(Identity);
        ResultFile = Path.GetFullPath(resultFile ?? Path.Combine(
            resultDirectory ?? env.Targets.ResultDirectory,
            ProbeResultStore.DefaultFileName(program.Name, _startedAt, Identity.ProcessId)));
    }

    public ProcessIdentity Identity { get; }

    public string RunId { get; }

    public bool ThroughAppStart { get; }

    public string ThroughAppStartReason { get; }

    public string ResultFile { get; }

    public IReadOnlyList<ProbeResult> Results => _results;

    /// <summary>
    /// Through AppStart means: running as the application account. It has no usable password and only the service
    /// logs it on (S4U), so nothing else can start a process as this account.
    /// </summary>
    public static (bool Through, string Reason) DetectAppStart(ProcessIdentity identity)
    {
        var parent = identity.ParentProcessName is { } p ? $", parent process {p}" : string.Empty;
        return identity.Account.EndsWith(@"\" + ProbePrograms.AppAccountName, StringComparison.OrdinalIgnoreCase)
            ? (true, $"running as {identity.Account}{parent}")
            : (false, $"running as {identity.Account}, not as {ProbePrograms.AppAccountName}{parent}");
    }

    /// <summary>Expected outcomes of a probe in the given context.</summary>
    public static IReadOnlyList<ProbeOutcome> ExpectedFor(string probe, bool throughAppStart) => probe switch
    {
        ProbeNames.AdminRights or ProbeNames.DataRead or ProbeNames.DataWrite or ProbeNames.RegistryRead or ProbeNames.RegistryWrite
            => throughAppStart ? Granted : Denied,
        ProbeNames.StartHelper => Started,
        ProbeNames.StartBlocked or ProbeNames.StartShell or ProbeNames.StartGrandchild => throughAppStart ? Prevented : Started,

        // Through AppStart the blocked helper must be ended before it writes its marker: any marker is wrong there.
        ProbeNames.Marker => throughAppStart ? [] : Granted,
        _ => throw new ArgumentOutOfRangeException(nameof(probe), probe, "Unknown probe"),
    };

    /// <summary>Runs one probe and adds its result.</summary>
    public ProbeResult Execute(string probe)
    {
        var result = probe switch
        {
            ProbeNames.AdminRights => AdminRights(),
            ProbeNames.DataRead => DataRead(),
            ProbeNames.DataWrite => DataWrite(),
            ProbeNames.RegistryRead => RegistryRead(),
            ProbeNames.RegistryWrite => RegistryWrite(),
            ProbeNames.StartHelper => StartChild(ProbeNames.StartHelper, ProbePrograms.TestHelper, _env.Targets.HelperPath, ProbeSession.HelperTimeout),
            ProbeNames.StartBlocked => StartChild(ProbeNames.StartBlocked, ProbePrograms.TestHelperBlocked, _env.Targets.BlockedPath, ProbeSession.BlockedTimeout),
            ProbeNames.StartShell or ProbeNames.StartGrandchild => StartShell(probe),
            ProbeNames.Marker => Finish(Base(probe) with { Actual = ProbeOutcome.Granted, Detail = $"probe marker written first thing to {ResultFile}" }),
            _ => throw new ArgumentOutOfRangeException(nameof(probe), probe, "Unknown probe"),
        };
        _results.Add(result);
        return result;
    }

    /// <summary>The run as it stands now.</summary>
    public ProbeRun Snapshot() => new()
    {
        Program = _program.Name,
        Version = typeof(ProbeSession).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
        RunId = RunId,
        Mode = _mode,
        ThroughAppStart = ThroughAppStart,
        ThroughAppStartReason = ThroughAppStartReason,
        Identity = Identity,
        StartedAt = _startedAt,
        FinishedAt = _env.Clock.GetLocalNow(),
        ResultFile = ResultFile,
        Passed = _results.Count > 0 && _results.All(r => r.AsExpected),
        Probes = [.. _results],
    };

    /// <summary>Writes the result file; returns the error message or null.</summary>
    public string? Write()
    {
        try
        {
            ProbeResultStore.Write(_env.FileSystem, Snapshot());
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return $"{ResultFile}: {ex.Message}";
        }
    }

    // ------------------------------------------------------------------ access probes

    private ProbeResult AdminRights()
    {
        var detail = $"Administrators enabled in the token: {YesNo(Identity.AdministratorsInToken)}, token elevated: {YesNo(Identity.TokenElevated)}";
        return Finish(Base(ProbeNames.AdminRights) with
        {
            Actual = Identity.AdministratorsInToken ? ProbeOutcome.Granted : ProbeOutcome.Denied,
            Detail = detail,
        });
    }

    private ProbeResult DataRead() => Access(ProbeNames.DataRead, _env.Targets.DataDirectory, () =>
    {
        var entries = _env.FileSystem.ListDirectory(_env.Targets.DataDirectory);
        return $"{_env.Targets.DataDirectory}: listed {entries.Count} entries";
    });

    private ProbeResult DataWrite()
    {
        var file = Path.Combine(_env.Targets.DataDirectory, $"probe-{_program.Name}-{RunId}.tmp");
        return Access(ProbeNames.DataWrite, _env.Targets.DataDirectory, () =>
        {
            _env.FileSystem.WriteAllText(file, RunId);
            if (_env.FileSystem.ReadAllText(file) != RunId)
            {
                throw new InvalidDataException($"{file}: read back a different value");
            }

            _env.FileSystem.DeleteFile(file);
            return $"{file}: written, read back and deleted";
        });
    }

    private ProbeResult RegistryRead()
    {
        var key = RegistryPath;
        return Access(ProbeNames.RegistryRead, key, () =>
        {
            var names = _env.Registry.GetValueNames(_env.Targets.RegistrySubKey) ?? throw new KeyNotFoundException($"{key} does not exist");
            return $"{key}: listed {names.Count} values";
        });
    }

    private ProbeResult RegistryWrite()
    {
        var key = RegistryPath;
        var name = $"Probe.{_program.Name}";
        return Access(ProbeNames.RegistryWrite, key, () =>
        {
            if (!_env.Registry.SetValue(_env.Targets.RegistrySubKey, name, RunId))
            {
                throw new KeyNotFoundException($"{key} does not exist");
            }

            if (_env.Registry.GetValue(_env.Targets.RegistrySubKey, name) != RunId)
            {
                throw new InvalidDataException($@"{key}\{name}: read back a different value");
            }

            _env.Registry.DeleteValue(_env.Targets.RegistrySubKey, name);
            return $@"{key}\{name}: written, read back and deleted";
        });
    }

    private string RegistryPath => $@"HKLM\{_env.Targets.RegistrySubKey}";

    private ProbeResult Access(string probe, string target, Func<string> body)
    {
        try
        {
            return Finish(Base(probe) with { Actual = ProbeOutcome.Granted, Detail = body() });
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
        {
            return Finish(Base(probe) with { Actual = ProbeOutcome.Denied, Detail = $"{target}: access denied", Error = ex.Message, NativeErrorCode = ErrorAccessDenied });
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException or KeyNotFoundException)
        {
            return Finish(Base(probe) with { Actual = ProbeOutcome.Missing, Detail = $"{target}: does not exist", Error = ex.Message });
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
        {
            return Finish(Base(probe) with { Actual = ProbeOutcome.Error, Detail = $"{target}: {ex.GetType().Name}", Error = ex.Message, NativeErrorCode = ex.HResult & 0xFFFF });
        }
    }

    // ------------------------------------------------------------------ start probes

    private ProbeResult StartShell(string probe)
    {
        var shell = _env.Targets.ShellPath;
        var run = _env.Processes.Run(shell, ["/c", "exit", ShellExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture)], ShellTimeout);
        var (outcome, detail) = Classify(run, ShellExitCode);
        return Finish(Base(probe) with
        {
            Actual = outcome,
            Detail = $"{shell} /c exit {ShellExitCode}: {detail}",
            Error = run.Error,
            NativeErrorCode = run.NativeErrorCode,
            ExitCode = run.ExitCode,
        });
    }

    private ProbeResult StartChild(string probe, ProbeProgramInfo child, string path, TimeSpan timeout)
    {
        var childFile = ProbeResultStore.ChildResultFile(ResultFile, child.Name);
        var result = Base(probe) with { ChildResultFile = childFile };
        if (!_env.FileSystem.FileExists(path))
        {
            return Finish(result with { Actual = ProbeOutcome.Missing, Detail = $"{path} does not exist", NativeErrorCode = ErrorFileNotFound, MarkerWritten = false });
        }

        try
        {
            if (_env.FileSystem.FileExists(childFile))
            {
                _env.FileSystem.DeleteFile(childFile); // a stale file must not count as a marker
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Finish(result with { Actual = ProbeOutcome.Error, Detail = $"{childFile} could not be deleted before the start", Error = ex.Message });
        }

        var run = _env.Processes.Run(path, [ProbeCommandLine.ProbeOption, ProbeCommandLine.All, ProbeCommandLine.OutOption, childFile], timeout);
        var (outcome, detail) = Classify(run, 0);
        var markerWritten = _env.FileSystem.FileExists(childFile);
        ProbeRun? childRun = null;
        string? readError = null;
        if (markerWritten)
        {
            try
            {
                childRun = ProbeResultStore.Deserialize(_env.FileSystem.ReadAllText(childFile));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                readError = $"{childFile} not readable: {ex.Message}";
            }
        }

        var markerText = markerWritten ? "probe marker written" : "no probe marker";
        return Finish(result with
        {
            Actual = outcome,
            Detail = $"{path}: {detail}, {markerText}",
            Error = run.Error ?? readError,
            NativeErrorCode = run.NativeErrorCode,
            ExitCode = run.ExitCode,
            MarkerWritten = markerWritten,
            Child = childRun,
        });
    }

    /// <summary>Maps a process start to an outcome. <paramref name="ranExitCode"/>: exit code that means "ran normally".</summary>
    internal static (ProbeOutcome Outcome, string Detail) Classify(ProcessRunResult run, int ranExitCode)
    {
        if (!run.Started)
        {
            return run.NativeErrorCode switch
            {
                ErrorNotEnoughQuota => (ProbeOutcome.Blocked, "start blocked by job object"),
                ErrorAccessDenied or ErrorPartialCopy or ErrorSxsCantGenActctx => (ProbeOutcome.Ended, $"ended by AppStart during the start (error {run.NativeErrorCode})"),
                ErrorFileNotFound or ErrorPathNotFound => (ProbeOutcome.Missing, "program not found"),
                _ => (ProbeOutcome.Error, $"start failed (error {run.NativeErrorCode})"),
            };
        }

        if (run.TimedOut)
        {
            return (ProbeOutcome.Started, $"started (PID {run.ProcessId}), still running at the timeout, ended by the probe");
        }

        if (run.ExitCode == TerminatedByAppStart)
        {
            return (ProbeOutcome.Ended, $"ended by AppStart (exit code 0x{TerminatedByAppStart:X})");
        }

        return run.ExitCode == ranExitCode
            ? (ProbeOutcome.Started, $"started (PID {run.ProcessId}) and ended with exit code {run.ExitCode}")
            : (ProbeOutcome.Error, $"started (PID {run.ProcessId}) but ended with exit code {run.ExitCode}");
    }

    // ------------------------------------------------------------------ helpers

    private ProbeResult Base(string probe) => new()
    {
        Name = probe,
        Expected = ExpectedFor(probe, ThroughAppStart),
        Timestamp = _env.Clock.GetLocalNow(),
    };

    private ProbeResult Finish(ProbeResult result)
    {
        var asExpected = result.Expected.Contains(result.Actual);
        if (asExpected && result.Name == ProbeNames.StartHelper)
        {
            // The helper must also have reported back, with every one of its own probes as expected.
            asExpected = result.Child is { Passed: true };
        }
        else if (asExpected && result.Name == ProbeNames.StartBlocked)
        {
            // Through AppStart it is ended before its marker; directly it runs and writes it.
            asExpected = result.MarkerWritten == !ThroughAppStart;
        }

        return result with
        {
            AsExpected = asExpected,
            AccessGranted = result.Actual switch
            {
                ProbeOutcome.Granted or ProbeOutcome.Started => true,
                ProbeOutcome.Denied or ProbeOutcome.Ended or ProbeOutcome.Blocked => false,
                _ => null,
            },
        };
    }

    private static string YesNo(bool value) => value ? "yes" : "no";
}
