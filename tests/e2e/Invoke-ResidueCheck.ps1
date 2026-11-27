#Requires -RunAsAdministrator
<#
  Residue check for manual uninstall tests (complete-uninstall, MANUAL-TESTS.md M10). Only on the TEST VM.
    .\Invoke-ResidueCheck.ps1 -Save C:\AppStartUAT\before.json        # before installing AppStart
    ... install, set up, use, uninstall (e.g. Settings -> Apps) ...
    .\Invoke-ResidueCheck.ps1 -CompareWith C:\AppStartUAT\before.json # afterwards: lists every difference
  Exit code 0 = no residue, 1 = differences (listed as "<category>: + <new item>" or "- <missing item>").
  Same snapshot and noise filter as the automated suites (E2E.Common.ps1, Get-SystemSnapshot).
#>
param(
    [string] $Save,
    [string] $CompareWith
)
$ErrorActionPreference = 'Stop'
if ([bool]$Save -eq [bool]$CompareWith) { throw 'Use exactly one of -Save <file> or -CompareWith <file>.' }
. (Join-Path $PSScriptRoot 'E2E.Common.ps1')

$now = Get-SystemSnapshot
if ($Save) {
    $now | ConvertTo-Json -Depth 4 | Set-Content -Path $Save -Encoding UTF8
    Write-Host "Snapshot saved: $Save ($(($now.Values | ForEach-Object { $_.Count } | Measure-Object -Sum).Sum) items)"
    exit 0
}

$json = Get-Content $CompareWith -Raw -Encoding UTF8 | ConvertFrom-Json
$before = [ordered]@{}
foreach ($p in $json.PSObject.Properties) { $before[$p.Name] = @($p.Value) }
$diff = Compare-SystemSnapshot $before $now
if ($diff.Count -eq 0) { Write-Host 'No residue: the system matches the snapshot.'; exit 0 }
$diff | ForEach-Object { Write-Host "RESIDUE $_" }
Write-Host "$($diff.Count) difference(s)."
exit 1
