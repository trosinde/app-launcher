using System.Diagnostics;
using AppStart.Core;

namespace AppStart.Service.Installation;

/// <summary>What the Velopack hooks need from the system (sc.exe, event log, processes); faked in unit tests.</summary>
internal interface IHookSystem
{
    /// <summary>Member of the local Administrators with an elevated token, or LocalSystem.</summary>
    bool IsAdministrator { get; }

    /// <summary>Runs %SystemRoot%\System32\sc.exe; returns its exit code.</summary>
    int Sc(string arguments);

    /// <summary>The service exists and is running or in a pending state.</summary>
    bool ServiceIsActive();

    void EnsureEventSource();

    void WriteEvent(int id, EventLogEntryType type, string text);

    /// <summary>
    /// Starts AppStart.Setup.exe next to this EXE and waits at most <paramref name="wait"/>. With
    /// <paramref name="killOnTimeout"/> false the process keeps running after the wait. False when the EXE is missing,
    /// could not be started, timed out or ended with an exit code other than 0.
    /// </summary>
    bool RunSetup(string arguments, TimeSpan wait, bool killOnTimeout);

    void Sleep(TimeSpan duration);

    /// <summary>Deletes %LocalAppData%\velopack\velopack_AppStart.log of this process and the folder if empty (best effort).</summary>
    void DeleteOwnVelopackLog();
}

/// <summary>
/// The Velopack hooks of AppStart.Service.exe (complete-uninstall design D2, add-appstart-service D5). By the MSI
/// post-processing (design D1) the hooks run as LocalSystem and the uninstall hook only on a real uninstallation,
/// never while an update replaces the old version. No user interface. Velopack limits: install 30 s, uninstall 60 s.
/// </summary>
internal sealed class InstallerHooks(IHookSystem system)
{
    public const string DisplayName = "AppStart";
    public const string Description = "Starts approved applications for operators with admin rights (AppStart).";

    /// <summary>Waits of the install hook: 8 + 8 + 10 s plus the sc.exe calls stay below Velopack's 30 s.</summary>
    internal static readonly TimeSpan StopWaitOnInstall = TimeSpan.FromSeconds(8);
    internal static readonly TimeSpan StartMenuWait = TimeSpan.FromSeconds(8);
    internal static readonly TimeSpan VerifyWait = TimeSpan.FromSeconds(10);

    /// <summary>Waits of the uninstall hook: 10 + 45 s stay below Velopack's 60 s.</summary>
    internal static readonly TimeSpan StopWaitOnUninstall = TimeSpan.FromSeconds(10);
    internal static readonly TimeSpan RemoveWait = TimeSpan.FromSeconds(45);

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>Only "--veloapp-*" invocations are hooks; the service and the desktop helper skip Velopack (no log file).</summary>
    public static bool IsHookInvocation(string[] args) =>
        args.Length > 0 && args[0].StartsWith("--veloapp-", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Install hook, also on an MSI update (Velopack 1.2 runs the install hook of the new version): stop a still running
    /// old service, create or re-point the service, start it, Start menu entries, automatic verification (task 9.3).
    /// </summary>
    public void Installed(string serviceExePath)
    {
        // Normally the Restart Manager has already stopped it (silent installation); with a full UI it may still run.
        StopAndWait(StopWaitOnInstall);

        var bin = $"\"{serviceExePath}\"";
        var exists = system.Sc($"query {AppStartConstants.ServiceName}") == 0;
        system.Sc(exists
            ? $"config {AppStartConstants.ServiceName} binPath= \"{Escape(bin)}\" start= auto obj= LocalSystem"
            : $"create {AppStartConstants.ServiceName} binPath= \"{Escape(bin)}\" start= auto obj= LocalSystem DisplayName= \"{DisplayName}\"");
        system.Sc($"description {AppStartConstants.ServiceName} \"{Description}\"");
        system.Sc($"failure {AppStartConstants.ServiceName} reset= 86400 actions= restart/5000/restart/5000/restart/30000");
        system.EnsureEventSource();
        system.Sc($"start {AppStartConstants.ServiceName}");

        system.RunSetup("startmenu --create", StartMenuWait, killOnTimeout: true);

        // The report is written by verify itself; it may keep running after the hook ends rather than be killed.
        system.RunSetup("verify", VerifyWait, killOnTimeout: false);
    }

    /// <summary>
    /// Uninstall hook (real uninstallation only): stop and delete the service, then AppStart.Setup.exe removes the setup
    /// and all data (complete-uninstall D3). Without admin rights nothing is changed (event 1500).
    /// </summary>
    public void Uninstalling()
    {
        if (!system.IsAdministrator)
        {
            system.WriteEvent(EventIds.UninstallWithoutAdminRights.Id, EventLogEntryType.Warning, UninstallWithoutAdminRightsText);
            return;
        }

        StopAndWait(StopWaitOnUninstall);
        system.Sc($"delete {AppStartConstants.ServiceName}");

        system.RunSetup("uninstall --from-installer", RemoveWait, killOnTimeout: true);
        system.DeleteOwnVelopackLog();
    }

    /// <summary>Before an update through Update.exe (not used by the MSI): the files of "current" are replaced.</summary>
    public void BeforeUpdate() => StopAndWait(StopWaitOnUninstall);

    internal const string UninstallWithoutAdminRightsText =
        "The uninstall hook of AppStart ran without administrator rights. Nothing was removed. Uninstall AppStart as an administrator (Settings → Apps or msiexec /x).";

    private void StopAndWait(TimeSpan timeout)
    {
        if (!system.ServiceIsActive())
        {
            return;
        }

        system.Sc($"stop {AppStartConstants.ServiceName}");
        for (var waited = TimeSpan.Zero; waited < timeout; waited += PollInterval)
        {
            if (!system.ServiceIsActive())
            {
                return;
            }

            system.Sleep(PollInterval);
        }
    }

    private static string Escape(string quoted) => quoted.Replace("\"", "\\\"", StringComparison.Ordinal);
}
