## ADDED Requirements

### Requirement: Applications and helper programs in the report
The verification report SHALL contain a section "Approved applications and helper programs" that lists every approved application with AppId, main EXE, role "Main application, shortcut", verification type and state, and below it every allowed helper program with path, verification type and state.

#### Scenario: Passed report with helper programs
- **WHEN** application A has Export.exe and Updater.exe as allowed helper programs and verify passes
- **THEN** the report lists application A as main application and Export.exe and Updater.exe as helper programs, each with verification type and state OK

#### Scenario: Application without helper programs
- **WHEN** application B has no helper programs
- **THEN** the report lists application B with "No helper programs: all other programs blocked"

#### Scenario: All other programs allowed
- **WHEN** application C has childProcesses all
- **THEN** the report lists application C with "All other programs allowed"

#### Scenario: Modified helper program in the list
- **WHEN** the SHA-256 of Updater.exe no longer matches
- **THEN** the list shows Updater.exe with state Deviation and the check "Helper programs per app" reports the deviation as today

### Requirement: Applications and helper programs in the JSON report
The JSON report SHALL carry the same list under the new key `applications`; existing keys SHALL stay unchanged.

#### Scenario: JSON report
- **WHEN** verify writes the JSON report
- **THEN** `applications` contains one entry per application with its helper programs, and all previous keys are present unchanged
