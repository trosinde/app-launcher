using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace AppStart.Probes;

/// <summary>Real file system (System.IO).</summary>
public sealed class SystemFileSystem : IProbeFileSystem
{
    public IReadOnlyList<string> ListDirectory(string path) => Directory.GetFileSystemEntries(path);

    public bool FileExists(string path) => File.Exists(path);

    public string ReadAllText(string path) => File.ReadAllText(path);

    public void WriteAllText(string path, string content) => File.WriteAllText(path, content);

    public void DeleteFile(string path) => File.Delete(path);

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);
}

/// <summary>Real registry, HKLM 64-bit view.</summary>
public sealed class SystemRegistry : IProbeRegistry
{
    public IReadOnlyList<string>? GetValueNames(string subKey)
    {
        using var key = Hklm().OpenSubKey(subKey, writable: false);
        return key?.GetValueNames();
    }

    public bool SetValue(string subKey, string name, string value)
    {
        using var key = Hklm().OpenSubKey(subKey, writable: true);
        if (key is null)
        {
            return false;
        }

        key.SetValue(name, value, RegistryValueKind.String);
        return true;
    }

    public string? GetValue(string subKey, string name)
    {
        using var key = Hklm().OpenSubKey(subKey, writable: false);
        return key?.GetValue(name) as string;
    }

    public void DeleteValue(string subKey, string name)
    {
        using var key = Hklm().OpenSubKey(subKey, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    private static RegistryKey Hklm() => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
}

/// <summary>Real process start: no shell execute, no window, waits with timeout and kills the process tree on timeout.</summary>
public sealed class SystemProcessStarter : IProcessStarter
{
    public ProcessRunResult Run(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout)
    {
        var info = new ProcessStartInfo(fileName) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        Process process;
        try
        {
            process = Process.Start(info)!;
        }
        catch (Win32Exception ex)
        {
            return new ProcessRunResult { Started = false, NativeErrorCode = ex.NativeErrorCode, Error = ex.Message };
        }

        using (process)
        {
            var id = process.Id;
            if (process.WaitForExit(timeout))
            {
                return new ProcessRunResult { Started = true, ProcessId = id, ExitCode = process.ExitCode };
            }

            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                // ended in the meantime
            }

            return new ProcessRunResult { Started = true, ProcessId = id, TimedOut = true };
        }
    }
}

/// <summary>Identity of the current process from its token, plus parent process (NtQueryInformationProcess).</summary>
public sealed partial class SystemIdentityProvider : IIdentityProvider
{
    private const string AdministratorsSid = "S-1-5-32-544";

    public ProcessIdentity Current()
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var self = Process.GetCurrentProcess();
        var parentId = ParentProcessId(self.Handle);
        return new ProcessIdentity
        {
            Account = identity.Name,
            Sid = identity.User?.Value ?? string.Empty,
            AdministratorsInToken = new WindowsPrincipal(identity).IsInRole(new SecurityIdentifier(AdministratorsSid)),
            TokenElevated = IsElevated(identity.Token),
            ProcessId = Environment.ProcessId,
            SessionId = self.SessionId,
            Executable = Environment.ProcessPath,
            ParentProcessId = parentId,
            ParentProcessName = parentId is { } p ? ProcessName(p) : null,
        };
    }

    private static string? ProcessName(int processId)
    {
        try
        {
            using var parent = Process.GetProcessById(processId);
            return parent.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return null; // parent has ended
        }
    }

    private static int? ParentProcessId(IntPtr process)
    {
        var info = default(ProcessBasicInformation);
        var status = NtQueryInformationProcess(process, 0, ref info, Marshal.SizeOf<ProcessBasicInformation>(), out _);
        return status == 0 ? (int)info.InheritedFromUniqueProcessId : null;
    }

    private static bool IsElevated(IntPtr token)
    {
        // TOKEN_INFORMATION_CLASS.TokenElevation = 20; TOKEN_ELEVATION is one DWORD.
        return GetTokenInformation(token, 20, out var elevated, sizeof(int), out _) && elevated != 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessBasicInformation
    {
        public IntPtr ExitStatus;
        public IntPtr PebBaseAddress;
        public IntPtr AffinityMask;
        public IntPtr BasePriority;
        public IntPtr UniqueProcessId;
        public IntPtr InheritedFromUniqueProcessId;
    }

    [LibraryImport("ntdll.dll")]
    private static partial int NtQueryInformationProcess(IntPtr processHandle, int processInformationClass, ref ProcessBasicInformation processInformation, int processInformationLength, out int returnLength);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetTokenInformation(IntPtr tokenHandle, int tokenInformationClass, out int tokenInformation, int tokenInformationLength, out int returnLength);
}
