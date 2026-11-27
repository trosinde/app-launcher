<#
.SYNOPSIS
  Puts the Velopack hooks of the AppStart MSI into the form required by complete-uninstall (design D1).

.DESCRIPTION
  vpk 1.2.161 authors the hooks as deferred custom actions that impersonate the user, and runs the uninstall
  hook also when the old product is removed during a major upgrade. This script changes the MSI produced by
  vpk pack:
    1. InstallExecuteSequence: SetUninstallHookData and UninstallHookDeferred only on a real uninstallation,
       condition (REMOVE="ALL") AND NOT UPGRADINGPRODUCTCODE.
    2. CustomAction: InstallHookDeferred and UninstallHookDeferred with msidbCustomActionTypeNoImpersonate
       (0x800), i.e. they run as LocalSystem also when the client is not elevated (Settings -> Apps).
  Idempotent; a package that already has the form (e.g. a later Velopack) is left unchanged. Signing is the
  caller's job (the MSI signature is invalid after a change). With -Verify nothing is changed; the script
  fails if the MSI does not have the form.

.EXAMPLE
  ./build/Set-MsiHookPolicy.ps1 -MsiPath artifacts/release/AppStart-0.3.1.msi
.EXAMPLE
  ./build/Set-MsiHookPolicy.ps1 -MsiPath AppStart-0.3.1.msi -Verify
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $MsiPath,
    [switch] $Verify
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$UninstallCondition = '(REMOVE="ALL") AND NOT UPGRADINGPRODUCTCODE'
$UninstallActions = @('SetUninstallHookData', 'UninstallHookDeferred')
$HookActions = @('InstallHookDeferred', 'UninstallHookDeferred')
$NoImpersonate = 0x800
$InScript = 0x400

function Invoke-Com($target, [string] $name, [object[]] $arguments = $null, [string] $kind = 'InvokeMethod') {
    return $target.GetType().InvokeMember($name, $kind, $null, $target, $arguments)
}

function Get-Rows($database, [string] $query) {
    # Query strings are fixed literals of this script plus action names from the lists above.
    $view = Invoke-Com $database 'OpenView' @($query)
    try {
        Invoke-Com $view 'Execute' | Out-Null
        $rows = @()
        while ($record = Invoke-Com $view 'Fetch') {
            $count = Invoke-Com $record 'FieldCount' $null 'GetProperty'
            $rows += , @(1..$count | ForEach-Object { Invoke-Com $record 'StringData' @([int]$_) 'GetProperty' })
            [void][Runtime.InteropServices.Marshal]::ReleaseComObject($record)
        }
        return , $rows
    } finally {
        Invoke-Com $view 'Close' | Out-Null
        [void][Runtime.InteropServices.Marshal]::ReleaseComObject($view)
    }
}

function Invoke-Sql($database, [string] $query) {
    $view = Invoke-Com $database 'OpenView' @($query)
    try { Invoke-Com $view 'Execute' | Out-Null } finally {
        Invoke-Com $view 'Close' | Out-Null
        [void][Runtime.InteropServices.Marshal]::ReleaseComObject($view)
    }
}

function Get-HookState($database) {
    # Returns the problems found (empty = the MSI has the required form).
    $problems = @()
    foreach ($action in $UninstallActions) {
        $rows = Get-Rows $database "SELECT ``Condition`` FROM ``InstallExecuteSequence`` WHERE ``Action``='$action'"
        if ($rows.Count -ne 1) { $problems += "InstallExecuteSequence: $action missing"; continue }
        if ($rows[0][0] -ne $UninstallCondition) { $problems += "InstallExecuteSequence: $action has condition '$($rows[0][0])'" }
    }
    foreach ($action in $HookActions) {
        $rows = Get-Rows $database "SELECT ``Type`` FROM ``CustomAction`` WHERE ``Action``='$action'"
        if ($rows.Count -ne 1) { $problems += "CustomAction: $action missing"; continue }
        $type = [int]$rows[0][0]
        if (-not ($type -band $InScript)) { $problems += "CustomAction: $action is not deferred (type $type)" }
        if (-not ($type -band $NoImpersonate)) { $problems += "CustomAction: $action impersonates the user (type $type)" }
    }
    return , $problems
}

$MsiPath = (Resolve-Path $MsiPath).Path
$installer = New-Object -ComObject WindowsInstaller.Installer
# 0 = msiOpenDatabaseModeReadOnly, 1 = msiOpenDatabaseModeTransact
$database = Invoke-Com $installer 'OpenDatabase' @($MsiPath, $(if ($Verify) { 0 } else { 1 }))
try {
    if (-not $Verify) {
        $before = Get-HookState $database
        if ($before.Count -eq 0) {
            Write-Host "MSI hooks already in the required form: $MsiPath"
        } else {
            foreach ($action in $UninstallActions) {
                Invoke-Sql $database "UPDATE ``InstallExecuteSequence`` SET ``Condition``='$UninstallCondition' WHERE ``Action``='$action'"
            }
            foreach ($action in $HookActions) {
                $rows = Get-Rows $database "SELECT ``Type`` FROM ``CustomAction`` WHERE ``Action``='$action'"
                if ($rows.Count -eq 1) {
                    $type = [int]$rows[0][0] -bor $NoImpersonate
                    Invoke-Sql $database "UPDATE ``CustomAction`` SET ``Type``=$type WHERE ``Action``='$action'"
                }
            }
            Invoke-Com $database 'Commit' | Out-Null
            Write-Host "MSI hooks changed ($($before -join '; ')): $MsiPath"
        }
    }

    $after = Get-HookState $database
    if ($after.Count -gt 0) { throw "MSI hooks not in the required form (complete-uninstall D1): $($after -join '; ')" }
    Write-Host 'MSI hooks verified: uninstall hook only on real uninstallation, install and uninstall hook as LocalSystem.'
}
finally {
    [void][Runtime.InteropServices.Marshal]::ReleaseComObject($database)
    [void][Runtime.InteropServices.Marshal]::ReleaseComObject($installer)
}
