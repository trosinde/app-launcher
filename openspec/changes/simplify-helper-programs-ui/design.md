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

### D7 Test setup (revised 30.11.2026)
Two places, no more:
1. **GitHub-hosted runner (windows-latest), every push and PR:** build, unit tests, WPF render and ViewModel tests, probe library with fakes, OpenSpec validation, runner guard.
2. **One dedicated test VM (Windows 11 Pro, VMware Workstation), only for releases:** full e2e with UI Automation. The dev VM is never used for this; development and testing stay separate machines.

Release flow (release.yml), three jobs:
1. `build` (GitHub-hosted, environment `release` with maintainer approval): build, test and sign once; upload the packages.
2. `e2e-vm` (self-hosted runner `appstart-test-vm` on the test VM, environment `release-vm`, tags only): download exactly these packages, check them against SHA256SUMS.txt and the signature, run the suites, power the VM off.
3. `publish` (GitHub-hosted): only if `e2e-vm` passed (and not a dry run), create the GitHub release from the same packages.
What is tested is what is shipped.

Starting and resetting the test VM: by hand. For a release the maintainer starts the VM; `e2e-vm` waits in the queue until the runner is online (GitHub keeps a queued job up to 24 h). The VM disk is "Independent, Nonpersistent": the power off at the end of the job discards every change, so the next start is clean. No runner and no automation on the host PC. Updating the base image: disk back to "Persistent", update, shut down, "Nonpersistent" again. The runner is registered with `--disableupdate` for that reason.
Runner on the VM: runs in the interactive session of an auto-logon admin account (not as a Windows service, otherwise UI Automation sees no windows); setup tests/e2e/Install-TestVmRunner.ps1. A self-signed signing certificate is trusted once in the base image (`-TrustCertificate`).
One-time setup of the base image may run remotely from the dev VM (revised 30.11.2026): the maintainer enables WinRM on the test VM, restricted by firewall to the dev VM's address; the dev VM lists only the test VM in its WinRM TrustedHosts. Install-TestVmRunner.ps1 then runs on the test VM via `Invoke-Command`. Nothing is installed on the dev VM. At the end WinRM is disabled on the test VM again (service stopped and disabled, firewall rule off) and the entry is removed from TrustedHosts, before the disk is set to "Nonpersistent", so the base image has no remote access.
Maintenance access (revised 01.12.2026, maintainer decision): the base image keeps an SSH server for maintenance from the dev VM (certificate imports, base image updates), replacing the WinRM procedure above. `sshd` starts automatically; the firewall rule `AppStart-SSH-DevVM` allows port 22 only from the dev VM's address (192.168.100.231), the OpenSSH default rule is disabled; sign-in only with the key in `C:\ProgramData\ssh\administrators_authorized_keys` (private key on the dev VM under the maintainer's profile, `.ssh\appstart-testvm`). Accepted risk: whoever controls the dev VM can change the test VM and thereby the release gate; the gate still tests only packages built and signed by the GitHub-hosted build job (SHA256SUMS and signature check), and publishing still needs the maintainer's approval. Changes over SSH persist only while the disk is "Persistent".
Result (01.12.2026, task 5.0): test VM `TEST-VM` set up on 30.11.2026 (Windows 11 Pro 10.0.26200, runner without service in the auto-logon session, self-signed signing certificate trusted, WinRM removed again, disk Nonpersistent). The first green run is release run 46535620868 for tag v0.5.1-rc.6 (Acceptance 30, ChildProcesses 29, Protection 67 PASS, 0 FAIL; protocol tests/e2e/uat/2026-12-01-release-rc6). It was a tag run, not a dry run: the environments `release` and `release-vm` only allow tags v*, so a `workflow_dispatch` from `main` cannot deploy; a dry run is dispatched on the tag ref. The candidates rc.1 to rc.5 found the account lockout by verify (change fix-admin-password-lockout) and four test script issues (Windows 11 26200 file dialog, signature reason, start error 14001).
Dropped: snapshot reset by a runner on the host (vmrun), Windows 10 VM (add later as a second VM with the same setup if needed).

Security (not negotiable): the repository is public. The self-hosted runner SHALL NOT run for any pull request, neither from forks nor from branches of the repository, and not for pushes. Measures:
- The release workflow has no `pull_request`, `pull_request_target` or `push` (branch) trigger; only `push: tags: v*.*.*` and `workflow_dispatch`.
- The job on the self-hosted runner uses the protected environment `release-vm`, restricted to tags `v*.*.*`; it runs only after the maintainer approved the `build` job (environment `release`).
- The runner is registered for this repository only. Runner groups that restrict a runner to one workflow exist only for organizations; the repository belongs to a personal account, so the measures above (no PR or branch trigger, environment `release-vm` with approval, CI guard) carry this alone. If the repository moves to an organization, add a runner group allowed only for release.yml.
- CI (ci.yml) never uses the label of the self-hosted runner; a check in CI fails if any workflow other than release.yml references it.

### D8 Repository hardening: only the maintainer releases (accepted 30.11.2026)
State on 30.11.2026 (read via API): release.yml starts only on tag `v*.*.*` or by hand; CI uses `pull_request` (not `pull_request_target`), so forks get no secrets; ruleset "solo-maintainer-main" protects main (PR, squash, required checks, no deletion or force push, bypass only for admins). Not readable from the session: collaborators, Actions settings, environments, secrets, runners.
Gaps: tags are not protected; signing secrets are repository secrets; the release job needs no approval.
Measures (settings in GitHub, done by the maintainer; workflow change in release.yml):
- Tag ruleset "release-tags": target tag, include `refs/tags/v*`, rules creation, update and deletion restricted, bypass only for the repository admin role.
- Environment `release`: required reviewer = maintainer, deployment refs restricted to tags `v*`, "prevent self-review" off (solo maintainer). The release job and the VM jobs (D7, environment `release-vm`, same rules) use it.
- Move SIGNING_PFX_BASE64 and SIGNING_PFX_PASSWORD from repository secrets to environment secrets of `release`; delete the repository secrets.
- Settings › Actions › General: "Require approval for all outside collaborators"; default workflow permissions read-only.
- Check collaborators: only the maintainer has write or admin.
