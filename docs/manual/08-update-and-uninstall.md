# Update and uninstall

## Updating AppStart

AppStart never updates itself. The service technician installs updates with the new release.

**Interactive:** Start the new `AppStart-Setup.exe` and confirm the UAC prompt. The installer updates the MSI and then opens the wizard with the existing configuration. Click "Next" twice without changing anything; the verification runs at the end. If the same or a newer version is already installed, it reports "AppStart is already installed" and only opens the wizard.

**Silent:**

```text
msiexec /i AppStart-<new version>.msi /qn /l*v C:\Windows\Temp\AppStart-update.log
"C:\Program Files\AppStart\current\AppStart.Setup.exe" verify
```

Or `AppStart-Setup.exe /quiet` (exit code as for `msiexec`).

What happens during the update:

1. Windows Installer detects the older version and replaces it (major upgrade).
2. The `AppStart` service is stopped and deleted, and the AppStart Start menu entries are removed.
3. The new program files are installed to `C:\Program Files\AppStart\current`.
4. The service is registered again (automatic, LocalSystem, restart after a crash) and started, and the Start menu entries are created again.
5. The setup is verified automatically; the report is saved under `C:\ProgramData\AppStart\Reports`.

**Unchanged:** `apps.json` with all approvals, the accounts `appstart-app` and `appstart-user`, the group `AppStart Users` with its members, the shortcuts of the applications, the permissions on data folders and registry keys, and the verification reports.

During the update (a few seconds) operators cannot start applications ("Launch service not reachable"). Running applications stay open.

After the update: look at the verification report ("AppStart – Verify setup"); the result must be "No deviation".

## Updating an application

See [Managing applications](04-managing-applications.md): with check type "SHA-256" always, with "Signature" only after a certificate change, run `AppStart.Setup.exe rehash --app <AppId>`, then verify. Updates of the application can overwrite shortcuts and permissions; `verify` shows this.

## Uninstalling

One action removes AppStart completely, including the setup. Choose one of these ways; all lead to the same result:

- "Settings" → "Apps" → "Installed apps" → "AppStart" → "Uninstall" and confirm the UAC prompt.
- Silently, e.g. through software distribution (as administrator or as SYSTEM): `msiexec /x AppStart-<Version>.msi /qn`
- Command prompt "Run as administrator": `"C:\Program Files\AppStart\current\AppStart.Setup.exe" uninstall`

> **Note:** Back up the verification reports in `C:\ProgramData\AppStart\Reports` first if you need them. The uninstallation deletes them together with all other data.

What the uninstallation does, in this order:

| What | State afterwards |
|---|---|
| Applications | Applications still running as `appstart-app` are closed. If the setup created `appstart-user`, its sessions are signed out and its programs ended, because the account is deleted. Tell operators beforehand. |
| Shortcuts | AppStart shortcuts deleted; original shortcuts that pointed directly to the EXE restored at their old location |
| Data folders and registry keys | Permissions as before the approval (owner and access control list of the folder or key; entries below inherit again) |
| Accounts and group | `appstart-app` and `AppStart Users` deleted with their user rights entries and profiles (folder under `C:\Users` and profile entry). `appstart-user` only if the setup created it. Added domain users stay untouched (only their group membership goes away with the group). |
| `C:\ProgramData\AppStart` | deleted entirely: configuration, verification reports, logs, shortcut backups |
| Start menu, Event Log | Start menu folder "AppStart" and the event source "AppStart" removed |
| Program | Service stopped and deleted, `C:\Program Files\AppStart` and the entry under "Installed apps" removed, also the log files of the installer framework |

An update of AppStart (a newer MSI over an installed one) does none of this: the setup stays as it is.

**Output of `AppStart.Setup.exe uninstall`**, one line per step (the line for `appstart-user` only if the setup created the account):

```text
✓ Service AppStart stopped and deleted
✓ Applications running as appstart-app closed
✓ Sessions and programs of appstart-user ended
✓ Shortcuts restored, data folders and registry keys reset
✓ Accounts, group, their user rights and profiles removed
✓ C:\ProgramData\AppStart removed (configuration, verification reports, logs, shortcut backups)
✓ Start menu folder AppStart removed
✓ Event source AppStart removed
✓ Windows Installer is removing the program (C:\Program Files\AppStart) in the background
```

The command does not wait for the last step: Windows Installer removes the program folder in which `AppStart.Setup.exe` itself lies. If AppStart is not registered as an installed program, the last line reads "AppStart is not registered as an installed program; nothing else to uninstall".

**If a step fails** (for example a permission cannot be restored, or the profile of `appstart-app` is still in use), AppStart keeps what a second attempt needs:

- The line for the data reads "C:\ProgramData\AppStart kept: the setup could not be restored completely. Fix the cause and run the uninstallation again." The folder keeps `setup-state.json` and the shortcut backups.
- The event source stays, and event 1501 in the Event Log names the failed steps: "AppStart could not be removed completely: …".
- With `AppStart.Setup.exe uninstall`, the program stays installed ("Program not uninstalled, so that the uninstallation can be repeated") and the command ends with exit code 1. Fix the cause and run `uninstall` again.
- With "Settings" → "Apps" or `msiexec /x`, Windows removes the program anyway. Then install AppStart again and uninstall it again; the second run finds the kept data.

If the uninstallation was started without administrator rights, nothing is removed and event 1500 is written. Uninstall again as administrator.

**Profile held by Windows.** Sometimes Windows itself keeps the registry of a deleted account loaded, for example after programs ran as `appstart-user` through "Run as different user". Then no program can be closed to release the profile. The uninstallation still completes and adds this note to the line for the accounts: "Note: Windows still holds the profile of appstart-user; it is deleted at the next restart (startup task "AppStart profile cleanup")." Until that restart, the folder under `C:\Users` and the scheduled task "AppStart profile cleanup \<SID>" remain; at the restart, the task deletes the profile and then itself. Nothing else is needed.

After uninstalling, operators start the applications as before through the original shortcuts, with the rights of their own account.

### Versions and pre-release versions

Windows Installer compares only the first three parts of the version and knows no pre-release versions. Both `0.2.0-dev.7` and `0.2.0-dev.8` become `0.2.0.0` for the MSI: the second MSI is then **not an update** of the first. Always ship updates to customers with a higher version (e.g. `0.2.0` → `0.2.1`). Uninstall pre-release versions of the same version first.
