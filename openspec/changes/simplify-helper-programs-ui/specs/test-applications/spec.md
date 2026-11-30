## ADDED Requirements

### Requirement: Test applications for the protection
The repository SHALL contain a main test application (AppStart.TestApp), an allowed helper test application (AppStart.TestHelper) and a never-allowed helper test application (AppStart.TestHelper.Blocked). Each SHALL probe admin rights, read and write access to the protected data folder and registry key, and the start of further programs, and SHALL write a machine-readable result file for every run.

#### Scenario: Main application through AppStart
- **WHEN** the TestApp is started through its AppStart shortcut
- **THEN** its result file shows admin rights and read and write access to data folder and registry key

#### Scenario: Operator directly
- **WHEN** the operator runs the same probes directly, without AppStart
- **THEN** the result file shows no admin rights and access denied for data folder and registry key

#### Scenario: Allowed helper program
- **WHEN** the TestApp starts the TestHelper and it is on the list
- **THEN** the TestHelper runs with admin rights and its result file shows access to data folder and registry key

#### Scenario: Never-allowed helper program
- **WHEN** the TestApp starts TestHelper.Blocked
- **THEN** the service ends it, its probe marker is not written and event 1206 names it

#### Scenario: Grandchild
- **WHEN** the TestHelper starts cmd.exe
- **THEN** the service ends cmd.exe

### Requirement: Automated end-to-end test of the protection
The e2e suite SHALL run every probe of every test application both through AppStart and directly as operator on the test VM, SHALL assert the result files automatically and SHALL write a protocol under tests/e2e/uat.

#### Scenario: Complete run
- **WHEN** Invoke-Uat.ps1 runs the protection suite
- **THEN** every probe result matches its expected value and the protocol lists each one as PASS or FAIL

### Requirement: Automated UI tests
The e2e suite SHALL drive the user interfaces through UI Automation, without manual clicks: the setup wizard (add main application, add helper by file dialog, learning mode, finish), the TestApp buttons in the operator session, and SHALL read the shown results from the UI as well as from the result files.

#### Scenario: Wizard by UI Automation
- **WHEN** the suite adds the TestApp in the wizard, adds the TestHelper through "Add EXE…" and finishes
- **THEN** apps.json contains the TestApp with the TestHelper in allowedChildren, and only the TestApp has a shortcut

#### Scenario: Learning mode by UI Automation
- **WHEN** the suite clicks "Learn…" for the TestApp before finishing the wizard, starts the TestApp through its shortcut, triggers the TestHelper and ends learning mode
- **THEN** the suggestions dialog lists the TestHelper, and after "Apply" it appears in the inline helper list

#### Scenario: Operator session
- **WHEN** the suite clicks the probe buttons of the TestApp in the session of the operator account
- **THEN** the results shown in the TestApp match the result files and the expected values

### Requirement: Release gate on the test VM
The full e2e suite with UI SHALL run on the self-hosted test VM only in the release workflow, triggered by a release tag or by the maintainer by hand, and SHALL be a precondition for publishing the release. The self-hosted runner SHALL never run for pull requests or ordinary pushes.

#### Scenario: Release with passing e2e
- **WHEN** the maintainer pushes the tag v0.6.0 and the e2e job on the test VM passes
- **THEN** the release workflow builds and publishes the release

#### Scenario: Release with failing e2e
- **WHEN** the e2e job on the test VM fails for the tag v0.6.0
- **THEN** no release is published

#### Scenario: Pull request
- **WHEN** anyone opens or updates a pull request, from a fork or from a branch of the repository
- **THEN** no job runs on the self-hosted runner

#### Scenario: Workflow referencing the runner
- **WHEN** a workflow other than release.yml references the label of the self-hosted runner
- **THEN** CI fails with the name of that workflow
