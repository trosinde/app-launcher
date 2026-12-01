using System.Security.Principal;

namespace AppStart.Setup.Engine.Removal;

/// <summary>
/// System operations of the complete uninstallation (complete-uninstall design D3/D4) that are not part of the
/// accounts, protection or shortcut services. Faked in unit tests; the real one is <see cref="UninstallCleanup"/>.
/// </summary>
public interface IUninstallCleanup
{
    /// <summary>Terminates every process whose token user is <paramref name="account"/>; returns how many.</summary>
    int StopProcessesOf(SecurityIdentifier account);

    /// <summary>Signs out every session of <paramref name="account"/> and waits for it; returns how many (complete-uninstall 4.5).</summary>
    int SignOutSessionsOf(SecurityIdentifier account);

    /// <summary>Stops the service AppStart (bounded wait) and deletes it. No-op when it does not exist.</summary>
    void StopAndDeleteService();

    /// <summary>Deletes the Start menu folder "AppStart" (public Start menu).</summary>
    void DeleteStartMenuFolder();

    /// <summary>Velopack log files, temp and fallback folders in all profiles, stale uninstall entry. Best effort.</summary>
    void RemoveVelopackLeftovers();

    /// <summary>Deletes the event source "AppStart" (log Application).</summary>
    void DeleteEventSource();

    /// <summary>Product code of the installed AppStart MSI, or null when none is registered.</summary>
    string? FindInstalledProductCode();

    /// <summary>Starts msiexec /x for the product without waiting (the program folder is removed while this EXE ends).</summary>
    void StartProductRemoval(string productCode);
}

/// <summary>Nothing to do (unit tests of the other engine functions; the composition root passes the real one).</summary>
public sealed class NoUninstallCleanup : IUninstallCleanup
{
    public int StopProcessesOf(SecurityIdentifier account) => 0;
    public int SignOutSessionsOf(SecurityIdentifier account) => 0;
    public void StopAndDeleteService() { }
    public void DeleteStartMenuFolder() { }
    public void RemoveVelopackLeftovers() { }
    public void DeleteEventSource() { }
    public string? FindInstalledProductCode() => null;
    public void StartProductRemoval(string productCode) { }
}
