## 0. Decisions
- [x] 0.1 D1 (mode follows the list) and D2 (learning mode saves first) confirmed by the owner on 30.11.2026

## 1. Design
- [x] 1.1 docs/ui-designs/Main with the inline helper list; Helpers.dc.html retired; Learn and LearnResult return to Main
- [x] 1.2 docs/ui-designs/Verify with the section "Approved applications and helper programs" (D4)

## 2. Setup
- [x] 2.1 Move list, Add EXE…, Remove, Update checksum from HelpersViewModel into the application item of the wizard; remove HelpersWindow
- [x] 2.2 Derive childProcesses from the list and the check box "All other programs allowed" (D1)
- [x] 2.3 "Learn…" per D2; LearnWindow and LearnResultWindow unchanged, result lands in the inline list
- [x] 2.4 SetupTexts; render and ViewModel tests for every scenario in specs/installation

## 3. Verification report
- [x] 3.1 Verifier collects the approved applications and helper programs; VerifyReportWriter writes the HTML section and the JSON key `applications` (D4)
- [x] 3.2 Unit tests for every scenario in specs/verification

## 4. Test applications
- [x] 4.1 Probe library in AppStart.TestApp and AppStart.TestHelper: admin rights, data folder read/write, registry key read/write, start of helper, non-allowed program, shell, grandchild; JSON result file per run (D5)
- [x] 4.2 New AppStart.TestHelper.Blocked (never on the list), shipped next to the TestApp
- [x] 4.3 Unit tests for the probe library with fakes

## 5. Tests on the test VM
- [x] 5.0 (30.11.2026 set up; first green run was a tag run v0.5.1-rc.6 instead of a dry run, release run 46535620868 on 01.12.2026; the environments only allow tags v*, a dispatch from main is not deployable) Set up the test VM per design.md D7 (Install-TestVmRunner.ps1, auto-logon, disk Independent + Nonpersistent); first dry run of release.yml (workflow_dispatch, dry_run) green; result in design.md
- [x] 5.4 release.yml: e2e job on the test VM as precondition for building and publishing; triggers only release tag and workflow_dispatch; CI check that no other workflow references the self-hosted runner
- [x] 5.1 (v0.5.1-rc.6, tests/e2e/uat/2026-12-01-release-rc6) E2E by UI Automation (no manual clicks): wizard flow (add main application, add helper by file dialog, learn without second wizard pass, finish); apps.json, shortcuts (only main application) checked
- [x] 5.2 (v0.5.1-rc.6, tests/e2e/uat/2026-12-01-release-rc6) E2E by UI Automation in the operator session: every probe through AppStart and directly as operator, for TestApp, TestHelper and TestHelper.Blocked; expected results per specs/test-applications; protocol under tests/e2e/uat
- [x] 5.3 (v0.5.1-rc.6, tests/e2e/uat/2026-12-01-release-rc6) E2E: verify report contains the section with all applications and helper programs

## 6. Repository hardening (D8)
- [x] 6.0 (checked 01.12.2026 via API: ruleset release-tags active for refs/tags/v* with creation/update/deletion, bypass admin role only; release with required reviewer and tags v* only; release-vm tags v* only; default workflow permissions read, no PR approval; approval for all external contributors; only collaborator the maintainer. Signing secrets: new self-signed certificate C446780F5C4290C86B068AFD47A8FFF7AD551952 (valid until 01.12.2029; replaces E2C917A8…, whose secret was stored corrupted) as secrets of the environment release, repository secrets deleted; the PFX exists only in the secrets) Maintainer in GitHub settings: tag ruleset "release-tags", environment `release` with required reviewer, environment `release-vm` restricted to tags v*, signing secrets moved to `release`, approval for all outside collaborators, default workflow permissions read-only, collaborators checked
- [x] 6.1 release.yml: jobs use `environment: release`; e2e VM job before build (D7)
- [ ] 6.2 Verify per specs/release: tag push without admin rejected, release waits for approval, secret empty outside the environment; result in tests/e2e/uat

## 7. Documentation
- [ ] 7.1 (text of chapters 04, 06, 09 done with #9, checked 01.12.2026; open: screenshot setup-weitere-programme.png still shows the old German UI, recapture with Capture-ManualScreenshots.ps1 on the test VM, together with translate-to-english 4.2) Manual 04-managing-applications ("Other programs" rewritten), 06-verification-after-a-service-visit (new report section), 09-reference (JSON key); screenshots; manual completeness test green
- [x] 7.2 (funktionsweise.md and sicherheitsmodell.md with #9; tests/e2e/README.md: release gate, Protection suite, last runs, 01.12.2026) docs/funktionsweise.md, docs/sicherheitsmodell.md, tests/e2e/README.md
- [x] 7.3 CONTRIBUTING.md and SECURITY.md: release only by the maintainer, tag rules
- [ ] 7.4 All tests green; archive after add-allowed-child-processes
