using System.Diagnostics;
using System.Security.Principal;
using System.Text.RegularExpressions;
using AppStart.Core;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;
using Windows.Win32.System.Threading;

namespace AppStart.Setup.Engine.Removal;

/// <summary>One entry under HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall.</summary>
public sealed record UninstallEntry(string KeyName, string? DisplayName, string? Publisher, int? WindowsInstaller, string? DisplayVersion);

/// <summary>The real <see cref="IUninstallCleanup"/>. Needs admin rights (runs elevated or as SYSTEM in the uninstall hook).</summary>
public sealed partial class UninstallCleanup : IUninstallCleanup
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string ProfileListKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";

    /// <summary>C:\Program Files\AppStart (Velopack INSTALLFOLDER, --packTitle AppStart).</summary>
    public static string ProgramFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AppStart");

    public int StopProcessesOf(SecurityIdentifier account)
    {
        var stopped = 0;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.Id is 0 or 4 || !Equals(OwnerOf(process.Id), account))
                {
                    continue;
                }

                try
                {
                    process.Kill();
                    process.WaitForExit(5000);
                    stopped++;
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // Already ended.
                }
            }
        }

        return stopped;
    }

    public unsafe int SignOutSessionsOf(SecurityIdentifier account)
    {
        Windows.Win32.System.RemoteDesktop.WTS_SESSION_INFOW* sessions;
        uint count;
        if (!PInvoke.WTSEnumerateSessions(HANDLE.WTS_CURRENT_SERVER_HANDLE, 0, 1, &sessions, &count))
        {
            throw new System.ComponentModel.Win32Exception();
        }

        var ids = new List<uint>();
        try
        {
            for (var i = 0; i < count; i++)
            {
                var id = sessions[i].SessionId;
                if (Equals(SessionUser(id), account))
                {
                    ids.Add(id);
                }
            }
        }
        finally
        {
            PInvoke.WTSFreeMemory(sessions);
        }

        foreach (var id in ids)
        {
            // bWait: returns after the session has been signed out (its processes ended).
            if (!PInvoke.WTSLogoffSession(HANDLE.WTS_CURRENT_SERVER_HANDLE, id, true))
            {
                throw new System.ComponentModel.Win32Exception();
            }
        }

        return ids.Count;
    }

    // DOMAIN\user of a session, resolved to a SID; null for sessions without a user (services, listener).
    private static SecurityIdentifier? SessionUser(uint sessionId)
    {
        var user = SessionString(sessionId, Windows.Win32.System.RemoteDesktop.WTS_INFO_CLASS.WTSUserName);
        if (string.IsNullOrEmpty(user))
        {
            return null;
        }

        var domain = SessionString(sessionId, Windows.Win32.System.RemoteDesktop.WTS_INFO_CLASS.WTSDomainName);
        try
        {
            var name = string.IsNullOrEmpty(domain) ? user : $"{domain}\\{user}";
            return (SecurityIdentifier)new NTAccount(name).Translate(typeof(SecurityIdentifier));
        }
        catch (Exception ex) when (ex is IdentityNotMappedException or SystemException)
        {
            return null;
        }
    }

    private static unsafe string? SessionString(uint sessionId, Windows.Win32.System.RemoteDesktop.WTS_INFO_CLASS infoClass)
    {
        PWSTR buffer;
        uint bytes;
        if (!PInvoke.WTSQuerySessionInformation(HANDLE.WTS_CURRENT_SERVER_HANDLE, sessionId, infoClass, &buffer, &bytes))
        {
            return null;
        }

        try
        {
            return buffer.ToString();
        }
        finally
        {
            PInvoke.WTSFreeMemory(buffer.Value);
        }
    }

    public void StopAndDeleteService()
    {
        if (Sc($"query {AppStartConstants.ServiceName}", out _) != 0)
        {
            return;
        }

        Sc($"stop {AppStartConstants.ServiceName}", out _);
        for (var i = 0; i < 60; i++)
        {
            Sc($"query {AppStartConstants.ServiceName}", out var output);
            if (!output.Contains("RUNNING", StringComparison.Ordinal) && !output.Contains("PENDING", StringComparison.Ordinal))
            {
                break;
            }

            Thread.Sleep(250);
        }

        var code = Sc($"delete {AppStartConstants.ServiceName}", out var deleteOutput);
        if (code != 0 && code != 1060) // 1060: does not exist
        {
            throw new InvalidOperationException($"sc delete {AppStartConstants.ServiceName}: {code} {deleteOutput.Trim()}");
        }
    }

    public void DeleteStartMenuFolder()
    {
        if (Directory.Exists(Cli.StartMenu.Folder))
        {
            Directory.Delete(Cli.StartMenu.Folder, recursive: true);
        }
    }

    public void RemoveVelopackLeftovers()
    {
        foreach (var profile in ProfileFolders())
        {
            var local = Path.Combine(profile, "AppData", "Local");
            BestEffort(() =>
            {
                var velopack = Path.Combine(local, "velopack");
                foreach (var log in SafeFiles(velopack, $"velopack_{AppStartConstants.PackageId}*.log"))
                {
                    File.Delete(log);
                }

                DeleteIfEmpty(velopack);
            });
            BestEffort(() => DeleteDirectory(Path.Combine(local, "Temp", $"velopack_{AppStartConstants.PackageId}")));
            BestEffort(() =>
            {
                // Velopack's per-user fallback folder; only when it holds nothing but its own "packages" folder.
                var fallback = Path.Combine(local, AppStartConstants.PackageId);
                if (Directory.Exists(fallback) && IsVelopackFallback(Directory.EnumerateFileSystemEntries(fallback).Select(Path.GetFileName)))
                {
                    Directory.Delete(fallback, recursive: true);
                }
            });
        }

        BestEffort(() => DeleteDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp", $"velopack_{AppStartConstants.PackageId}")));

        // Uninstall entry Velopack writes outside the MSI (key = package id); only when it points to AppStart's folder.
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            BestEffort(() =>
            {
                using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var uninstall = hklm.OpenSubKey(UninstallKey, writable: true);
                using var entry = uninstall?.OpenSubKey(AppStartConstants.PackageId);
                if (entry is not null && IsOwnInstallLocation(entry.GetValue("InstallLocation") as string, ProgramFolder))
                {
                    entry.Close();
                    uninstall!.DeleteSubKeyTree(AppStartConstants.PackageId, throwOnMissingSubKey: false);
                }
            });
        }
    }

    public void DeleteEventSource()
    {
        if (EventLog.SourceExists(AppStartConstants.EventSource))
        {
            EventLog.DeleteEventSource(AppStartConstants.EventSource);
        }
    }

    public string? FindInstalledProductCode()
    {
        var entries = new List<UninstallEntry>();
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var uninstall = hklm.OpenSubKey(UninstallKey);
            foreach (var name in uninstall?.GetSubKeyNames() ?? [])
            {
                using var key = uninstall!.OpenSubKey(name);
                if (key is null)
                {
                    continue;
                }

                entries.Add(new UninstallEntry(name, key.GetValue("DisplayName") as string, key.GetValue("Publisher") as string,
                    key.GetValue("WindowsInstaller") as int?, key.GetValue("DisplayVersion") as string));
            }
        }

        return SelectProductCode(entries);
    }

    public void StartProductRemoval(string productCode)
    {
        if (!ProductCode().IsMatch(productCode))
        {
            throw new ArgumentException($"Invalid product code {productCode}.", nameof(productCode));
        }

        var msiexec = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
        // Working directory System32: msiexec would otherwise inherit the caller's, e.g. the program folder, and
        // Windows Installer could not delete it (complete-uninstall D4, release run v0.6.1).
        using var _ = Process.Start(new ProcessStartInfo(msiexec, $"/x {productCode} /qn")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Environment.SystemDirectory,
        })
            ?? throw new InvalidOperationException("msiexec.exe could not be started.");
    }

    /// <summary>
    /// The AppStart MSI among the uninstall entries: key {ProductCode}, DisplayName and Publisher "AppStart",
    /// WindowsInstaller 1. With several (should not happen) the highest DisplayVersion.
    /// </summary>
    public static string? SelectProductCode(IEnumerable<UninstallEntry> entries) =>
        entries
            .Where(e => ProductCode().IsMatch(e.KeyName)
                        && e.DisplayName == AppStartConstants.PackageId
                        && e.Publisher == AppStartConstants.PackageId
                        && e.WindowsInstaller == 1)
            .OrderByDescending(e => Version.TryParse(e.DisplayVersion, out var v) ? v : new Version(0, 0))
            .Select(e => e.KeyName.ToUpperInvariant())
            .FirstOrDefault();

    /// <summary>True when <paramref name="location"/> is the program folder of AppStart (or inside it).</summary>
    public static bool IsOwnInstallLocation(string? location, string programFolder)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return false;
        }

        var normalized = location.Trim().TrimEnd('\\');
        var folder = programFolder.TrimEnd('\\');
        return normalized.Equals(folder, StringComparison.OrdinalIgnoreCase)
               || normalized.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Velopack's fallback folder %LocalAppData%\AppStart holds at most "packages" (and is otherwise someone else's).</summary>
    public static bool IsVelopackFallback(IEnumerable<string?> entryNames) =>
        entryNames.All(n => string.Equals(n, "packages", StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"^\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}$")]
    private static partial Regex ProductCode();

    private static unsafe SecurityIdentifier? OwnerOf(int processId)
    {
        var process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)processId);
        if (process.IsNull)
        {
            return null;
        }

        try
        {
            HANDLE token;
            if (!PInvoke.OpenProcessToken(process, TOKEN_ACCESS_MASK.TOKEN_QUERY, &token))
            {
                return null;
            }

            try
            {
                using var identity = new WindowsIdentity((nint)token.Value);
                return identity.User;
            }
            finally
            {
                PInvoke.CloseHandle(token);
            }
        }
        finally
        {
            PInvoke.CloseHandle(process);
        }
    }

    // All profile folders from the ProfileList (users and the SYSTEM profile).
    private static IEnumerable<string> ProfileFolders()
    {
        var folders = new List<string>();
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var list = hklm.OpenSubKey(ProfileListKey);
        foreach (var sid in list?.GetSubKeyNames() ?? [])
        {
            using var profile = list!.OpenSubKey(sid);
            if (profile?.GetValue("ProfileImagePath") is string path && path.Length > 0)
            {
                folders.Add(Environment.ExpandEnvironmentVariables(path));
            }
        }

        return folders.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).ToList();
    }

    private static IEnumerable<string> SafeFiles(string folder, string pattern) =>
        Directory.Exists(folder) ? Directory.GetFiles(folder, pattern) : [];

    private static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private static void DeleteIfEmpty(string path)
    {
        if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
        {
            Directory.Delete(path);
        }
    }

    private static void BestEffort(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Leftover of Velopack, not of AppStart's setup: never a reason to keep the data.
        }
    }

    private static int Sc(string arguments, out string output)
    {
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            UseShellExecute = false,
        })!;
        output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode;
    }
}
