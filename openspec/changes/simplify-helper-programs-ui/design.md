## Context
add-allowed-child-processes is implemented and passed UAT (29/29). The behaviour is right, the wizard layout is not: the installer must find a combo box, change it, open a second window and finish the wizard before learning mode works.

## Goals / Non-Goals
- Goal: one place per application for main application and helper programs, visible without searching.
- Non-goal: changes to service, JobMonitor, apps.json v2, command line, verify.

## Decisions

### D1 Mode follows the list (proposed, to be confirmed)
The combo box "Other programs" goes away.
- Empty list → mode `blocked` (default, as today).
- At least one entry → mode `allowlist`.
- "All allowed (unsafe)" becomes a check box below the list, with the existing confirmation.
apps.json keeps the field `childProcesses`; only the wizard derives it.

### D2 Learning mode without a second wizard pass (OPEN)
Learning mode needs the application approved, because the service must really start it.
Proposal: "Learn…" first saves the current application (same steps as "Next" for this one application: apps.json, protection, shortcut, verify), then starts learning mode. If saving fails, learning mode does not start and the error is shown in the protection section.
Alternative: keep the button disabled until the application is saved, with the hint why. Simpler, but needs the second pass again.

### D3 Layout
Step 1, section "Protection for <application>", below data folder and registry key:
- Heading "Helper programs", one line of explanation: "<application> may start only these programs. The service ends all others."
- Buttons "Add EXE…", "Learn…", "Remove", "Update checksum".
- List with columns Program, Verification, State (as in the former dialog).
- Warnings (unsigned, shell confirmation, writable folder) inline under the list.
docs/ui-designs/Main is updated first; Helpers.dc.html is retired.

## Risks
- Step 1 gets longer. Mitigation: the list area collapses to one line "No helper programs (all blocked)" when empty.
- D2 writes protection changes before the wizard is finished. Cancelling the wizard afterwards must not leave a half-approved application: "Cancel" keeps what "Learn…" saved, and the summary says so.
