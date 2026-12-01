using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.RestartManager;

namespace AppStart.Setup.Engine.Accounts;

/// <summary>
/// Why a user profile cannot be deleted (complete-uninstall task 4.7): the programs that hold files in the profile
/// folder (Restart Manager) and whether the account's registry (HKEY_USERS\&lt;SID&gt;) is still loaded. Best effort:
/// never throws, the result only extends the error message.
/// </summary>
internal static class ProfileLocks
{
    private const string ProfileListKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";

    // Enough for a fresh profile; Restart Manager accepts many files, but walking a large profile takes time.
    private const int MaxFiles = 2000;

    /// <summary>What holds a profile: programs with open files in it, and whether its registry is loaded.</summary>
    internal sealed record Locks(IReadOnlyList<(string Name, int Id)> Holders, bool HiveLoaded);

    public static string Describe(SecurityIdentifier sid) => Format(Inspect(sid));

    internal static string Format(Locks locks) => Format(locks.Holders, locks.HiveLoaded);

    /// <summary>
    /// Only Windows holds the profile (task 4.8): its registry is loaded and the only holders are the System process
    /// (PID 4, hive files) and the Registry process. A Windows service keeps keys of the hive open; nothing to close.
    /// </summary>
    internal static bool HeldOnlyByWindows(Locks locks) =>
        locks.HiveLoaded && locks.Holders.Count > 0 && locks.Holders.All(h => h.Id == 4 || h.Name == "Registry");

    public static Locks Inspect(SecurityIdentifier sid)
    {
        bool hiveLoaded;
        try
        {
            using var hive = Registry.Users.OpenSubKey(sid.Value);
            hiveLoaded = hive is not null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            hiveLoaded = true; // exists but not readable
        }

        IReadOnlyList<(string Name, int Id)> holders;
        try
        {
            var folder = ProfileFolder(sid);
            holders = folder is null ? [] : Holders(Files(folder));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            holders = [];
        }

        return new Locks(holders, hiveLoaded);
    }

    internal static string Format(IReadOnlyList<(string Name, int Id)> holders, bool hiveLoaded) =>
        $"Files in the profile held by: {(holders.Count == 0 ? "no program found" : string.Join(", ", holders.Select(h => $"{h.Name} (PID {h.Id})")))}; registry of the account loaded: {(hiveLoaded ? "yes" : "no")}.";

    private static string? ProfileFolder(SecurityIdentifier sid)
    {
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var entry = hklm.OpenSubKey($@"{ProfileListKey}\{sid.Value}");
        return entry?.GetValue("ProfileImagePath") is string path ? Environment.ExpandEnvironmentVariables(path) : null;
    }

    private static List<string> Files(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        return Directory.EnumerateFiles(folder, "*", options).Take(MaxFiles).ToList();
    }

    internal static unsafe List<(string Name, int Id)> Holders(List<string> files)
    {
        var result = new List<(string Name, int Id)>();
        if (files.Count == 0)
        {
            return result;
        }

        Span<char> key = stackalloc char[(int)PInvoke.CCH_RM_SESSION_KEY + 1];
        if (PInvoke.RmStartSession(out var session, key) != WIN32_ERROR.ERROR_SUCCESS)
        {
            return result;
        }

        try
        {
            if (PInvoke.RmRegisterResources(session, files.ToArray(), [], []) != WIN32_ERROR.ERROR_SUCCESS)
            {
                return result;
            }

            uint count = 0;
            var error = PInvoke.RmGetList(session, out var needed, ref count, [], out _);
            if (error != WIN32_ERROR.ERROR_MORE_DATA || needed == 0)
            {
                return result;
            }

            var infos = new RM_PROCESS_INFO[needed];
            count = needed;
            if (PInvoke.RmGetList(session, out _, ref count, infos, out _) != WIN32_ERROR.ERROR_SUCCESS)
            {
                return result;
            }

            foreach (var info in infos.Take((int)count))
            {
                var id = (int)info.Process.dwProcessId;
                result.Add((NameOf(id), id));
            }
        }
        finally
        {
            PInvoke.RmEndSession(session);
        }

        return result;
    }

    private static string NameOf(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return "ended";
        }
    }
}
