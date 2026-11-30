## 0. Decisions
- [ ] 0.1 Confirm D1 (mode follows the list) and D2 (learning mode saves first) with the owner; update design.md

## 1. Design
- [ ] 1.1 Update docs/ui-designs/Main with the inline helper list; retire Helpers.dc.html

## 2. Setup
- [ ] 2.1 Move list, Add EXE…, Remove, Update checksum from HelpersViewModel into the application item of the wizard; remove HelpersWindow
- [ ] 2.2 Derive childProcesses from the list and the check box "All allowed (unsafe)" (D1)
- [ ] 2.3 "Learn…" per D2; LearnWindow and LearnResultWindow unchanged, result lands in the inline list
- [ ] 2.4 SetupTexts; render and ViewModel tests for every scenario in specs/installation

## 3. Tests on the test VM
- [ ] 3.1 E2E: add main application, add helper by file dialog, learn without second wizard pass, finish; apps.json and shortcuts checked

## 4. Documentation
- [ ] 4.1 Manual 04-managing-applications: section "Other programs" rewritten; screenshots
- [ ] 4.2 All tests green; archive after add-allowed-child-processes
