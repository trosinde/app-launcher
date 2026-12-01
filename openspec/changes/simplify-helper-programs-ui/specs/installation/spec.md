## MODIFIED Requirements

### Requirement: Other programs in the wizard
The wizard SHALL keep the main application selection as it is (step 1, "Add EXE…") and SHALL show, per application in the section "Protection for <application>", the list of allowed helper programs directly in the same view, with "Add EXE…" (file dialog), "Learn…", "Remove" and "Update checksum", according to docs/ui-designs/Main. Helper programs SHALL get no shortcut. An empty list SHALL mean mode blocked, a non-empty list mode allowlist. "All allowed (unsafe)" SHALL be a separate option that requires confirmation.

#### Scenario: Allow helper program via file dialog
- **WHEN** the installer adds application A, clicks "Add EXE…" under "Helper programs", selects Export.exe and finishes the wizard
- **THEN** application A is in apps.json with childProcesses allowlist and Export.exe in allowedChildren
- **AND** only application A has an AppStart shortcut

#### Scenario: No helper programs
- **WHEN** the installer adds application A and leaves the helper list empty
- **THEN** application A is in apps.json with childProcesses blocked

#### Scenario: Learning mode in the first pass
- **WHEN** the installer adds application A and clicks "Learn…" before finishing the wizard
- **THEN** the wizard saves application A, starts learning mode and, after it ends, shows the suggestions; the applied programs appear in the helper list

#### Scenario: Shell in the learning result
- **WHEN** the learning mode recording contains cmd.exe
- **THEN** the wizard shows cmd.exe marked and not selectable

#### Scenario: All allowed
- **WHEN** the installer chooses "All allowed (unsafe)"
- **THEN** the wizard requires a confirmation before it continues
