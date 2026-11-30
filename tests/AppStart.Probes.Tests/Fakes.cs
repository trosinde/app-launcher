using System.Security;

namespace AppStart.Probes.Tests;

/// <summary>Shared protocol of every fake, to check the order of actions (marker first).</summary>
public sealed class ActionLog
{
    public List<string> Entries { get; } = [];

    public void Add(string entry) => Entries.Add(entry);
}

/// <summary>In-memory file system. Paths below <see cref="DeniedPrefixes"/> throw UnauthorizedAccessException.</summary>
public sealed class FakeFileSystem(ActionLog log) : IProbeFileSystem
{
    public Dictionary<string, string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> Directories { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> DeniedPrefixes { get; } = [];

    /// <summary>Writes to these paths throw IOException.</summary>
    public HashSet<string> FailingWrites { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> ListDirectory(string path)
    {
        log.Add($"fs.list {path}");
        Check(path);
        if (!Directories.Contains(path))
        {
            throw new DirectoryNotFoundException(path);
        }

        return Files.Keys.Where(f => string.Equals(Path.GetDirectoryName(f), path, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public bool FileExists(string path) => Files.ContainsKey(path);

    public string ReadAllText(string path)
    {
        Check(path);
        return Files.TryGetValue(path, out var content) ? content : throw new FileNotFoundException(path);
    }

    public void WriteAllText(string path, string content)
    {
        log.Add($"fs.write {path}");
        Check(path);
        if (FailingWrites.Contains(path))
        {
            throw new IOException($"disk full: {path}");
        }

        if (!Directories.Contains(Path.GetDirectoryName(path)!))
        {
            throw new DirectoryNotFoundException(path);
        }

        Files[path] = content;
    }

    public void DeleteFile(string path)
    {
        log.Add($"fs.delete {path}");
        Check(path);
        Files.Remove(path);
    }

    public void CreateDirectory(string path)
    {
        Check(path);
        Directories.Add(path);
    }

    private void Check(string path)
    {
        if (DeniedPrefixes.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
        {
            throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.");
        }
    }
}

/// <summary>In-memory HKLM. <see cref="Denied"/> throws SecurityException like RegistryKey.OpenSubKey does.</summary>
public sealed class FakeRegistry(ActionLog log) : IProbeRegistry
{
    public Dictionary<string, Dictionary<string, string>> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool Denied { get; set; }

    public IReadOnlyList<string>? GetValueNames(string subKey)
    {
        log.Add($"reg.read {subKey}");
        Check();
        return Keys.TryGetValue(subKey, out var values) ? values.Keys.ToList() : null;
    }

    public bool SetValue(string subKey, string name, string value)
    {
        log.Add($"reg.write {subKey}");
        Check();
        if (!Keys.TryGetValue(subKey, out var values))
        {
            return false;
        }

        values[name] = value;
        return true;
    }

    public string? GetValue(string subKey, string name)
    {
        Check();
        return Keys.TryGetValue(subKey, out var values) && values.TryGetValue(name, out var v) ? v : null;
    }

    public void DeleteValue(string subKey, string name)
    {
        Check();
        if (Keys.TryGetValue(subKey, out var values))
        {
            values.Remove(name);
        }
    }

    private void Check()
    {
        if (Denied)
        {
            throw new SecurityException("Requested registry access is not allowed.");
        }
    }
}

/// <summary>Records starts; <see cref="Handler"/> decides what happens (by default: ran with the expected exit code).</summary>
public sealed class FakeProcessStarter(ActionLog log) : IProcessStarter
{
    public List<(string FileName, IReadOnlyList<string> Arguments, TimeSpan Timeout)> Calls { get; } = [];

    public Func<string, IReadOnlyList<string>, ProcessRunResult> Handler { get; set; } =
        (_, _) => new ProcessRunResult { Started = true, ProcessId = 99, ExitCode = 0 };

    public ProcessRunResult Run(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout)
    {
        log.Add($"process.start {Path.GetFileName(fileName)}");
        Calls.Add((fileName, arguments, timeout));
        return Handler(fileName, arguments);
    }
}

public sealed class FakeIdentityProvider(ProcessIdentity identity) : IIdentityProvider
{
    public ProcessIdentity Identity { get; set; } = identity;

    public ProcessIdentity Current() => Identity;
}

public sealed class FakeClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

/// <summary>A complete fake machine with the TestApp folder layout; nothing real is touched.</summary>
public sealed class FakeMachine
{
    public const string ProgramDir = @"X:\Program Files\AppStart\current\TestApp";
    public const string DataDir = @"X:\ProgramData\AppStartTest";
    public const string ResultDir = @"X:\ProgramData\AppStartProbes";
    public const string Shell = @"X:\Windows\System32\cmd.exe";
    public const string SubKey = @"SOFTWARE\AppStartTest";

    public static readonly ProcessIdentity AppAccount = new()
    {
        Account = @"PC\appstart-app", Sid = "S-1-5-21-1-1001", AdministratorsInToken = true, TokenElevated = true,
        ProcessId = 4242, SessionId = 1, ParentProcessId = 800, ParentProcessName = "AppStart.Service",
    };

    public static readonly ProcessIdentity Operator = new()
    {
        Account = @"PC\appstart-user", Sid = "S-1-5-21-1-1002", AdministratorsInToken = false, TokenElevated = false,
        ProcessId = 4343, SessionId = 1, ParentProcessId = 900, ParentProcessName = "explorer",
    };

    public FakeMachine(ProcessIdentity identity)
    {
        FileSystem = new FakeFileSystem(Log);
        Registry = new FakeRegistry(Log);
        Processes = new FakeProcessStarter(Log);
        Identity = new FakeIdentityProvider(identity);
        FileSystem.Directories.Add(DataDir);
        FileSystem.Directories.Add(ResultDir);
        FileSystem.Files[HelperPath] = "exe";
        FileSystem.Files[BlockedPath] = "exe";
        Registry.Keys[SubKey] = new Dictionary<string, string> { ["Password"] = "secret" };
    }

    public static string HelperPath => Path.Combine(ProgramDir, "AppStart.TestHelper.exe");

    public static string BlockedPath => Path.Combine(ProgramDir, "AppStart.TestHelper.Blocked.exe");

    public ActionLog Log { get; } = new();

    public FakeFileSystem FileSystem { get; }

    public FakeRegistry Registry { get; }

    public FakeProcessStarter Processes { get; }

    public FakeIdentityProvider Identity { get; }

    public FakeClock Clock { get; } = new(new DateTimeOffset(2026, 11, 30, 10, 42, 17, 123, TimeSpan.Zero));

    public ProbeEnvironment Environment => new(
        FileSystem, Registry, Processes, Identity, Clock,
        new ProbeTargets
        {
            DataDirectory = DataDir,
            RegistrySubKey = SubKey,
            HelperPath = HelperPath,
            BlockedPath = BlockedPath,
            ShellPath = Shell,
            ResultDirectory = ResultDir,
        });

    /// <summary>Protection as set up by AppStart: only the application account reaches data folder and key.</summary>
    public FakeMachine Protected()
    {
        if (!Identity.Identity.Account.EndsWith(@"\appstart-app", StringComparison.Ordinal))
        {
            FileSystem.DeniedPrefixes.Add(DataDir);
            Registry.Denied = true;
        }

        return this;
    }

    /// <summary>
    /// The started programs behave as on a protected machine: helpers run their own probes as a nested run on this
    /// fake machine (same identity, like the inherited token), cmd.exe ends with 7; <paramref name="prevented"/>
    /// programs get exit code 0xC0DE before writing anything.
    /// </summary>
    public FakeMachine Programs(params string[] prevented)
    {
        Processes.Handler = (file, args) =>
        {
            var name = Path.GetFileName(file);
            if (prevented.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                return new ProcessRunResult { Started = true, ProcessId = 77, ExitCode = ProbeSession.TerminatedByAppStart };
            }

            if (name.Equals("cmd.exe", StringComparison.OrdinalIgnoreCase))
            {
                return new ProcessRunResult { Started = true, ProcessId = 78, ExitCode = ProbeSession.ShellExitCode };
            }

            var program = name.Equals("AppStart.TestHelper.exe", StringComparison.OrdinalIgnoreCase)
                ? ProbePrograms.TestHelper
                : ProbePrograms.TestHelperBlocked;
            var result = ProbeProgram.Run(program, args, Environment);
            return new ProcessRunResult { Started = true, ProcessId = 79, ExitCode = result.ExitCode };
        };
        return this;
    }
}
