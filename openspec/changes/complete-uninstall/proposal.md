## Why
Uninstalling AppStart takes two steps in a fixed order today (`AppStart.Setup.exe uninstall`, then the MSI) and still leaves residue: `C:\ProgramData\AppStart` (reports, logs, shortcut backups), the profile `C:\Users\appstart-app`, the event source "AppStart" and Velopack log files. Whoever uninstalls only via "Settings → Apps → Installed apps → AppStart → Uninstall" or `msiexec /x` keeps the accounts, the group, the deny-logon entries, the locked data folders and registry keys and the replaced shortcuts. Operators then can no longer start their applications through the original shortcuts.

Two technical facts make the one-step uninstall impossible today (add-appstart-service, spike-results 1.3 and design D5):
1. Velopack 1.2.161 runs the uninstall hook also when the old product is removed during a major upgrade, so the hook must not touch the setup.
2. The Velopack hooks are deferred custom actions that impersonate the user. When the uninstallation starts from a non-elevated client (Settings → Apps, `msiexec /x` from a normal prompt), they run with the user's filtered token, without admin rights.

## What Changes
- **BREAKING (behaviour):** one action removes AppStart completely: Settings → Apps → Uninstall, `msiexec /x` (as admin, as SYSTEM or from a non-elevated prompt with UAC) or `AppStart.Setup.exe uninstall`. Removed: original shortcuts restored, permissions of data folders and registry keys restored, `appstart-app`, `appstart-user` (if setup created it), group "AppStart Users", deny-logon entries, the user profiles of the deleted accounts (folder and ProfileList entry), `C:\ProgramData\AppStart` entirely, the event source "AppStart", the Start menu folder "AppStart", the service, `C:\Program Files\AppStart`, the uninstall entries and the Velopack log files. Applications still running as `appstart-app` are closed.
- An MSI update keeps the setup exactly as today ("Update keeps the setup").
- Build: the MSI produced by vpk is post-processed: the uninstall hook runs only on a real uninstallation (`NOT UPGRADINGPRODUCTCODE`), and install and uninstall hook run as LocalSystem (no impersonation). The build fails if the MSI does not have this form. Velopack stays on the stable 1.2.161 (see design D1).
- `AppStart.Setup.exe uninstall` becomes the complete removal (also uninstalls the program), consistent with Settings → Apps. Hidden option `--from-installer` for the uninstall hook.
- If restoring fails, nothing that a second attempt needs is deleted (`setup-state.json`, shortcut backups); event 1501 names the cause. An uninstall hook without admin rights changes nothing and writes event 1500.
- The service runs Velopack's startup code only for hook invocations (no Velopack log in the SYSTEM profile during normal operation).
- Manual: chapter 08 describes the one-step uninstallation and the failure case, chapter 07 the result lines and events 1500/1501, chapter 09 `uninstall` and `--from-installer` (task 6.1; the completeness tests require it).
- E2E: residue check (system snapshot before installation vs. after uninstallation), new suite `Uninstall` (msiexec /x as admin, as SYSTEM, non-elevated client, CLI, operator runs the hook by hand), MSI table checks, updated install/operations/setup suites.

## Out of scope
- Velopack 1.3.x: no stable release yet (only 1.3.39-g8d2844f, prerelease). Switch when a stable 1.3 exists; the build check then passes without patching.

## Impact
- Affected: AppStart.Service (hooks), AppStart.Setup (engine uninstall, command line, accounts), build/Build-Release.ps1 (+ build/Set-MsiHookPolicy.ps1), tests/e2e, manual chapters 06, 07, 08 and 09.
- Specs: installation (MODIFIED "Installer hooks without user interface", ADDED "Complete uninstallation in one step", "What the uninstallation removes", "Failed uninstallation keeps what a second attempt needs").
- Order: archive after add-appstart-service (the modified requirement comes from there).
