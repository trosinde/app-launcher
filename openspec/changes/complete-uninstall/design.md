## Context
add-appstart-service D5 limits the Velopack hooks to the service because the uninstall hook of Velopack 1.2.161 also runs when the old product is removed during a major upgrade (spike-results 1.3, point 5). Everything else is removed by `AppStart.Setup.exe uninstall`, which the technician has to run before `msiexec /x`. The manual (chapter 08) describes this two-step procedure and keeps reports, logs, the `appstart-app` profile and the event source.

Facts from the Velopack sources (tags 1.2.161 and 1.3.39-g8d2844f, `src/vpk/Velopack.Packaging.Windows/Msi/Templates/MsiTemplate.hbs`, `src/wix-dll/src/lib.rs`):

| | 1.2.161 (stable, used today) | 1.3.39-g8d2844f (prerelease, 17 Oct 2026) |
|---|---|---|
| `UninstallHookDeferred` condition | `(REMOVE="ALL")`, also during a major upgrade | `(REMOVE="ALL") AND NOT UPGRADINGPRODUCTCODE` |
| Hook on upgrade | new product: `--veloapp-install` (30 s) | new product: `--veloapp-updated` (15 s) |
| Hooks | deferred, `Impersonate="yes"`, result ignored; install 30 s, uninstall 60 s | same |
| `CleanupDeferred` (SYSTEM) | `remove_dir_all(INSTALLFOLDER)`, `%LOCALAPPDATA%\<id>` and `%TEMP%\velopack_<id>` of SYSTEM | on upgrade only `current\` and `*.nupkg`; on uninstall force-stops processes in the install folder, removes it and `HKLM\...\Uninstall\MSI:<id>` |
| MSI authoring | fixed template, no user custom actions | same; `vpk` accepts no own template or WiX fragments |
| NuGet | stable | only prerelease; no stable 1.3.x exists on nuget.org (checked 27 Nov 2026) |

The C# library writes `%LocalAppData%\velopack\velopack_<packId>.log` of the process user on every `VelopackApp.Run()` (FileVelopackLogger, opened with `FileShare.Delete`). The MSI registers two uninstall entries: the hidden product `{ProductCode}` (`ARPSYSTEMCOMPONENT=1`) and the visible `MSI:AppStart` with `UninstallString = msiexec.exe /x [ProductCode]`. Settings → Apps runs that string from a non-elevated process; Windows Installer elevates the server through UAC, but impersonated deferred custom actions then run with the **filtered** token of the user (Windows Installer and UAC, "NoImpersonate bit"): no admin rights. The same happens for `msiexec /x` or a double-clicked MSI from a non-elevated prompt. Today this means the uninstall hook cannot even delete the service in these cases.

Silent installations (`/qn`) always shut down processes and services that hold files in use through the Restart Manager (Windows Installer documentation "Using Windows Installer with Restart Manager"); with full UI the MsiRMFilesInUse dialog asks.

## Goals / Non-Goals
Goals:
- One action removes everything AppStart created, from every entry point (Settings → Apps, `msiexec /x` as admin, as SYSTEM or non-elevated with UAC, `AppStart.Setup.exe uninstall`).
- An MSI update keeps the setup exactly as today.
- Nothing is lost that is needed to restore the original state when a step fails.

Non-Goals:
- Uninstall without Windows Installer (deleting Program Files by hand).
- Removing what an administrator added by hand outside AppStart (e.g. domain users stay; only their membership disappears with the group).
- Event log entries already written (Windows keeps them in the Application log; without the source the viewer shows them without message text).

## Decisions

### D1 Stay on Velopack 1.2.161, post-process the MSI
`build/Set-MsiHookPolicy.ps1` changes two tables of the MSI that `vpk pack` produced, before signing is verified:
1. `InstallExecuteSequence`: condition of `SetUninstallHookData` and `UninstallHookDeferred` becomes `(REMOVE="ALL") AND NOT UPGRADINGPRODUCTCODE`. During `RemoveExistingProducts` Windows Installer sets `UPGRADINGPRODUCTCODE` in the session of the product being removed, so the hook runs only on a real uninstallation.
2. `CustomAction`: `InstallHookDeferred` and `UninstallHookDeferred` get `msidbCustomActionTypeNoImpersonate` (0x800). Both hooks then run as LocalSystem, independent of how the client was started.

The script is idempotent, verifies the result (build fails otherwise), and also runs in `-Verify` mode against any MSI (E2E). With a certificate the MSI is signed again with the same parameters (`signtool sign /sha1 ...`); the existing signature check of Build-Release then covers the final file. The bootstrapper embeds the patched MSI (it is built afterwards).

Alternatives:
- **Velopack 1.3.39-g8d2844f** (has condition 1 upstream). Rejected for now: prerelease only; the hooks still impersonate (condition 2 would still be needed, i.e. the same post-processing); on upgrade the new product runs `--veloapp-updated` with only 15 s. When a stable 1.3 is released, switching is a version bump: Set-MsiHookPolicy finds condition 1 already present and only adds 0x800.
- **Detect the upgrade inside the 1.2.161 hook** (msiexec command lines, `Installer\InProgress`, cached packages): no documented, reliable signal; rejected.
- **Redirect the ARP `UninstallString` to an elevated `AppStart.Setup.exe`**: solves only Settings → Apps, not `msiexec /x` from a normal prompt or a double-clicked MSI, and rewrites an MSI-owned value at runtime; rejected in favour of 2.
- **Cleanup through the running service (SYSTEM) on request of the non-elevated hook**: the service cannot tell a real uninstallation from an operator who starts `AppStart.Service.exe --veloapp-uninstall` by hand; rejected (security before convenience).
- **Own WiX MSI instead of vpk**: second packaging tool, much more work; rejected (as in add-appstart-service D6).

### D2 Hooks (AppStart.Service.exe)
`InstallerHooks` with an injectable `IHookSystem` (sc.exe, event log, processes) so the sequence is unit-tested:
- Install (`--veloapp-install`, 30 s; also after an upgrade with 1.2.161): if the service is running (upgrade without Restart Manager), stop it and wait (max. 8 s); create or re-point the service, description, recovery; event source; start; `AppStart.Setup.exe startmenu --create` (wait max. 8 s); `AppStart.Setup.exe verify` (wait max. 10 s, then leave it running instead of killing it, so the report is still written).
- Uninstall (`--veloapp-uninstall`, 60 s, only real uninstallation by D1): check admin rights (SYSTEM by D1). Without them: event 1500 (warning), change nothing, end. Otherwise stop the service (max. 10 s) and delete it, then `AppStart.Setup.exe uninstall --from-installer` (wait max. 45 s), then delete its own Velopack log file and folder if empty.
- Before update via Update.exe (`--veloapp-obsolete`): stop service (unchanged; not used by the MSI).
- `VelopackApp.Build()...Run()` only when the first argument starts with `--veloapp-`; the service itself and the desktop helper no longer create the Velopack log in the SYSTEM profile.

### D3 Complete removal (AppStart.Setup)
`SetupEngine.Uninstall()` (used by `--from-installer`) in this order, each step as a result line:
1. Close applications: terminate every process whose token user is `appstart-app` (otherwise its profile stays loaded and cannot be deleted). If setup created `appstart-user` (setup-state.json), the same for its processes, and its sessions are signed out (WTSLogoffSession, waiting for the logoff), because it is deleted in step 3 too. Accounts setup did not create (e.g. domain users in the group) stay untouched. (Revised 01.12.2026: release run v0.6.0 failed to delete the profile of `appstart-user`, error 32, while processes started by the e2e script as the operator were still running.)
2. Restore: for every app ACLs of data folder and registry key, own shortcuts deleted, original shortcuts back (also leftovers of apps no longer in apps.json), remaining own shortcuts deleted.
3. Accounts: `appstart-user` (only if setup created it), group "AppStart Users" (with its user rights), `appstart-app` (user rights, profile, account). Profile deletion (`DeleteProfile`: folder and ProfileList) is retried for up to 30 s (revised 01.12.2026, was 10 s: the profile service unloads a hive only some seconds after a logoff) before the account is deleted; if it still fails the account stays so that a second run finds it. The failure names the programs that hold files in the profile folder (Restart Manager, `RmGetList`) and whether `HKEY_USERS\<SID>` is still loaded (revised 01.12.2026, task 4.7), so the technician can close them. Exception (task 4.8): if the only holders are the System and Registry processes, Windows itself keeps the hive loaded. Found on the test VM with `NtQueryOpenSubKeysEx`: a service in the DcomLaunch group (BrokerInfrastructure) keeps `HKEY_USERS\<SID>\System\GameConfigStore` open after programs of a user started without an interactive logon (e.g. "Run as different user"); the hive stayed loaded for more than 40 minutes, also after the account was deleted. No AppStart code can close it. Then the account is deleted anyway, and a one-time startup task `AppStart profile cleanup <SID>` (SYSTEM, ONSTART, created from an XML file under %SystemRoot%\Temp) removes the profile at the next restart via `Win32_UserProfile` and then deletes itself. The result line stays successful with the note. The task is the only trace of AppStart until that restart.
4. Only if 2 and 3 succeeded: delete `C:\ProgramData\AppStart` entirely (apps.json, setup-state.json, Reports, Logs, ShortcutBackup, Installer, Learn, learn.json). Otherwise save the remaining state (what still needs restoring) and keep the folder; result line names the folder.
5. Start menu folder "AppStart".
6. Velopack leftovers (best effort, no result line): `velopack_AppStart.log` in `AppData\Local\velopack` of every profile under `C:\Users` and of the SYSTEM profile (folder removed if empty), `AppData\Local\Temp\velopack_AppStart`, `AppData\Local\AppStart` if it holds only Velopack's `packages` folder, and `HKLM\...\Uninstall\AppStart` if its `InstallLocation` is AppStart's program folder.
7. Only if everything succeeded: delete the event source "AppStart". Otherwise write event 1501 (error) with the failed steps and keep the source, so the event stays readable.

The engine gets these system operations through `IUninstallCleanup` (fake in unit tests).

### D4 `AppStart.Setup.exe uninstall` (command line)
`uninstall` = complete removal, same result as Settings → Apps:
1. stop and delete the service (prevents the service from re-creating the event source by logging),
2. `SetupEngine.Uninstall()` as in D3 (result lines),
3. if all steps succeeded and the product is registered (hidden uninstall entry `{ProductCode}` with DisplayName and Publisher "AppStart", `WindowsInstaller=1`): start `%SystemRoot%\System32\msiexec.exe /x {ProductCode} /qn` with the working directory `%SystemRoot%\System32` and end (revised 01.12.2026: msiexec inherited the caller's working directory, e.g. `C:\Program Files\AppStart\current`, which then could not be deleted); the MSI's uninstall hook runs D3 again (no-op). AppStart.Setup cannot wait: its own files are in the program folder that Windows Installer removes.
If a step failed the program stays installed so the command can be repeated (exit code 1).

`uninstall --from-installer` (hidden, for the hook) = step 2 only.

### D5 Event IDs
| ID | Level | Written by | Text |
|---|---|---|---|
| 1500 | Warning | uninstall hook | The uninstall hook ran without administrator rights; nothing removed |
| 1501 | Error | AppStart.Setup (uninstall) | AppStart could not be removed completely: <steps>. <folder> was kept |

## Risks / Trade-offs
- [Post-processing a vendor MSI] → only a condition and a type bit; verified by the build and by the E2E MSI check on every package; repeat the install tests on every Velopack update (as before).
- [Hooks as SYSTEM instead of the installing admin] → the verification report after installation names SYSTEM as technician (as already for software distribution); Velopack's hook log moves to the SYSTEM profile (removed by D3.6).
- [Upgrade from a package built before this change] → the old package's hook still runs once during the upgrade (old code: deletes only the service and the Start menu entries); the new install hook recreates both. Setup is kept.
- [Full-UI uninstall with the service running] → Windows Installer may show "Files in use" and offer to close AppStart; closing is correct. Silent uninstall closes it automatically.
- [`DeleteProfile` while the hive is still loaded] → step 1 closes the applications; retry for 10 s; otherwise failure line, event 1501, account and data kept for a second attempt.
- [Restoration fails during `msiexec /x`] → Windows Installer ignores the hook result and removes the program anyway. Data needed for a retry stays in `C:\ProgramData\AppStart`; event 1501 says to install AppStart again and uninstall it.
- [Non-elevated client and Settings → Apps not automatable with UAC prompts] → E2E runs the non-elevated client with UAC set to elevate without prompting for the duration of that case; the real Settings → Apps path is manual test M10.
