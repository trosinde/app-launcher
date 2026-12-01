## Why
The README states the current version by hand ("Current version: v0.5.1"). Nobody updates it during a release, so it lags behind: on 01.12.2026 it still named v0.5.1 while v0.6.0 was the latest release. The README is the first page of the public repository and points users to the download.

## What Changes
- Release gate: for a regular release tag (`vX.Y.Z`, without a prerelease suffix) the release workflow checks, before building, that the README names exactly this version in its version line (`**Current version: [vX.Y.Z](…/releases/latest)**`). Otherwise the run fails at once with a message that says how to fix it. Prerelease tags are not checked: the README keeps naming the latest regular release.
- CI: a test makes sure the README contains exactly one version line in this format, so the gate always finds it.
- Release order for the maintainer: first a pull request that sets the README to the new version, then the tag.
- README: version line set to the current release.

## Impact
- Affected: `.github/workflows/release.yml` (step "Check version"), new `build/Test-ReadmeVersion.ps1`, `tests/AppStart.Documentation.Tests`, `README.md`, CONTRIBUTING.md (release order).
- No change to the product.
