## ADDED Requirements

### Requirement: Administrators with password without account lockout
The check "Administrators with password" SHALL attempt the empty-password logon for an account at most once per password change. verify SHALL store the result "has a password" per account SID with the time the password was last set and SHALL use the stored result instead of a logon while that time is unchanged (tolerance 2 seconds, Windows reports the password age in whole seconds). Every enabled administrator, including appstart-app, SHALL stay subject to the check. Results other than "has a password" SHALL NOT be stored. verify SHALL use the stored results only if only SYSTEM, Administrators and TrustedInstaller can change the file and its folder; otherwise, and if the file is missing or invalid, it SHALL check every account again.

#### Scenario: Repeated verify
- **WHEN** verify runs 20 times in a row and no administrator's password changed
- **THEN** each administrator with a password has at most one failed logon from verify and no account is locked out

#### Scenario: Password reset to empty
- **WHEN** the password of appstart-app (or any administrator) is set to empty after a passed check
- **THEN** the next verify checks this account again, reports "Administrators with password" as failed with the account name and returns an exit code other than 0

#### Scenario: Result not determinable
- **WHEN** the logon of an account fails with an error that does not prove a password (e.g. account locked out)
- **THEN** verify reports the account as not checkable, stores nothing for it and checks it again on the next run

#### Scenario: Stored results writable by others
- **WHEN** an account other than SYSTEM, Administrators or TrustedInstaller can change the file with the stored results or its folder
- **THEN** verify ignores the stored results and checks every administrator again

#### Scenario: Uninstall
- **WHEN** AppStart is uninstalled
- **THEN** the file with the stored results is removed together with the configuration
