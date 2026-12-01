# UAT protocol: first green release run on the test VM (v0.5.1-rc.6)

| | |
|---|---|
| Date | 01.12.2026, 06:23–06:33 (test VM local time) |
| Release run | [46535620868](https://github.com/trosinde/app-launcher/actions/runs/46535620868): build and sign → e2e on the test VM → publish (prerelease [v0.5.1-rc.6](https://github.com/trosinde/app-launcher/releases/tag/v0.5.1-rc.6)) |
| Test object | `AppStart-0.5.1-rc.6.msi`, SHA-256 `7eaeef1bd09a8eadc7cfa64f58c2bbc2f6c89f7c2a0610b6413b36acb96de7fd`, signed (self-signed test certificate); bootstrapper `AppStart-Setup.exe`, SHA-256 `cff77f5b1ddc668dd73d76e2366d47f3ddb137c67a85ff79e62bc63d3ab8df24` |
| Product code | `main` at `99f3be3` (tag v0.5.1-rc.6) |
| Environment | Test VM Windows 11 Pro 10.0.26200 (VMware Workstation, disk Independent + Nonpersistent), session 1, self-hosted runner `TEST-VM` (label `appstart-test-vm`) in the auto-logon session, design.md D7 |
| Flow | Job "E2E suite on the test VM" checks the packages against SHA256SUMS.txt and the signature, then runs `tests/e2e/Invoke-Uat.ps1` through the scheduled task `AppStartUAT` (elevated, interactive): suites Acceptance, ChildProcesses, Protection |
| Result | **Acceptance 30 PASS, ChildProcesses 29 PASS, Protection 67 PASS; 0 FAIL, 0 SKIP** |
| Confirmed by | Claude (automated evaluation of the protocols of the run artifact `e2e-protocol`) |

## Protection suite (simplify-helper-programs-ui 5.1–5.3)

| Area | Checks | Result |
|---|---|---|
| Wizard by UI Automation (5.1) | main application and TestHelper added through "Add EXE…" (file dialog); helper list empty before, no mode selection, no extra window; "Learn…" saves first and opens the learning mode without a second wizard pass, suggestions list the TestHelper, "Apply" puts it into the inline list; wizard ends with exit code 0 | PASS (9) |
| apps.json and shortcuts (5.1) | TestApp with `allowlist` and the TestHelper in `allowedChildren`; only the TestApp is an application, TestHelper.Blocked never allowed; shortcuts only for the TestApp | PASS (3) |
| Probes through AppStart (5.2) | TestApp runs as `appstart-app` (parent AppStart.Service): admin rights, data folder and registry read/write granted; start-helper started; start-blocked and start-shell ended; TestApp UI shows the result file | PASS (11) |
| TestHelper through AppStart (5.2) | runs as `appstart-app`, all access probes granted, grandchild cmd.exe ended by the service | PASS (9) |
| TestHelper.Blocked through AppStart (5.2) | ended by the service, marker not written, event 1206 names it | PASS |
| Probes directly as operator (5.2) | TestApp, TestHelper and TestHelper.Blocked as `appstart-user`: admin rights, data folder and registry denied; programs start (no AppStart involved); TestHelper.Blocked writes its marker first | PASS (27) |
| verify report (5.3) | verify exit code 0; JSON key `applications` with TestApp and TestHelper (state Ok), previous keys present; HTML section "Approved applications and helper programs" | PASS (4) |
| Preparation | MSI installed, TestHelper.Blocked shipped next to the TestApp, operator account | PASS (3) |

Each check runs in two passes of the suite; the counts above are per pass.

## Findings of the earlier release candidates (fixed before rc.6)

| Run | Finding | Fix |
|---|---|---|
| rc.1 | `verify` signed in every administrator with an empty password on every run; after 10 failed logons Windows locked `appstart-app` and the runner account (error 1909), no application could start (76 FAIL) | Product: change fix-admin-password-lockout, at most one logon per account and password change (PR #11) |
| rc.1 | Windows 11 26200: file name field 1148 of the file dialog without ValuePattern | Test script, finally through Win32 (`WM_SETTEXT`, `BM_CLICK`) from the window of control 1148 (PR #12, #13, #14) |
| rc.2 | Signed packages store the TestHelper with check `signature`; a modified byte gives "Signature does not match", the test expected "Checksum does not match" | Test expects the reason of the stored check (PR #12) |
| rc.5 | TestHelper.Blocked ended by the service while Windows created the activation context: start error 14001 instead of 5 or 299; event 1206 present, no marker | Probes and TestApp classify 14001 as "ended by AppStart" (PR #15) |
