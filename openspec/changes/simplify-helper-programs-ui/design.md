## Context
add-allowed-child-processes is implemented and passed UAT (29/29). The behaviour is right, the wizard layout is not: the installer must find a combo box, change it, open a second window and finish the wizard before learning mode works.

## Goals / Non-Goals
- Goal: one place per application for main application and helper programs, visible without searching.
- Non-goal: changes to service, JobMonitor, apps.json v2, command line, verify.

## Decisions

### D1 Mode follows the list (accepted 30.11.2026)
The combo box "Other programs" goes away.
- Empty list → mode `blocked` (default, as today).
- At least one entry → mode `allowlist`.
- "All allowed (unsafe)" becomes a check box below the list, with the existing confirmation.
apps.json keeps the field `childProcesses`; only the wizard derives it.

### D2 Learning mode without a second wizard pass (accepted 30.11.2026)
Learning mode needs the application approved, because the service must really start it.
Proposal: "Learn…" first saves the current application (same steps as "Next" for this one application: apps.json, protection, shortcut, verify), then starts learning mode. If saving fails, learning mode does not start and the error is shown in the protection section.
Alternative: keep the button disabled until the application is saved, with the hint why. Simpler, but needs the second pass again.
Implemented (task 2.3): "Learn…" runs the apply steps for this one application (engine `SaveApp`: apps.json, protection, shortcut, service; the other approved applications and the operators stay unchanged). It does not run `verify` separately; the wizard runs it at the end as before, and `verify` can be run at any time.

### D3 Layout
Step 1, section "Protection for <application>", below data folder and registry key:
- Heading "Helper programs", one line of explanation: "<application> may start only these programs. The service ends all others."
- Buttons "Add EXE…", "Learn…", "Remove", "Update checksum".
- List with columns Program, Verification, State (as in the former dialog).
- Warnings (unsigned, shell confirmation, writable folder) inline under the list.
docs/ui-designs/Main is updated (done with this change); Helpers.dc.html is retired, Learn and LearnResult return to Main.

## Risks
- Step 1 gets longer. Mitigation: the list area collapses to one line "No helper programs (all blocked)" when empty.
- D2 writes protection changes before the wizard is finished. Cancelling the wizard afterwards must not leave a half-approved application: "Cancel" keeps what "Learn…" saved, and the summary says so.

### D4 Verification report lists what is approved
Today the report only shows deviations for helper programs; a passed report does not say which programs are approved. The report gets a section "Approved applications and helper programs" (docs/ui-designs/Verify): per application the main EXE with AppId, role "Main application, shortcut", verification type and state; below it every helper program with path, verification type and state, or "No helper programs: all other programs blocked", or the note for "All other programs allowed". The JSON report gets the same data under a new key `applications`; existing keys stay unchanged.

### D5 Test applications prove the protection
The protection is tested automatically and completely on the test VM with a main test application and helper test applications that try to reach exactly what AppStart protects:
- AppStart.TestApp (main application): admin rights, protected data folder (read/write), protected registry key (read/write), start of an allowed helper, start of a non-allowed program, start of a shell.
- AppStart.TestHelper (allowed helper, signed or SHA-256): the same access probes, reported back to the TestApp, plus starting a grandchild (must be ended).
- AppStart.TestHelper.Blocked (second helper, never on the list): must be ended before it can write its probe marker.
Every probe writes a machine-readable result (JSON) next to its UI output, so the e2e scripts assert results, not screenshots. Each probe is run twice: through AppStart (expected: access granted, or ended for non-allowed programs) and directly as the operator (expected: access denied). This proves both sides: the application works, and the operator cannot bypass the protection.

### D6 Automatic UI tests on the test VM
All scenarios run without manual clicks on the test VM (Windows 11, VMware Workstation) through tests/e2e/Invoke-Uat.ps1 and the scheduled task "AppStartUAT". The wizard runs as administrator, the TestApp in the interactive session of the real operator account `appstart-user`; both are driven through UI Automation (AutomationIds on every button and list). UI Automation reads texts, so no screenshots are needed for the verdict (screenshots of the operator session came out empty in the last UAT).
Limit: the operator session must be logged on (auto-logon of the test account on the VM). On a production PC the same suite is not run, because it creates accounts and changes protection; there `verify` and the report are the check.

### D7 Test setup (accepted 30.11.2026; technical details confirmed in spike 5.0)
Three levels:
1. **GitHub-hosted runner (windows-latest), every push and PR:** build, unit tests, WPF render and ViewModel tests, probe library with fakes, OpenSpec validation. As today.
2. **Self-hosted runner on the test VM (Windows 11, VMware Workstation), only as final release test:** full e2e with UI Automation (wizard, learning mode, TestApp/TestHelper probes in the operator session, verify report). It runs only in the release workflow, triggered by a release tag `v*.*.*` (or by hand via `workflow_dispatch` by the maintainer for a dry run), never on pull requests and never on ordinary pushes. The release is published only if this job passes: it is a precondition for building and publishing the release, not an optional extra.
3. **Optional second VM (Windows 10):** project.md promises Windows 10 and 11. Same suite, same release gate.

Test VM (decided 30.11.2026): a dedicated clone of the dev VM t-win-dev, never the dev VM itself, because the gate reverts the test VM to its snapshot before every run. Runner account: the auto-logon account trosin. Setup: tests/e2e/Install-TestVmRunner.ps1 (runner in `C:ctions-runner`, task AppStartRunner at logon, task AppStartUAT on the runner checkout).
Runner on the VM: runs in the interactive session of an auto-logon account, not as a Windows service, otherwise UI Automation sees no windows. The VM cannot reset itself to its snapshot while the runner runs on it, so the reset comes from outside: a separate job on a self-hosted runner on the VMware Workstation host PC (label `appstart-vm-host`) reverts the VM to its snapshot with `vmrun revertToSnapshot` and starts it with `vmrun start` before the test job. The host runner needs no secrets: vmrun works on the local .vmx file (path and snapshot name as variables of the environment `release-vm`).

Security (not negotiable): the repository is public. The self-hosted runner SHALL NOT run for any pull request, neither from forks nor from branches of the repository, and not for pushes. Measures:
- The release workflow has no `pull_request`, `pull_request_target` or `push` (branch) trigger; only `push: tags: v*.*.*` and `workflow_dispatch`.
- The jobs on the self-hosted runner use a protected environment `release-vm` with required approval by the maintainer and tags restricted to `v*.*.*`.
- The runner is registered for this repository only. Runner groups that restrict a runner to one workflow exist only for organizations; the repository belongs to a personal account, so the measures above (no PR or branch trigger, environment `release-vm` with approval, CI guard) carry this alone. If the repository moves to an organization, add a runner group allowed only for release.yml.
- CI (ci.yml) never uses the label of the self-hosted runner; a check in CI fails if any workflow other than release.yml references it.
Open, to confirm in spike 5.0: whether level-2 parts without UI (service install, operator probes via CreateProcessWithLogonW) also run on the GitHub-hosted runner, to catch more before the release run.

### D8 Repository hardening: only the maintainer releases (accepted 30.11.2026)
State on 30.11.2026 (read via API): release.yml starts only on tag `v*.*.*` or by hand; CI uses `pull_request` (not `pull_request_target`), so forks get no secrets; ruleset "solo-maintainer-main" protects main (PR, squash, required checks, no deletion or force push, bypass only for admins). Not readable from the session: collaborators, Actions settings, environments, secrets, runners.
Gaps: tags are not protected; signing secrets are repository secrets; the release job needs no approval.
Measures (settings in GitHub, done by the maintainer; workflow change in release.yml):
- Tag ruleset "release-tags": target tag, include `refs/tags/v*`, rules creation, update and deletion restricted, bypass only for the repository admin role.
- Environment `release`: required reviewer = maintainer, deployment refs restricted to tags `v*`, "prevent self-review" off (solo maintainer). The release job and the VM jobs (D7, environment `release-vm`, same rules) use it.
- Move SIGNING_PFX_BASE64 and SIGNING_PFX_PASSWORD from repository secrets to environment secrets of `release`; delete the repository secrets.
- Settings › Actions › General: "Require approval for all outside collaborators"; default workflow permissions read-only.
- Check collaborators: only the maintainer has write or admin.
