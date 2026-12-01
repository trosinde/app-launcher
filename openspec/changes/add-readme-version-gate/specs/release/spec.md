## ADDED Requirements

### Requirement: README names the released version
For a regular release tag `vX.Y.Z` the release workflow SHALL check, before the build starts, that the version line of the README names exactly `vX.Y.Z`, and SHALL fail otherwise with a message that names the expected and the found version. Prerelease tags SHALL NOT be checked. CI SHALL check on every change that the README contains exactly one version line in the expected format.

#### Scenario: README not updated
- **WHEN** the maintainer pushes tag v0.6.3 and the README still names v0.6.2
- **THEN** the release run fails before the build with "README names v0.6.2, expected v0.6.3", and nothing is built, signed or published

#### Scenario: README updated
- **WHEN** the README names v0.6.3 and the maintainer pushes tag v0.6.3
- **THEN** the check passes and the release continues

#### Scenario: Prerelease
- **WHEN** the maintainer pushes tag v0.6.3-rc.1
- **THEN** the README version is not checked

#### Scenario: Version line missing or duplicated
- **WHEN** a change removes the version line from the README or adds a second one
- **THEN** CI fails
