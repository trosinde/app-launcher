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
- [ ] 5.0 Spike test setup per design.md D7: self-hosted runner in the interactive session of the test VM, snapshot reset from the VMware Workstation host with vmrun (runner `appstart-vm-host`), setup script tests/e2e/Install-TestVmRunner.ps1 on a clone of the dev VM, protected environment `release-vm`; check which probes also run on windows-latest; result in design.md
- [x] 5.4 release.yml: e2e job on the test VM as precondition for building and publishing; triggers only release tag and workflow_dispatch; CI check that no other workflow references the self-hosted runner
- [ ] 5.1 E2E by UI Automation (no manual clicks): wizard flow (add main application, add helper by file dialog, learn without second wizard pass, finish); apps.json, shortcuts (only main application) checked
- [ ] 5.2 E2E by UI Automation in the operator session: every probe through AppStart and directly as operator, for TestApp, TestHelper and TestHelper.Blocked; expected results per specs/test-applications; protocol under tests/e2e/uat
- [ ] 5.3 E2E: verify report contains the section with all applications and helper programs

## 6. Repository hardening (D8)
- [ ] 6.0 Maintainer in GitHub settings: tag ruleset "release-tags", environment `release` (and `release-vm`) with required reviewer, signing secrets moved to `release`, approval for all outside collaborators, default workflow permissions read-only, collaborators checked
- [x] 6.1 release.yml: jobs use `environment: release`; e2e VM job before build (D7)
- [ ] 6.2 Verify per specs/release: tag push without admin rejected, release waits for approval, secret empty outside the environment; result in tests/e2e/uat

## 7. Documentation
- [ ] 7.1 Manual 04-managing-applications ("Other programs" rewritten), 06-verification-after-a-service-visit (new report section), 09-reference (JSON key); screenshots; manual completeness test green
- [ ] 7.2 docs/funktionsweise.md, docs/sicherheitsmodell.md, tests/e2e/README.md
- [x] 7.3 CONTRIBUTING.md and SECURITY.md: release only by the maintainer, tag rules
- [ ] 7.4 All tests green; archive after add-allowed-child-processes
