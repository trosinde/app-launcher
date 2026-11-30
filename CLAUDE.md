# CLAUDE.md
- Work spec-driven according to openspec/project.md and the active change.
- Development runs on Windows, on the dev VM. Never install setup or service on the dev VM. The e2e/UAT suites (tests/e2e/Invoke-Uat.ps1) run only on the separate test VM (design.md D7 of simplify-helper-programs-ui), started by the release workflow.
- Implement tasks.md in order, check off completed tasks.
- No code without a requirement in the specs. If something is missing, add it to the spec first and validate.
- Document spike results (section 1) in the change before section 3 starts.
- The security rules in project.md are not negotiable.
- Language: code, comments, UI and documentation in English.
- When done: all tests green, then openspec archive add-appstart-service.
