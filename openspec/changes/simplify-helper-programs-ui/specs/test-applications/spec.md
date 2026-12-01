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

### Requirement: Probe result file
Every run of a test application SHALL write one new JSON result file (schema `appstart-probes/1`) with the program, the run, the process identity, whether it runs through AppStart and why, start and end time, and one entry per probe.

#### Scenario: Content of the result file
- **WHEN** a test application finishes a run
- **THEN** the file names the process identity (account, SID, Administrators in the token, token elevation, process, session, parent process), "through AppStart" detected by the application account `appstart-app` with the reason, and per probe its name, expected outcomes, actual outcome (granted, denied, started, ended, blocked, missing, error), access granted, as expected, detail, error and timestamp

#### Scenario: Default location
- **WHEN** a test application runs without `--out` or `--out-dir`
- **THEN** it writes the file to `%ProgramData%\AppStartProbes` with a name unique per run, so the application account and the operator can both write their own file there

### Requirement: Helper results and cleanup
A started TestHelper or TestHelper.Blocked SHALL be told the path of its result file, and the TestApp SHALL read the TestHelper's file and include it in its own result. The probes SHALL never create the data folder or the registry key, and SHALL remove what they wrote.

#### Scenario: Probes leave nothing behind
- **WHEN** the data and registry probes ran with write access
- **THEN** the data folder and the registry key contain nothing the probes wrote, and neither was created by a probe

#### Scenario: Result of the allowed helper
- **WHEN** the TestApp runs the probe start-helper through AppStart
- **THEN** its result file contains the result file of the TestHelper, and the probe is as expected only if the TestHelper ran and all its probes are as expected

#### Scenario: Probe marker first
- **WHEN** TestHelper.Blocked starts
- **THEN** its first action is writing its result file (the probe marker), before any other probe

#### Scenario: Marker written through AppStart
- **WHEN** the TestApp runs the probe start-blocked through AppStart and the result file of TestHelper.Blocked exists afterwards
- **THEN** the probe is not as expected, whatever the exit code

#### Scenario: Missing target
- **WHEN** the data folder or the registry key does not exist
- **THEN** the probe reports missing and is not as expected, and nothing is created

### Requirement: Probe mode without UI
The three test applications SHALL accept the same command line `[--probe all|<name>[,<name>...]] [--out <file> | --out-dir <folder>]`. The TestApp SHALL run the probes without a window and without its admin check when `--probe` is given; the helpers SHALL always probe. The exit code SHALL be 0 when the result file was written, 2 for an invalid command line (no file) and 3 when the result file could not be written; the verdict SHALL be in the file only.

#### Scenario: Operator runs the probes directly
- **WHEN** the e2e suite runs `AppStart.TestApp.exe --probe all --out <file>` as operator (with `__COMPAT_LAYER=RunAsInvoker`, because the manifest demands elevation)
- **THEN** the TestApp shows no window, writes the result file and ends with exit code 0

#### Scenario: Invalid command line
- **WHEN** a test application is started with an unknown probe or option
- **THEN** it ends with exit code 2 and writes no result file

### Requirement: Probe buttons in the TestApp
The TestApp SHALL show the probes in a card "Probes" with one button for all probes and one per group (admin rights, data folder, registry key, allowed helper, blocked helper, shell), and a row per probe of the TestApp and of the TestHelper with result, expected value and the badge "As expected" or "Not as expected". Every button, the probe list, every row text and the status line SHALL have an AutomationId. Each click SHALL write one result file, and the status line SHALL name it.

#### Scenario: Button run
- **WHEN** the suite invokes the button with the AutomationId ProbeAllButton
- **THEN** the rows Probe.<name>.Value and Probe.<name>.Badge show the results of the result file named in ProbeStatus

### Requirement: Probe library tested with fakes
The probes SHALL be one library shared by the three test applications, with file system, registry, process start and identity behind interfaces, and SHALL have unit tests with fakes that never touch the real data folder, registry key or processes.

#### Scenario: Unit tests in CI
- **WHEN** CI runs the unit tests on windows-latest
- **THEN** the expected values through AppStart and directly, the result file schema, the marker order and the command line are checked without access to the machine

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
