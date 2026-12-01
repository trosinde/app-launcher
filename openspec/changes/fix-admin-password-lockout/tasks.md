## 1. Stored results
- [x] 1.1 Pure decision logic: per enabled administrator use the stored result if SID and password-last-set match, otherwise logon; store only "has a password"; drop entries of accounts no longer listed; unit tests
- [x] 1.2 Store admin-password-checks.json: load (missing, invalid, unknown version, writable by others → empty), save via WriteProtectedFile; unit tests
- [x] 1.3 AccountService uses the store; SetupComposition wires it; uninstall removes the file; tests

## 2. Test script
- [x] 2.1 Invoke-ProtectionE2E.ps1: set the file name through the edit control inside the combo box (Windows 11 26200)
- [x] 2.2 (rc.2: no element with ValuePattern found) Invoke-ProtectionE2E.ps1: fallback Edit inside the combo box, then keyboard input; log the element tree when no ValuePattern exists
- [x] 2.4 (rc.3: below 1148 only Panes without ValuePattern, SetFocus fails; reproduced on the dev VM with an OpenFileDialog, 30.11.2026) Invoke-ProtectionE2E.ps1: Win32 fallback, WM_SETTEXT on the Edit window below control 1148 and BM_CLICK on "Open"; checked on the dev VM against a real OpenFileDialog
- [x] 2.5 (rc.4: "0 child windows", the dialog found is the WPF wizard window that contains the dialog in the UIA tree) Win32 helper starts from the window of control 1148 and takes its root window (GA_ROOT); reproduced and checked on the dev VM with a WPF-owned OpenFileDialog
- [x] 2.6 (rc.5: file dialog works; TestHelper.Blocked through AppStart "start failed (error 14001)", event 1206 present, no marker) Probes and TestApp: ERROR_SXS_CANT_GEN_ACTCTX (14001) counts as "ended by AppStart during the start", like 5 and 299; unit test
- [x] 2.3 (rc.2: signed release packages store the TestHelper with check "signature") Invoke-ChildProcessE2E.ps1 "Modified file": expect the reason of the stored check ("Signature does not match" or "Checksum does not match")

## 3. Completion
- [x] 3.1 Manual chapter 06: at most one failed logon per administrator and password change; completeness test green
- [x] 3.2 (unit tests green, 802 tests; E2E green on the test VM with v0.5.1-rc.6, run 46535620868, tests/e2e/uat/2026-12-01-release-rc6) All tests green, E2E on the test VM (release candidate)
