## ADDED Requirements

### Requirement: Only the maintainer can release
Only the maintainer SHALL be able to create a release: release tags `v*` SHALL be protected by a tag ruleset that allows only repository admins to create, update or delete them, and the release jobs SHALL run in the protected environment `release` that requires the maintainer's approval and accepts only tags `v*`.

#### Scenario: Tag by someone without admin rights
- **WHEN** an account without admin rights tries to push the tag v0.6.0
- **THEN** GitHub rejects the tag and no release workflow starts

#### Scenario: Tag by the maintainer
- **WHEN** the maintainer pushes the tag v0.6.0
- **THEN** the release workflow starts and waits for the maintainer's approval in the environment `release` before it builds and signs

#### Scenario: Release from a branch
- **WHEN** the release workflow is started by hand for a branch instead of a tag `v*`
- **THEN** the environment `release` refuses the job

### Requirement: Signing secrets only in the release environment
The signing secrets (SIGNING_PFX_BASE64, SIGNING_PFX_PASSWORD) SHALL exist only as secrets of the environment `release`, not as repository secrets.

#### Scenario: Workflow in a branch reads the secret
- **WHEN** a workflow outside the environment `release` references SIGNING_PFX_BASE64
- **THEN** the value is empty

### Requirement: Approval for workflows of outside contributors
Workflows triggered by pull requests from forks SHALL need the maintainer's approval for all outside contributors before they run, and they SHALL get no secrets and a read-only token.

#### Scenario: Pull request from a fork
- **WHEN** an outside contributor opens a pull request from a fork
- **THEN** CI waits for the maintainer's approval and then runs without secrets
