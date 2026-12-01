## 1. Gate
- [x] 1.1 build/Test-ReadmeVersion.ps1 -Tag -Readme: regular tags only, exactly one version line, expected vs. found in the error
- [x] 1.2 release.yml step "Check version": call the script for the tag
- [x] 1.3 AppStart.Documentation.Tests: exactly one version line in the expected format

## 2. Docs
- [x] 2.1 (README v0.6.2, the release of 01.12.2026) README version line on the current release; CONTRIBUTING.md: README pull request before the tag
- [ ] 2.2 All tests green; archive after the open release changes
