namespace AppStart.Probes;

/// <summary>File system as seen by the probes. Exceptions as in System.IO (UnauthorizedAccessException, DirectoryNotFoundException, ...).</summary>
public interface IProbeFileSystem
{
    IReadOnlyList<string> ListDirectory(string path);

    bool FileExists(string path);

    string ReadAllText(string path);

    void WriteAllText(string path, string content);

    void DeleteFile(string path);

    void CreateDirectory(string path);
}

/// <summary>
/// 64-bit view of HKEY_LOCAL_MACHINE. Denied access throws UnauthorizedAccessException or SecurityException,
/// a missing key returns null or false.
/// </summary>
public interface IProbeRegistry
{
    /// <summary>Opens the key for reading and lists its values; null when the key does not exist.</summary>
    IReadOnlyList<string>? GetValueNames(string subKey);

    /// <summary>Opens the existing key for writing (never creates it) and sets a string value; false when the key does not exist.</summary>
    bool SetValue(string subKey, string name, string value);

    string? GetValue(string subKey, string name);

    void DeleteValue(string subKey, string name);
}

/// <summary>Outcome of starting a program and waiting for it.</summary>
public sealed record ProcessRunResult
{
    /// <summary>CreateProcess returned a process.</summary>
    public bool Started { get; init; }

    public int? ProcessId { get; init; }

    /// <summary>Exit code once ended; null when the start failed or it was still running at the timeout.</summary>
    public int? ExitCode { get; init; }

    /// <summary>Still running at the timeout; it was killed.</summary>
    public bool TimedOut { get; init; }

    /// <summary>Win32 error of a failed start.</summary>
    public int? NativeErrorCode { get; init; }

    public string? Error { get; init; }
}

/// <summary>Starts a program without a window and waits for its end.</summary>
public interface IProcessStarter
{
    ProcessRunResult Run(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout);
}

/// <summary>Identity of the current process.</summary>
public interface IIdentityProvider
{
    ProcessIdentity Current();
}

/// <summary>What the probes target. Defaults are those of the TestApp (manual chapter Installation, acceptance test).</summary>
public sealed record ProbeTargets
{
    public const string DefaultRegistrySubKey = @"SOFTWARE\AppStartTest";

    /// <summary>Protected data folder (C:\ProgramData\AppStartTest).</summary>
    public required string DataDirectory { get; init; }

    /// <summary>Protected registry key below HKLM.</summary>
    public string RegistrySubKey { get; init; } = DefaultRegistrySubKey;

    /// <summary>AppStart.TestHelper.exe next to the running program.</summary>
    public required string HelperPath { get; init; }

    /// <summary>AppStart.TestHelper.Blocked.exe next to the running program.</summary>
    public required string BlockedPath { get; init; }

    /// <summary>cmd.exe in System32.</summary>
    public required string ShellPath { get; init; }

    /// <summary>Folder for result files when neither --out nor --out-dir is given (see <see cref="ProbeResultStore.DefaultDirectory"/>).</summary>
    public required string ResultDirectory { get; init; }

    public static ProbeTargets ForSystem(string baseDirectory)
    {
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        return new ProbeTargets
        {
            DataDirectory = Path.Combine(programData, "AppStartTest"),
            HelperPath = Path.Combine(baseDirectory, ProbePrograms.TestHelper.FileName),
            BlockedPath = Path.Combine(baseDirectory, ProbePrograms.TestHelperBlocked.FileName),
            ShellPath = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            ResultDirectory = ProbeResultStore.DefaultDirectory(programData),
        };
    }
}

/// <summary>Everything a probe run needs from the machine.</summary>
public sealed record ProbeEnvironment(
    IProbeFileSystem FileSystem,
    IProbeRegistry Registry,
    IProcessStarter Processes,
    IIdentityProvider Identity,
    TimeProvider Clock,
    ProbeTargets Targets)
{
    /// <summary>The real machine; helper programs are looked for in <paramref name="baseDirectory"/>.</summary>
    public static ProbeEnvironment ForSystem(string baseDirectory) => new(
        new SystemFileSystem(),
        new SystemRegistry(),
        new SystemProcessStarter(),
        new SystemIdentityProvider(),
        TimeProvider.System,
        ProbeTargets.ForSystem(baseDirectory));
}
