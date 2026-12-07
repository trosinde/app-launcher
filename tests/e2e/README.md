# End-to-end test of the service

Tests AppStart.Service on real Windows: installation, pipe rights, start in the operator's session,
job object, all rejection reasons, spoofed pipe, Event Log and uninstallation.
Creates accounts, service and folders and removes everything again at the end. **Run only on the test VM.**

Prepare the stage folder:
- `AppStart-<Version>.msi` from `build/Build-Release.ps1`, or for the run without MSI the folder `Service\` (publish of AppStart.Service) and `AppStart.TestApp.exe`
- `Invoke-ServiceE2E.ps1`, `Test-NonAdminClient.ps1` (this folder)
- `Prepare-TestVm.ps1`, `Remove-SpikeSetup.ps1` (from `spikes/`)

Run: first the client **without** admin rights in the background, then the test as admin.

```powershell
Start-Process powershell -ArgumentList '-File', '.\Test-NonAdminClient.ps1'
Start-Process powershell -Verb RunAs -Wait -ArgumentList '-File', '.\Invoke-ServiceE2E.ps1', '-MsiPath', '.\AppStart-0.1.0.msi'
```

Result in `e2e-run.txt` (one PASS/FAIL line per check), screenshot `e2e-testapp.png`.

Last run: 11/15/2026, Windows 11 Pro 10.0.26300, MSI 0.1.0-dev.2 (with launcher, -NoAot): 23 PASS, 0 FAIL.

## Setup via the command line

`Invoke-SetupE2E.ps1 -MsiPath <msi>` (as admin): install the MSI, `add` TestApp with data folder and
registry key, `add-user`, `list`, `verify` (10 of 10), start via the created shortcut, deliberate
misconfiguration, `uninstall` (accounts, shortcuts and rights restored, data, profile and event source removed,
the MSI uninstalled by the command in the background).

Last run: 11/15/2026, MSI 0.2.0-dev.3: 19 PASS, 0 FAIL.

## Release gate on the test VM (simplify-helper-programs-ui, D7)

The suites run automatically for every release, never for pull requests or pushes. Setup of the test VM
(once): `Install-TestVmRunner.ps1`, see its header and design.md D7.

1. `release.yml`, job "E2E suite on the test VM" (self-hosted runner `appstart-test-vm`, environment
   `release-vm`, tags `v*` only): downloads the packages of the build job, checks them against
   `SHA256SUMS.txt` and the signature.
2. It writes `%LOCALAPPDATA%\AppStartUAT\request.json` (MSI, suites `Acceptance`, `ChildProcesses`,
   `Protection`, result folder) and starts the scheduled task `AppStartUAT`. The task runs
   `Invoke-Uat.ps1 -FromRequest` elevated without a prompt, in the interactive session of the runner account,
   so UI Automation sees the windows.
3. `Invoke-Uat.ps1` copies scripts and packages to `C:\AppStartUAT\<timestamp>` (only SYSTEM and Administrators
   can write there) and runs the suites one after the other. `uat-summary.txt` holds one line per suite
   (`<Suite> exit=<code> start=… end=…`).
4. The job fails on any suite with exit code ≠ 0 and on any `FAIL` line in a `*-run*.txt`. The result folder
   is uploaded as artifact `e2e-protocol`. Then the VM powers off; the non-persistent disk discards every
   change, the next release starts clean. Only if the job passed, `publish` creates the GitHub release.

By hand on the test VM (all suites): `Invoke-Uat.ps1 -MsiPath <msi> -Suites Acceptance,ChildProcesses,Protection`.

## Protection suite: wizard, probes, report (simplify-helper-programs-ui 5.1–5.3)

`Invoke-ProtectionE2E.ps1 -MsiPath <msi>` (as admin, in the logged-on session), everything by UI Automation,
no manual clicks:

- **Wizard (5.1):** adds the TestApp and, under "Helper programs", the TestHelper with "Add EXE…"; "Learn…"
  before finishing (saves first, no second pass), suggestions, "Apply", finish. Checks apps.json (`allowlist`,
  TestHelper in `allowedChildren`, TestHelper.Blocked never allowed) and that only the TestApp has shortcuts.
- **Probes (5.2):** every probe of TestApp, TestHelper and TestHelper.Blocked through AppStart (TestApp buttons
  in the operator session; the TestApp starts the helpers) and directly as operator `appstart-user`. Asserts
  the result files and that the TestApp UI shows the same verdict.
- **Report (5.3):** `verify` exit code 0, JSON key `applications` with TestApp and TestHelper, HTML section
  "Approved applications and helper programs".

File dialog: on Windows 11 26200 and later, UI Automation shows the "File name" field (control 1148) only as
a Pane without ValuePattern. The script then sets the name through Win32 (`WM_SETTEXT` on the Edit window below
control 1148 and `BM_CLICK` on "Open"), starting from the window of control 1148, because the dialog appears
in the UIA tree of the wizard window.

Output: `protection-run.txt` (one PASS/FAIL line per check), probe JSON files `protection-*.json`, screenshots
`protection-*.png`.

## Probes of the test applications (simplify-helper-programs-ui, D5)

`AppStart.TestApp.exe`, `AppStart.TestHelper.exe` and `AppStart.TestHelper.Blocked.exe` (all in
`current\TestApp`) share the probe library `src/AppStart.Probes` and the command line
`[--probe all|<name>[,<name>...]] [--out <file> | --out-dir <folder>]`. Every run writes one JSON file
(schema `appstart-probes/1`, default folder `C:\ProgramData\AppStartProbes`); exit code 0 = file written,
2 = invalid command line, 3 = file not writable; the verdict is `passed` / `probes[].asExpected` in the file.
The TestApp runs headless only with `--probe`; as operator it needs `__COMPAT_LAYER=RunAsInvoker`
(manifest `requireAdministrator`, otherwise 740). Probes: TestApp `admin-rights, data-read, data-write,
registry-read, registry-write, start-helper, start-blocked, start-shell`; TestHelper the access probes and
`start-grandchild`; TestHelper.Blocked writes the probe `marker` first, then the access probes and `start-shell`.

```powershell
$env:__COMPAT_LAYER = 'RunAsInvoker'   # only for the operator run
& "$CurDir\TestApp\AppStart.TestApp.exe" --probe all --out "$WorkOut\testapp-operator.json" | Out-Null
$run = Get-Content "$WorkOut\testapp-operator.json" -Raw | ConvertFrom-Json
$run.probes | Where-Object { -not $_.asExpected } | ForEach-Object { "FAIL $($_.name): $($_.actual) $($_.detail)" }
```

UI Automation: buttons `ProbeAllButton`, `ProbeAdminButton`, `ProbeDataButton`, `ProbeRegistryButton`,
`ProbeHelperButton`, `ProbeBlockedButton`, `ProbeShellButton`; list `ProbeResults` with the texts
`Probe.<name>.Label|Value|Badge` (TestHelper rows `Probe.TestHelper.<name>.*`); status line `ProbeStatus`
(names the result file). The other controls: `StatusList`, `TestValueBox`, `SaveButton`,
`CommandPromptButton`, `HelperButton`, `RecheckButton`, `StatusMessage`.

## Acceptance, installation and operations tests (8.2 to 8.5)

Shared helper functions in `E2E.Common.ps1`. `Invoke-OperatorProbe.ps1` performs individual accesses
**as a real operator**: the scripts start processes of `appstart-user` (or a second
test user) with `Start-Process -Credential` (CreateProcessWithLogonW). This yields a real token
without admin rights with membership in "AppStart Users"; the result comes back via
`C:\ProgramData\AppStartE2E\out`. The password of `appstart-user` is generated randomly per run
and passed via pipe to `add-user --password-stdin`, never written to a file.

All three scripts: as admin, only on a fresh test VM (abort if AppStart is already installed),
one PASS/FAIL/SKIP line per check, summary "N PASS, M FAIL", complete cleanup
in `finally` (accounts incl. profiles, group, service, product, `C:\ProgramData\AppStart`,
`C:\Program Files\AppStart`, test data `C:\ProgramData\AppStartTest` and `HKLM\SOFTWARE\AppStartTest`,
event source, Start menu folder, shortcuts, `C:\ProgramData\AppStartE2E`). All scripts of this
folder must be together in the stage folder.

```powershell
.\Invoke-AcceptanceTest.ps1  -MsiPath .\AppStart-0.2.0.msi
.\Invoke-InstallTests.ps1    -MsiPath .\AppStart-0.2.0.msi -MsiNextPath .\AppStart-0.2.1.msi [-BootstrapperPath .\AppStart-Setup.exe]
.\Invoke-OperationsTests.ps1 -MsiPath .\AppStart-0.2.0.msi
.\Invoke-UninstallTests.ps1  -MsiPath .\AppStart-0.2.0.msi [-SkipNonElevated]
```

Residue check (complete-uninstall): `Get-SystemSnapshot` in `E2E.Common.ps1` records, as text lines per category,
the top level of Program Files, ProgramData and C:\Users, Velopack's log/temp folders and `%LocalAppData%\AppStart`
in every profile (incl. the SYSTEM profile), all shortcuts (public and per profile, with target), the subkeys of
`HKLM\SOFTWARE` (both views), all uninstall entries, the ProfileList, the event sources of the Application log, the
services, local users and groups, the members of Administrators and Users, every user right with its SIDs (secedit,
finds orphaned SIDs) and the scheduled tasks. `Compare-SystemSnapshot` lists every difference except Windows' own
noise (`$ResidueNoise`: per-user service instances, `\Microsoft\` tasks). For manual tests:
`Invoke-ResidueCheck.ps1 -Save <file>` before the installation, `-CompareWith <file>` after the uninstallation.

### `Invoke-AcceptanceTest.ps1` (8.3, 8.2)

The 7 steps from the concept, each as appstart-user: (1) start via the shortcut (ShellExecute
on the `.lnk`), TestApp as appstart-app in the operator's session, all indicators green (UI Automation);
(2) reading the registry key denied; (3) reading/writing the data folder denied; (4) TestApp EXE directly
→ 740 ERROR_ELEVATION_REQUIRED, with RunAsInvoker additionally the TestApp's message and exit code 1;
(5) "Start command prompt" → "Start blocked by job object"; (6) one byte of the EXE changed
→ launcher exit code 3, "Launch denied" with event ID, event 1201, verify ≠ 0; (7) verify 0,
≠ 0 after appstart-user in Administrators and after a readable registry key, then 0 again.
Abuse attempts: read/overwrite/replace/delete/rename apps.json, create a pipe instance,
write/replace in `C:\Program Files\AppStart`, setup/verify without admin, unknown AppId (1200),
launcher without `--app` or with an extra argument. Output `acceptance-run.txt`, `acceptance-*.png`.

### `Invoke-InstallTests.ps1` (8.5)

- msiexec 1618: `Global\_MSIExecute` is held, then `msiexec /i /qn`. If that does not yield 1618
  (Windows Installer behavior varies by version), the script reports SKIP; the item then stays manual
  (MANUAL-TESTS.md, M6). A second installation running in parallel is not reliable in timing
  and is therefore not used.
- Silent installation as SYSTEM via a one-time scheduled task (`AppStartE2E-MsiSystem`):
  exit code 0, program folder, service runs automatically as LocalSystem, no user interface.
- Update with `-MsiNextPath` (higher version) over a set-up installation: hash and SDDL of
  apps.json, SDDL of ProgramData\AppStart, data folder and registry key, SIDs/password date of the accounts,
  group members, shortcuts (target, arguments, icon, SDDL), profiles of the accounts, deny-logon rights,
  event source, shortcut backups and setup-state.json identical before/after; earlier verification reports kept and
  a new one written; service restarted from the new file; exactly one product with the new version; verify 0;
  start as operator. The new MSI must have the complete-uninstall form (uninstall hook only on a real
  uninstallation, hooks as LocalSystem); the first MSI may be a package from before (INFO line).
  For this the TestApp is approved from a copy in `C:\Program Files\AppStartTestApp` (like a
  real third-party application), because the update replaces the TestApp in the package.
- apps.json version 1 (add-allowed-child-processes 7.2), only if the first MSI still writes version 1
  (e.g. from `main` before this change): after the update the service starts the TestApp as `blocked`
  (cmd.exe blocked). The first change (`rehash --app`) writes version 2 with `blocked`, SDDL of
  apps.json unchanged. Then by hand version 1 with `allowChildProcesses: true`: cmd.exe runs, the
  migration yields `all`. Finally `set-children --mode blocked`. In the UAT runner as suite `Install`
  with `previousMsiPath` in request.json or `-PreviousMsiPath`.
- Optional `-BootstrapperPath` (copy to `C:\Users\Public\Downloads`): 1618 via the bootstrapper
  (exit ≠ 0, log in `Logs`, no wizard), interactive start with cancel in the wizard (wizard from the
  program folder, stays installed, Start menu entry, verify ≠ 0), `/quiet` (exit 0, MSI extracted to
  `C:\ProgramData\AppStart\Installer` and deleted afterwards, no MSI from Downloads/%TEMP%, log in
  `C:\ProgramData\AppStart\Logs`, no wizard). Output `install-run.txt`, `install-*.log`.

### `Invoke-OperationsTests.ps1` (8.4, automatable part)

Second test user `appstart-op2`: first "No permission" (exit code 4), then `add-user --member`.
Local administrator `e2e-localadmin` outside the group, not elevated (UAC-filtered token, checked with the
`whoami` probe): "No permission" both through the launcher and through the shortcut, no start.
Two operators 3 s apart: both TestApps run. Simultaneously: since both run via `-Credential` in
**the same** session, the per-session lock lets one through, the other gets "Start already in
progress" (1203). Kill the service process → SCM restarts it (7031), start works. Replace the EXE with a modified
copy → denied (1201), OK again after `rehash --app`. Uninstallation with `msiexec /x` only (no
`AppStart.Setup.exe uninstall`) while a TestApp is open → accounts, groups, service, program folder, shortcuts,
rights as before the installation, TestApp closed, profiles, ProgramData\AppStart and event source removed, no
residue. Output `operations-run.txt`.

### `Invoke-UninstallTests.ps1` (complete-uninstall)

MSI form (uninstall hook only on a real uninstallation, install and uninstall hook as LocalSystem). Install +
`msiexec /x` without setup leaves nothing. Then four cycles of install, setup (TestApp outside the package with data
folder, registry key and a direct shortcut, appstart-user, learning mode, report, TestApp left running as
appstart-app) and uninstall: (A) `msiexec /x /qn` as admin, before that an operator starts
`AppStart.Service.exe --veloapp-uninstall` by hand (nothing changes, event 1500); (B) `msiexec /x` as SYSTEM;
(C) `msiexec /x` from a **non-elevated** process of the admin (scheduled task, RunLevel Limited) with UAC set to
"elevate without prompting" for this case only (restored in `finally`; `-SkipNonElevated` skips it; SKIP if
Windows refuses the silent uninstallation without changing anything); (D) `AppStart.Setup.exe uninstall` (one
line per step, program removed in the background). After each: product, service, program folder, Start menu,
accounts, group, profiles, ProgramData\AppStart, event source gone, TestApp closed, original shortcut and SDDL
restored, residue check against the snapshot before the first installation. Output `uninstall-run.txt`,
`uninstall-*.log`. Settings → Apps with the real UAC prompt: MANUAL-TESTS.md M10.

Not automatable (real second session, Remote Desktop, lock screen, restart, Windows 10,
bootstrapper with UAC, network access to the pipe): [MANUAL-TESTS.md](MANUAL-TESTS.md).

### Coverage of the spec scenarios

| Spec / scenario | Script |
|---|---|
| app-launch: Launch by operator | Acceptance (1), Operations, ServiceE2E; RDP/second session manual M1, M3 |
| app-launch: Modified EXE | Acceptance (6), Operations (update), ServiceE2E |
| app-launch: Unknown AppId | Acceptance, ServiceE2E |
| app-launch: Escape via file dialog | Acceptance (5), ServiceE2E |
| app-launch: Configuration writable by operators / Invalid configuration | ServiceE2E (writable); invalid: unit tests Core |
| app-launch: Swap between verification and launch | Acceptance (operator cannot open/rename the EXE); the race itself only unit tests |
| app-launch: Foreign signature | not covered (needs two signing certificates) |
| app-launch: launcher messages | Acceptance (denied, invalid), Operations (no permission), ServiceE2E; "not reachable" only unit tests |
| installation: Multiple selection, Icon applied | Setup E2E (one app); icon manual M8 |
| installation: No logon as app account | verify (check Accounts); real logon manual M1, M2 |
| installation: Operator reads registry | Acceptance (2); regedit manual M8 |
| installation: Program folder | Acceptance (abuse), ServiceE2E, verify |
| installation: bootstrapper (First installation, Start from a writable folder, Error during MSI installation, Cancel in the wizard, Update over an existing installation) | InstallTests with -BootstrapperPath; UAC and message text manual M6 |
| installation: Software distribution as SYSTEM | InstallTests |
| installation: Update keeps the setup, Update from a package built before this change | InstallTests (previous MSI from before complete-uninstall, and two packages of this change) |
| installation: MSI form checked | Build-Release (Set-MsiHookPolicy.ps1), InstallTests, UninstallTests |
| installation: Uninstall via Settings | UninstallTests (C, non-elevated client without UAC prompt); real Settings app and UAC prompt manual M10 |
| installation: Uninstall via msiexec | UninstallTests (A admin, B SYSTEM, C non-elevated), Operations (msiexec only) |
| installation: Uninstall via the command line | UninstallTests (D), Setup E2E |
| installation: Running application | UninstallTests (A to D), Operations |
| installation: Restoring fails | unit tests (UninstallTests, UninstallCommandTests in AppStart.Setup.Tests) |
| installation: Hook without administrator rights | UninstallTests (A), unit tests (InstallerHooksTests) |
| pipe-security: Access over the network | manual M9 |
| pipe-security: User outside the group | Operations, Test-NonAdminClient |
| pipe-security: Administrator outside the group, not elevated | Operations (1b) |
| pipe-security: Spoofed pipe, Invalid request | ServiceE2E |
| pipe-security: Operator creates own pipe instance | Acceptance |
| pipe-security: Foreign session | Acceptance (session of the requester); real second session manual M3 |
| pipe-security: Launch denied, No internal details | Acceptance (6), ServiceE2E |
| test-app: all four scenarios | Acceptance (1 to 5) |
| verification: Correct setup, Deviation after service | Acceptance (7), Setup E2E |
| verification: Start menu with UAC, Operator starts the verification | Acceptance (setup without admin → 740); user interface manual M7 |
| documentation | not part of these scripts (10.4) |

## Last release gate runs (12/01/2026, test VM Windows 11 Pro 10.0.26200, signed packages)

| Release | Acceptance | ChildProcesses | Protection |
|---|---|---|---|
| v0.5.1-rc.6 ([protocol](uat/2026-12-01-release-rc6/README.md)) | 30 PASS, 0 FAIL | 29 PASS, 0 FAIL | 67 PASS, 0 FAIL |
| v0.5.1 | 30 PASS, 0 FAIL | 29 PASS, 0 FAIL | 67 PASS, 0 FAIL |

Found and fixed by the release candidates rc.1 to rc.5: `verify` locked out administrator accounts (change
fix-admin-password-lockout), and four test script issues (file dialog on Windows 11 26200, reason "Signature
does not match" for signed packages, start error 14001 when the service ends a program during its start).

## Last runs of the other scripts (11/15/2026, Windows 11 Pro 10.0.26300, packages 0.2.0-dev.6/7 and 0.2.1-dev.1, launcher/bootstrapper without Native AOT)

| Script | Result |
|---|---|
| Invoke-AcceptanceTest.ps1 | 30 PASS, 0 FAIL |
| Invoke-InstallTests.ps1 | 29 PASS, 0 FAIL, 2 SKIP (msiexec 1618 cannot be triggered artificially, check manually) |
| Invoke-OperationsTests.ps1 | 20–21 of 21 PASS per run. Varying individual cases in which the exit code of a launcher started via `Start-Process -Credential` cannot be read (-1) or the test harness aborts before reading it; the displayed message and the events were correct in all cases. Every check passed in at least one run. |
| Invoke-SetupE2E.ps1 | 19 PASS, 0 FAIL |
| Invoke-ServiceE2E.ps1 | 23 PASS, 0 FAIL |

Found and fixed by these tests: operators could not connect to the pipe (the launcher requested GENERIC_WRITE, which contains FILE_CREATE_PIPE_INSTANCE and is denied to operators according to D9). All earlier tests ran with an admin token and could not show this.
