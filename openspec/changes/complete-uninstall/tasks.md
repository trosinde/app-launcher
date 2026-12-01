## 1. Research
- [x] 1.1 Velopack sources 1.2.161 and 1.3.39-g8d2844f compared (hook conditions, timeouts, impersonation, cleanup, log file); NuGet: no stable 1.3.x. Result in design.md (Context, D1)

## 2. Build
- [x] 2.1 build/Set-MsiHookPolicy.ps1: uninstall hook condition `(REMOVE="ALL") AND NOT UPGRADINGPRODUCTCODE`, NoImpersonate for install and uninstall hook, idempotent, `-Verify`
- [x] 2.2 (checked on a vpk 1.2.161 MSI: before 1089/(REMOVE="ALL"), after 3137/NOT UPGRADINGPRODUCTCODE; RemoveExistingProducts at 1401 right after InstallValidate) Build-Release.ps1: post-process after `vpk pack`, sign the MSI again, then the existing signature check; build fails if the check fails

## 3. Service hooks
- [x] 3.1 InstallerHooks with IHookSystem (install: restart when running, verify not killed; uninstall: admin check, event 1500, service, `uninstall --from-installer`, own Velopack log); unit tests with a fake
- [x] 3.2 VelopackApp only for `--veloapp-*` arguments; unit test
- [x] 3.3 Event IDs 1500 and 1501 in EventIds

## 4. Setup
- [x] 4.1 IUninstallCleanup (close appstart-app processes, Start menu, event source, Velopack leftovers, service, product code, msiexec /x) with the real implementation; product code selection as pure function with unit tests
- [x] 4.2 SetupEngine.Uninstall in the order of design D3 (data only after successful restore, event 1501, source kept on failure); SetupEngine.UninstallCompletely (D4); unit tests
- [x] 4.3 AccountService.RemoveUser: retry DeleteProfile, keep the account on failure
- [x] 4.5 (release run v0.6.0: profile of appstart-user in use, error 32; fixed 01.12.2026, 843 tests green, read-only test of the session enumeration on the dev VM) Uninstall step 1 also ends the processes and signs out the sessions of appstart-user if setup created it; profile deletion retried for up to 30 s; result line, unit tests, manual
- [x] 4.6 (release run v0.6.1: `C:\Program Files\AppStart` stayed with empty `current` and `packages`. Checked on the test VM 01.12.2026: with the program folder as working directory both stay for 90 s and more; with System32 the folder is gone after 5 s; Velopack removes `packages` itself when nothing blocks the folder) msiexec /x with working directory System32
- [x] 4.7 (cause found 01.12.2026 with NtQueryOpenSubKeysEx: holders System and Registry, BrokerInfrastructure keeps GameConfigStore open; see 4.8) (test VM 01.12.2026: profile of appstart-user in use, error 32, although no process of appstart-user ran) Profile in use: the error names the programs holding files in the profile (Restart Manager) and whether the account's registry is loaded; unit test of the message; then find and fix the cause
- [x] 4.8 (01.12.2026: 855 tests green; task XML registered, run as SYSTEM and self-removed on the test VM) (cause of 4.7: Windows service BrokerInfrastructure keeps GameConfigStore of the hive open; maintainer chose option 1 on 01.12.2026) Profile held only by Windows: delete the account anyway, startup task as SYSTEM deletes the profile at the next restart and itself, note in the result line; unit tests; manual
- [x] 4.4 Command line: `uninstall` (complete removal), hidden option `--from-installer`; texts in CliTexts/SetupEngineTexts; tests

## 5. Tests on the test VM
- [x] 5.1 E2E.Common: system snapshot and residue comparison, MSI table check, waiting for the removal; cleanup adapted
- [x] 5.2 New suite Invoke-UninstallTests.ps1 (msiexec /x as admin, as SYSTEM, non-elevated client, CLI uninstall, operator starts the hook by hand); Invoke-Uat.ps1 suite "Uninstall"
- [x] 5.3 (not run here: no installs on the development machine) Operations (uninstall with msiexec only + residue check), SetupE2E (CLI uninstall), InstallTests (MSI form, update keeps profile/reports/event source, verification report after update), README coverage table, MANUAL-TESTS M10 (Settings → Apps with UAC)
- [x] 5.5 (release run v0.6.0: the failed cleanup uninstall went unnoticed) Invoke-E2ECleanup: `AppStart.Setup.exe uninstall` is a check (exit code 0, program removed, failed lines in the detail), so the release gate fails on it
- [x] 5.4 (01.12.2026: confirmed by the maintainer on a target system, incl. M10; protocol tests/e2e/MANUAL-TESTS.md) Run on the test VM: suites Uninstall, Install (previous MSI built with 1.2.161 without post-processing, and two packages of this change), Operations, Setup; M10 by hand

## 6. Documentation
- [x] 6.1 (01.12.2026: chapter 08 rewritten, 07 result lines and events 1500/1501, 09 `uninstall` with `--from-installer`, 06 reports deleted on uninstall; completeness tests 9 of 9 green) Manual chapter 08 "Uninstalling": one step, what is removed, failure case, event 1500/1501 in chapter 07, `uninstall` and `--from-installer` in chapter 09; completeness test green
