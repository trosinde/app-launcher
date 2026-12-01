## MODIFIED Requirements

### Requirement: Installer hooks without user interface
The install hook of the package SHALL register and start the service, the uninstall hook SHALL remove AppStart completely as described in "Complete uninstallation in one step". The uninstall hook SHALL run only when AppStart is uninstalled, not when an older version is replaced by an update. Both hooks SHALL run as LocalSystem, independent of how the installation was started, and SHALL NOT show a user interface. The build SHALL fail if the MSI does not have this form.

#### Scenario: Update keeps the setup
- **WHEN** a new MSI is installed over an installation that has been set up
- **THEN** apps.json, accounts, group, profiles, shortcuts, permissions, verification reports and the event source remain unchanged and the service runs in the new version

#### Scenario: Update from a package built before this change
- **WHEN** a new MSI is installed over an installation whose package still runs the uninstall hook during updates
- **THEN** after the update the service runs in the new version, the Start menu entries exist and apps.json, accounts, group, shortcuts and permissions are unchanged

#### Scenario: MSI form checked
- **WHEN** the release build produces the MSI
- **THEN** the uninstall hook has the condition (REMOVE="ALL") AND NOT UPGRADINGPRODUCTCODE, install and uninstall hook do not impersonate, and otherwise the build fails

## ADDED Requirements

### Requirement: Complete uninstallation in one step
Uninstalling AppStart SHALL need exactly one action: "Settings → Apps → Installed apps → AppStart → Uninstall", `msiexec /x` (as administrator, as SYSTEM or from a non-elevated prompt with UAC) or `AppStart.Setup.exe uninstall`. Afterwards no trace of AppStart SHALL remain, as listed in "What the uninstallation removes".

#### Scenario: Uninstall via Settings
- **WHEN** an administrator uninstalls AppStart under Settings → Apps → Installed apps and confirms the UAC prompt
- **THEN** the state of the computer matches the state before the installation of AppStart, apart from the operators' own changes to their applications

#### Scenario: Uninstall via msiexec
- **WHEN** `msiexec /x <ProductCode> /qn` runs as administrator, as SYSTEM, or non-elevated with UAC elevation, without running AppStart.Setup.exe before
- **THEN** original shortcuts and permissions are restored and accounts, group, profiles, user rights entries, data, event source, Start menu folder, service, program folder and uninstall entries are removed

#### Scenario: Uninstall via the command line
- **WHEN** the service technician runs `AppStart.Setup.exe uninstall` in an elevated prompt
- **THEN** the command prints one result line per step, starts the uninstallation of the program and AppStart is removed completely

### Requirement: What the uninstallation removes
The uninstallation SHALL restore original shortcuts and the permissions of data folders and registry keys, end the programs and sessions of the accounts it deletes, delete appstart-app, appstart-user (if setup created it), the group AppStart Users, their user rights entries and profiles, and remove C:\ProgramData\AppStart, the event source, the Start menu folder, the service, C:\Program Files\AppStart, the uninstall entries and the Velopack logs.

#### Scenario: Running application
- **WHEN** an operator still has an approved application open during the uninstallation
- **THEN** the application is closed and the profile of appstart-app is deleted

#### Scenario: Operator account still in use
- **WHEN** setup created appstart-user and appstart-user is signed in or still has programs running during the uninstallation
- **THEN** its programs are ended, its sessions are signed out, and its profile and account are deleted

### Requirement: Failed uninstallation keeps what a second attempt needs
If a step of the uninstallation fails, AppStart SHALL keep everything needed for a second attempt and report the failure. An uninstall hook started without administrator rights SHALL change nothing.

#### Scenario: Restoring fails
- **WHEN** a permission or a shortcut cannot be restored or an account cannot be deleted
- **THEN** setup-state.json and the shortcut backups in C:\ProgramData\AppStart are kept, event 1501 names the failed steps, the event source stays, `AppStart.Setup.exe uninstall` ends with exit code 1 and does not uninstall the program

#### Scenario: Profile in use
- **WHEN** the profile of an account cannot be deleted because files in it are in use
- **THEN** the result line and event 1501 name the programs that hold files in the profile (name and process ID) and whether the registry of the account is still loaded

#### Scenario: Hook without administrator rights
- **WHEN** an operator starts `AppStart.Service.exe --veloapp-uninstall` by hand
- **THEN** nothing is changed, the service keeps running and event 1500 is written

### Requirement: Profile held only by Windows
If a profile cannot be deleted only because Windows itself holds its registry (no program other than the System and Registry processes holds files in it), the uninstallation SHALL delete the account anyway, SHALL have the profile deleted at the next restart by a one-time startup task running as SYSTEM that removes itself afterwards, and SHALL report this as a note in the result line. The step SHALL count as successful.

#### Scenario: Windows service keeps the registry of appstart-user loaded
- **WHEN** a Windows service keeps keys of the registry of appstart-user open after its programs ended, so that its profile cannot be deleted
- **THEN** the account is deleted, the result line notes that the profile is deleted at the next restart, and after the restart the profile and the startup task are gone

#### Scenario: A program holds the profile
- **WHEN** a program other than the System and Registry processes holds files in the profile
- **THEN** the step fails as in "Profile in use" and nothing is scheduled
