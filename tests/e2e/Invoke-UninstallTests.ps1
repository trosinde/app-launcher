#Requires -RunAsAdministrator
<#
  Uninstall tests (complete-uninstall, task 5.2). Only on the TEST VM, start from a snapshot without AppStart.
  Spec installation "Complete uninstallation in one step" and "Installer hooks without user interface".
    0. MSI form: uninstall hook only on a real uninstallation, hooks as LocalSystem; install + msiexec /x without
       setup leaves nothing behind (residue check against the snapshot before the installation)
  Then four times: install, set up (TestApp outside the package with data folder, registry key and a direct
  shortcut, appstart-user, learning mode, verification report), TestApp left running as appstart-app, uninstall,
  check that the state equals the snapshot before the installation:
    A. msiexec /x /qn as administrator, without AppStart.Setup.exe uninstall; before that an operator starts the
       uninstall hook by hand (nothing may change, event 1500)
    B. msiexec /x /qn as SYSTEM (software distribution)
    C. msiexec /x /qn from a NON-elevated process of this administrator (like Settings -> Apps; UAC is set to
       "elevate without prompting" for this case only and restored afterwards). Skipped with -SkipNonElevated.
    D. AppStart.Setup.exe uninstall (command line)
  Settings -> Apps with the real UAC prompt: MANUAL-TESTS.md M10.
  Output: <StageDir>\uninstall-run.txt, MSI logs uninstall-*.log
#>
param(
    [Parameter(Mandatory)] [string] $MsiPath,
    [string] $StageDir = $PSScriptRoot,
    [switch] $SkipNonElevated
)
$ErrorActionPreference = 'Stop'
$MsiPath = (Resolve-Path $MsiPath).Path
Start-Transcript -Path (Join-Path $StageDir 'uninstall-run.txt') -Force | Out-Null
. (Join-Path $PSScriptRoot 'E2E.Common.ps1')

$extTestAppDir = 'C:\Program Files\AppStartTestApp'
$extTestApp = Join-Path $extTestAppDir 'AppStart.TestApp.exe'
$directLnk = Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) 'AppStart TestApp direct.lnk'
$taskName = 'AppStartE2E-Uninstall'
$uacKey = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System'

function Install-AndSetUp([string] $case) {
    $code = Install-AppStartMsi $msiLocal (Join-Path $StageDir "uninstall-$case-install.log")
    Check "${case}: MSI installed" ($code -eq 0 -or $code -eq 3010) "exit $code"
    $r = Invoke-Setup @('add', '--exe', $extTestApp, '--data-dir', $TestDataDir, '--reg-key', $TestRegKeyCli, '--name', $TestAppName) -Quiet
    $pw = New-RandomPassword
    $r2 = Invoke-Setup @('add-user', '--name', 'appstart-user', '--password-stdin') $pw -Quiet
    $appId = Get-TestAppId $extTestApp
    $r3 = Invoke-Setup @('learn', 'start', '--app', $appId, '--minutes', '5') -Quiet
    $op = New-OperatorCredential 'appstart-user' $pw
    Start-Sleep -Seconds 3
    $t = Get-Date
    $l = Start-LauncherAs $op "--app $appId" ''
    $running = @(Wait-TestApp $t)
    $setUp = $r.Exit -eq 0 -and $r2.Exit -eq 0 -and $r3.Exit -eq 0 -and -not (Test-Path $directLnk) -and (Test-Path "$AppStartData\Reports") -and
        (Test-Path "$env:SystemDrive\Users\appstart-app") -and $running.Count -ge 1
    Check "${case}: set up (shortcut backed up, appstart-user, learning mode, report, profile of appstart-app, TestApp running)" $setUp "add=$($r.Exit) add-user=$($r2.Exit) learn=$($r3.Exit) launcher=$($l.Exit) running=$($running.Count)"
    return @{ Op = $op; AppId = $appId }
}

function Test-Removed([string] $case) {
    $profiles = @(Get-CimInstance Win32_UserProfile | Where-Object { (Split-Path $_.LocalPath -Leaf) -like 'appstart-*' } | ForEach-Object LocalPath)
    Check "${case}: program, service, product and Start menu folder removed" (-not (Get-AppStartProduct) -and -not (Get-Service AppStart -ErrorAction SilentlyContinue) -and -not (Test-Path $ProgDir) -and -not (Test-Path $StartMenuDir)) ''
    Check "${case}: accounts and group removed" (-not (Get-LocalUser appstart-app -ErrorAction SilentlyContinue) -and -not (Get-LocalUser appstart-user -ErrorAction SilentlyContinue) -and -not (Get-LocalGroup 'AppStart Users' -ErrorAction SilentlyContinue)) ''
    Check "${case}: profiles removed (folder and ProfileList)" ($profiles.Count -eq 0 -and -not (Test-Path "$env:SystemDrive\Users\appstart-app")) ($profiles -join ', ')
    Check "${case}: C:\ProgramData\AppStart and event source removed" (-not (Test-Path $AppStartData) -and -not [System.Diagnostics.EventLog]::SourceExists('AppStart')) ''
    Check "${case}: TestApp closed" (@(Get-TestAppProcesses).Count -eq 0) ''
    $lnkTarget = if (Test-Path $directLnk) { (New-Object -ComObject WScript.Shell).CreateShortcut($directLnk).TargetPath } else { '<missing>' }
    Check "${case}: original shortcut restored" ($lnkTarget -eq $extTestApp) $lnkTarget
    Check "${case}: permissions of data folder and registry key as before" (((Get-Sddl $TestDataDir) -replace 'AI', '') -eq ($dataSddl -replace 'AI', '') -and ((Get-Sddl $TestRegKey) -replace 'AI', '') -eq ($regSddl -replace 'AI', '')) ''
    $diff = Compare-SystemSnapshot $baseline (Get-SystemSnapshot)
    $diff | ForEach-Object { Write-Host "  RESIDUE $_" }
    Check "${case}: no residue (system snapshot equals the one before the installation)" ($diff.Count -eq 0) "$($diff.Count) difference(s)"
}

function Invoke-AsTask([string] $arguments, $principal, [int] $timeoutSec = 600) {
    # msiexec in another context (SYSTEM or non-elevated); returns LastTaskResult (= msiexec exit code), -1 on timeout.
    $action = New-ScheduledTaskAction -Execute "$env:SystemRoot\System32\msiexec.exe" -Argument $arguments
    Register-ScheduledTask -TaskName $taskName -Action $action -Principal $principal -Force | Out-Null
    try {
        Wait-MsiIdle
        Start-ScheduledTask -TaskName $taskName
        $deadline = (Get-Date).AddSeconds($timeoutSec)
        do { Start-Sleep -Seconds 2; $info = Get-ScheduledTaskInfo -TaskName $taskName; $state = (Get-ScheduledTask -TaskName $taskName).State }
        while (($state -eq 'Running' -or $info.LastTaskResult -eq 267011 -or $info.LastTaskResult -eq 267009) -and (Get-Date) -lt $deadline)
        if ($state -eq 'Running') { return -1 }
        return [int]$info.LastTaskResult
    } finally {
        Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 3
    }
}

$oldConsent = $null
try {
    Write-Host "== Windows $((Get-CimInstance Win32_OperatingSystem).Version), MSI $MsiPath"
    if (Get-AppStartProduct) { throw 'AppStart is already installed. Run the test only on a fresh test VM (snapshot).' }
    Initialize-WorkDir
    New-TestAppPrerequisites
    $msiLocal = Join-Path $WorkDir 'AppStart.msi' # SYSTEM must be able to read it
    Copy-Item $MsiPath $msiLocal -Force

    # ------------------------------------------------------------ 0. MSI form, install and uninstall without setup
    $problems = Get-MsiHookProblems $msiLocal
    Check 'MSI: uninstall hook only on real uninstallation, install and uninstall hook as LocalSystem' ($problems.Count -eq 0) ($problems -join '; ')

    $pristine = Get-SystemSnapshot
    $code = Install-AppStartMsi $msiLocal (Join-Path $StageDir 'uninstall-0-install.log')
    Check '0: MSI installed' ($code -eq 0 -or $code -eq 3010) "exit $code"
    # The TestApp outside the package (like a real fat client) with a direct shortcut, as before AppStart.
    New-Item -ItemType Directory -Force $extTestAppDir | Out-Null
    Copy-Item (Join-Path $CurDir 'TestApp\*') $extTestAppDir -Recurse -Force
    $sh = (New-Object -ComObject WScript.Shell).CreateShortcut($directLnk); $sh.TargetPath = $extTestApp; $sh.Save()
    $codes = @(Uninstall-AppStartMsi)
    Start-Sleep -Seconds 3
    $diff = Compare-SystemSnapshot $pristine (Get-SystemSnapshot) @('AppStartTestApp', [regex]::Escape($directLnk))
    $diff | ForEach-Object { Write-Host "  RESIDUE $_" }
    Check '0: install and msiexec /x without setup leave nothing behind' ($codes -notcontains $null -and @($codes | Where-Object { $_ -ne 0 }).Count -eq 0 -and $diff.Count -eq 0) "exit $($codes -join ','), $($diff.Count) difference(s)"

    $baseline = Get-SystemSnapshot
    $dataSddl = Get-Sddl $TestDataDir
    $regSddl = Get-Sddl $TestRegKey

    # ------------------------------------------------------------ A. msiexec /x as administrator (+ hook by an operator)
    $s = Install-AndSetUp 'A'
    $t = Get-Date
    $p = Start-Process (Join-Path $CurDir 'AppStart.Service.exe') -ArgumentList '--veloapp-uninstall', '0.0.0' -Credential $s.Op -WorkingDirectory $CurDir -WindowStyle Hidden -PassThru
    $null = $p.Handle
    $p.WaitForExit(60000) | Out-Null
    Start-Sleep -Seconds 2
    Check 'A: operator starts the uninstall hook by hand: nothing changes, event 1500' (
        (Get-Service AppStart).Status -eq 'Running' -and (Get-LocalUser appstart-app -ErrorAction SilentlyContinue) -and (Test-Path $ConfigPath) -and
        -not (Test-Path $directLnk) -and (Get-AppStartEvents 1500 $t).Count -ge 1) "exit $($p.ExitCode)"
    Wait-MsiIdle
    $product = @(Get-AppStartProduct)[0].PSChildName
    $code = Invoke-Msiexec "/x $product /qn /l*v `"$(Join-Path $StageDir 'uninstall-A.log')`""
    Start-Sleep -Seconds 3
    Check 'A: msiexec /x as administrator: exit code 0' ($code -eq 0 -or $code -eq 3010) "exit $code"
    Test-Removed 'A'

    # ------------------------------------------------------------ B. msiexec /x as SYSTEM
    $null = Install-AndSetUp 'B'
    $product = @(Get-AppStartProduct)[0].PSChildName
    $logB = Join-Path $WorkDir 'uninstall-B.log'
    $code = Invoke-AsTask "/x $product /qn /l*v `"$logB`"" (New-ScheduledTaskPrincipal -UserId 'S-1-5-18' -LogonType ServiceAccount -RunLevel Highest)
    Copy-Item $logB $StageDir -ErrorAction SilentlyContinue
    Check 'B: msiexec /x as SYSTEM: exit code 0' ($code -eq 0 -or $code -eq 3010) "exit $code"
    Test-Removed 'B'

    # ------------------------------------------------------------ C. non-elevated client (like Settings -> Apps)
    if ($SkipNonElevated) {
        Skip 'C: msiexec /x from a non-elevated process' '-SkipNonElevated (manual test M10)'
    } else {
        $null = Install-AndSetUp 'C'
        $product = @(Get-AppStartProduct)[0].PSChildName
        $logC = Join-Path $WorkOut 'uninstall-C.log' # writable for the non-elevated process
        $user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
        # Only for this case: UAC elevates administrators without a prompt (secure desktop cannot be automated).
        $oldConsent = (Get-ItemProperty $uacKey).ConsentPromptBehaviorAdmin
        Set-ItemProperty $uacKey -Name ConsentPromptBehaviorAdmin -Value 0
        try {
            $code = Invoke-AsTask "/x $product /qn /l*v `"$logC`"" (New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited)
        } finally {
            Set-ItemProperty $uacKey -Name ConsentPromptBehaviorAdmin -Value $oldConsent
            $oldConsent = $null
        }
        Copy-Item $logC $StageDir -ErrorAction SilentlyContinue
        $untouched = (Get-AppStartProduct) -and (Get-LocalUser appstart-app -ErrorAction SilentlyContinue)
        if ($code -ne 0 -and $code -ne 3010 -and $untouched) {
            Skip 'C: msiexec /x from a non-elevated process' "Windows Installer refused the silent uninstallation without elevation (exit $code), nothing changed; manual test M10"
            Invoke-AppStartUninstall | Out-Null
        } else {
            Check 'C: msiexec /x from a non-elevated process: exit code 0' ($code -eq 0 -or $code -eq 3010) "exit $code"
            Test-Removed 'C'
        }
    }

    # ------------------------------------------------------------ D. AppStart.Setup.exe uninstall
    $null = Install-AndSetUp 'D'
    $r = Invoke-AppStartUninstall
    $lines = 'Service AppStart stopped and deleted', 'Applications running as appstart-app closed', 'Shortcuts restored, data folders and registry keys reset',
        'Accounts, group, their user rights and profiles removed', 'removed (configuration, verification reports, logs, shortcut backups)',
        'Start menu folder AppStart removed', 'Event source AppStart removed', 'Windows Installer is removing the program'
    $missing = @($lines | Where-Object { $r.Text -notlike "*$_*" })
    Check 'D: AppStart.Setup.exe uninstall: exit code 0, one line per step' ($r.Exit -eq 0 -and $missing.Count -eq 0) "exit $($r.Exit); missing: $($missing -join ' | ')"
    Check 'D: program removed by Windows Installer within 5 minutes' ([bool]$r.Removed) ''
    Test-Removed 'D'
}
catch {
    Check 'Test run without exception' $false "$($_.Exception.Message) @ $($_.InvocationInfo.ScriptLineNumber)"
}
finally {
    if ($null -ne $oldConsent) { Set-ItemProperty $uacKey -Name ConsentPromptBehaviorAdmin -Value $oldConsent }
    Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue | Unregister-ScheduledTask -Confirm:$false -ErrorAction SilentlyContinue
    Invoke-E2ECleanup -extraPaths @($extTestAppDir, $directLnk)
    Write-Summary
    Stop-Transcript | Out-Null
}
