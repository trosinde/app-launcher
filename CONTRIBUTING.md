# Contributing

Thanks for your interest! This project has a single maintainer (@trosinde).
Contributions are welcome as pull requests. Only the maintainer can push to `main` and merge.

## How to

1. Fork the repository and create a branch from `main`.
2. Make your change and add or update tests for it.
3. Run the tests locally (Windows, .NET SDK as in `global.json`):
   `dotnet test --solution AppStart.slnx -c Release`
4. Open a pull request against `main`.

## What happens next

- CI runs for your pull request after the maintainer has approved the run (required for all
  outside contributors). Pull request runs get no secrets and a read-only token.
- The pull request is **reviewed only once all required checks are green**: "Build and test"
  (Windows: build, tests, manual), "OpenSpec validate" and "Self-hosted runner only in release.yml". If a check
  fails, fix it with another push to the same branch.
- If `main` has moved on, your branch has to be updated before the merge ("Update branch"
  or rebase). Keep "Allow edits by maintainers" enabled so the maintainer can do this.
- The maintainer decides whether and when to merge. Pull requests are squash-merged.

## Releases

Only the maintainer creates releases:

- Release tags `v*` are protected by the tag ruleset "release-tags"; only repository admins can create,
  update or delete them. A tag pushed by anyone else is rejected and starts no workflow.
- The release workflow (`.github/workflows/release.yml`) starts only on such a tag or by hand by the
  maintainer (`workflow_dispatch`, optionally as a dry run without publishing). It never runs for pull
  requests or branch pushes.
- Before anything is built or published, the full end-to-end suite runs on the maintainer's self-hosted
  test VM (environment `release-vm`, started by hand for the release). If it fails, no release is published.
- Building, signing and publishing run in the protected environment `release`, which waits for the
  maintainer's approval and accepts only tags `v*`. The signing secrets exist only in this environment.
- Order for a regular release `vX.Y.Z`: first a pull request that sets the version line of `README.md`
  ("**Current version: [vX.Y.Z](…)**") to the new version, then the tag on the merge commit. The release
  workflow stops before building if the README names another version (`build/Test-ReadmeVersion.ps1`).
  Prerelease tags (`vX.Y.Z-rc.N`) are not checked.

Pull requests never run on the self-hosted test VM. CI fails if a workflow other than `release.yml`
references it.

## Reporting security vulnerabilities

Please do not open public issues for vulnerabilities. See [SECURITY.md](SECURITY.md).
