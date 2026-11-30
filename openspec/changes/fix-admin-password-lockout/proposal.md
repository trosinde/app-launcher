## Why
The first release run on the test VM (v0.5.1-rc.1, run 46516738996, 30.11.2026) failed with 76 checks. Cause: the check "Administrators with password" (fix-wizard-findings) signs in every enabled local administrator with an empty password on every `verify`. For an account with a password each attempt is a failed logon. Windows 11 locks a local account by default after 10 failed logons within 10 minutes. `verify` runs after every changing command and in the wizard, so after a few runs `appstart-app` and the runner account `testvm` were locked out (Windows error 1909). With `appstart-app` locked out the service can no longer start any application; in production the same happens to real administrators and to every launch for the lockout duration.

A second, unrelated failure: on Windows 11 26200 the "File name" field (AutomationId 1148) of the common file dialog is a combo box without ValuePattern, so tests/e2e/Invoke-ProtectionE2E.ps1 aborts.

## What Changes
- verify, check "Administrators with password": the empty-password logon for an account runs at most once per password change. The result "has a password" is stored per account SID together with the time the password was last set (SAM). As long as that time is unchanged, the stored result is used and no logon is attempted. Every account stays checked, including appstart-app: a password reset (also to empty) changes the time and triggers a new check.
- Stored only: "has a password" (Windows error 1326). An empty password and an undeterminable result (e.g. 1909 locked out) are never stored, they are checked again every time (fail closed).
- Storage: `C:\ProgramData\AppStart\admin-password-checks.json`, written like apps.json (SYSTEM and Administrators only). verify uses the file only if neither the file nor the folder can be changed by anyone else (same rule as apps.json); otherwise, and if the file is missing, invalid or of unknown version, every account is checked again. Entries of accounts that are no longer enabled administrators are dropped when the file is written.
- Accounts without a known "password last set" time are checked every time.
- Windows reports the password age of local accounts in whole seconds, so the time is compared with a tolerance of 2 seconds. A password change within 2 seconds of the previous one is not noticed until the next change; only an administrator can change passwords.
- Uninstall removes the file together with the configuration.
- Manual: describe the at-most-once-per-password-change behaviour.
- Test script: Invoke-ProtectionE2E.ps1 sets the file name through the edit control inside the combo box (or ValuePattern of the field if it supports it).

## Impact
- Affected: AppStart.Setup (AccountService, new store for the stored results, SetupComposition, uninstall), manual chapter 06, tests/e2e/Invoke-ProtectionE2E.ps1, unit tests.
- No change to apps.json, setup-state.json, exit codes or event IDs.
- Remaining effect: at most one failed logon (event 4625) per administrator and password change.
