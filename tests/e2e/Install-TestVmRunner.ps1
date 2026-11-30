#Requires -RunAsAdministrator
<#
  Sets up the self-hosted GitHub Actions runner "appstart-test-vm" on the dedicated TEST VM (a clone of the
  dev VM, simplify-helper-programs-ui D7). Never on the dev VM: the release gate reverts the test VM to its
  snapshot before every run.

  What it does (idempotent):
  1. PowerShell 7 (pwsh) via winget, if missing (release.yml and the scheduled task AppStartUAT use it).
  2. Runner in C:\actions-runner: only SYSTEM, Administrators and the runner account may write (admin code
     must not run from a folder operators can write to, project.md).
  3. Registers the runner for the repository with the label appstart-test-vm (token from GitHub, valid 1 h:
     Settings > Actions > Runners > New self-hosted runner). NOT as a Windows service: the runner must run in
     the interactive session, otherwise UI Automation sees no windows (D6).
  4. Scheduled task "AppStartRunner": starts run.cmd at logon of the runner account, in its session.
  5. Scheduled task "AppStartUAT" (elevated, no UAC prompt) pointing to the runner's checkout of
     tests\e2e\Invoke-Uat.ps1, so the release job always runs the scripts of the tag it tests.

  Not done here (needs your password): auto-logon of the runner account. Use Sysinternals Autologon
  (stores the password as LSA secret, not in plain text): autologon64.exe <user> <domain> <password>
  or start it and enter the password. Then take the snapshot (powered off or logged on) that the gate
  reverts to, and set TEST_VM_VMX / TEST_VM_SNAPSHOT in the environment release-vm.

    .\Install-TestVmRunner.ps1 -Token <registration token>
#>
param(
    [Parameter(Mandatory)] [string] $Token,
    [string] $RepoUrl = 'https://github.com/trosinde/app-launcher',
    [string] $RunnerName = $env:COMPUTERNAME,
    [string] $RunnerUser = "$env:USERDOMAIN\$env:USERNAME",
    [string] $RunnerDir = 'C:\actions-runner'
)
$ErrorActionPreference = 'Stop'

# ------------------------------------------------------------------ 1. PowerShell 7
if (-not (Get-Command pwsh -ErrorAction SilentlyContinue)) {
    Write-Host 'Installing PowerShell 7 ...'
    winget install --id Microsoft.PowerShell --exact --silent --accept-package-agreements --accept-source-agreements --scope machine
    if ($LASTEXITCODE -ne 0) { throw "winget failed ($LASTEXITCODE)." }
    $env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
}
$pwsh = (Get-Command pwsh).Source

# ------------------------------------------------------------------ 2. runner folder and download
New-Item -ItemType Directory -Force $RunnerDir | Out-Null
$sid = (New-Object Security.Principal.NTAccount($RunnerUser)).Translate([Security.Principal.SecurityIdentifier]).Value
$acl = New-Object System.Security.AccessControl.DirectorySecurity
$acl.SetSecurityDescriptorSddlForm("O:BAG:SYD:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;FA;;;$sid)")
Set-Acl -Path $RunnerDir -AclObject $acl

if (-not (Test-Path (Join-Path $RunnerDir 'config.cmd'))) {
    $release = Invoke-RestMethod 'https://api.github.com/repos/actions/runner/releases/latest' -Headers @{ 'User-Agent' = 'appstart-runner-setup' }
    $asset = $release.assets | Where-Object { $_.name -like 'actions-runner-win-x64-*.zip' } | Select-Object -First 1
    if (-not $asset) { throw 'Runner package win-x64 not found in the latest release.' }
    $zip = Join-Path $env:TEMP $asset.name
    Write-Host "Downloading $($asset.name) ..."
    Invoke-WebRequest $asset.browser_download_url -OutFile $zip -UseBasicParsing
    # The release notes carry the SHA-256 of every package; check it before unpacking.
    $hash = (Get-FileHash $zip -Algorithm SHA256).Hash
    if ($release.body -notmatch [regex]::Escape($hash.ToLowerInvariant())) { throw "SHA-256 of $($asset.name) ($hash) not found in the release notes." }
    Expand-Archive $zip -DestinationPath $RunnerDir -Force
    Remove-Item $zip -Force
}

# ------------------------------------------------------------------ 3. register (no service)
if (-not (Test-Path (Join-Path $RunnerDir '.runner'))) {
    Push-Location $RunnerDir
    try {
        & .\config.cmd --unattended --url $RepoUrl --token $Token --name $RunnerName `
            --labels 'appstart-test-vm' --work '_work' --replace
        if ($LASTEXITCODE -ne 0) { throw "config.cmd failed ($LASTEXITCODE)." }
    } finally { Pop-Location }
} else { Write-Host 'Runner already registered.' }

# ------------------------------------------------------------------ 4. start at logon, in the interactive session
$action = New-ScheduledTaskAction -Execute (Join-Path $RunnerDir 'run.cmd') -WorkingDirectory $RunnerDir
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $RunnerUser
$principal = New-ScheduledTaskPrincipal -UserId $RunnerUser -LogonType Interactive -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -AllowStartIfOnBatteries -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
Register-ScheduledTask -TaskName 'AppStartRunner' -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
Write-Host "Scheduled task AppStartRunner: run.cmd at logon of $RunnerUser (not elevated, interactive)."

# ------------------------------------------------------------------ 5. AppStartUAT on the runner's checkout
# Same task Invoke-Uat.ps1 registers itself, but on the stable checkout path of the runner, so the release
# job runs the e2e scripts of the tag it checked out (path exists after the first job).
$uat = Join-Path $RunnerDir '_work\app-launcher\app-launcher\tests\e2e\Invoke-Uat.ps1'
$action = New-ScheduledTaskAction -Execute $pwsh -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$uat`" -FromRequest" -WorkingDirectory (Split-Path $uat)
$principal = New-ScheduledTaskPrincipal -UserId $RunnerUser -LogonType Interactive -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit (New-TimeSpan -Hours 2) -MultipleInstances IgnoreNew -AllowStartIfOnBatteries
Register-ScheduledTask -TaskName 'AppStartUAT' -Action $action -Principal $principal -Settings $settings -Force | Out-Null
Write-Host "Scheduled task AppStartUAT: $uat (elevated, interactive)."

$autologon = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon').AutoAdminLogon
if ($autologon -ne '1') { Write-Warning "Auto-logon is not set up. Set it with Sysinternals Autologon for $RunnerUser, then restart." }
Write-Host 'Done. Restart the VM, check that the runner is "Idle" under Settings > Actions > Runners, then take the snapshot.'
