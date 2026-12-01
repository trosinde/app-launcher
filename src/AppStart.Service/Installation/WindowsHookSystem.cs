using System.Diagnostics;
using System.Security.Principal;
using AppStart.Core;

namespace AppStart.Service.Installation;

/// <summary>The real <see cref="IHookSystem"/>: sc.exe, Windows event log, AppStart.Setup.exe next to this EXE.</summary>
internal sealed class WindowsHookSystem : IHookSystem
{
    public bool IsAdministrator
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return identity.User?.IsWellKnown(WellKnownSidType.LocalSystemSid) == true
                   || new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public int Sc(string arguments)
    {
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            UseShellExecute = false,
        })!;
        p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode;
    }

    public bool ServiceIsActive()
    {
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), $"query {AppStartConstants.ServiceName}")
        {
            RedirectStandardOutput = true,
            CreateNoWindow = true,
            UseShellExecute = false,
        })!;
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode == 0
               && (output.Contains("RUNNING", StringComparison.Ordinal) || output.Contains("PENDING", StringComparison.Ordinal));
    }

    public void EnsureEventSource()
    {
        if (!EventLog.SourceExists(AppStartConstants.EventSource))
        {
            EventLog.CreateEventSource(AppStartConstants.EventSource, "Application");
        }
    }

    public void WriteEvent(int id, EventLogEntryType type, string text)
    {
        try
        {
            // Only an existing source: WriteEntry would otherwise try to create it (needs admin rights).
            if (EventLog.SourceExists(AppStartConstants.EventSource))
            {
                EventLog.WriteEntry(AppStartConstants.EventSource, text, type, id);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or System.Security.SecurityException or ArgumentException)
        {
            // Without rights to the event log the hook still must not fail the installation.
        }
    }

    public bool RunSetup(string arguments, TimeSpan wait, bool killOnTimeout)
    {
        // Same program folder as this EXE (C:\Program Files\AppStart\current), never a user-writable path.
        var setup = Path.Combine(AppContext.BaseDirectory, "AppStart.Setup.exe");
        if (!File.Exists(setup))
        {
            return false;
        }

        try
        {
            using var p = Process.Start(new ProcessStartInfo(setup, arguments) { CreateNoWindow = true, UseShellExecute = false });
            if (p is null)
            {
                return false;
            }

            if (p.WaitForExit(wait))
            {
                return p.ExitCode == 0;
            }

            if (killOnTimeout)
            {
                p.Kill();
            }

            return false;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // e.g. 740: elevation required
        }
    }

    public void Sleep(TimeSpan duration) => Thread.Sleep(duration);

    public void DeleteOwnVelopackLog()
    {
        // Velopack's file logger opened the file with FileShare.Delete, so it can be deleted while this process runs.
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "velopack");
            File.Delete(Path.Combine(folder, $"velopack_{AppStartConstants.PackageId}.log"));
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort; AppStart.Setup sweeps the profiles as well.
        }
    }
}
