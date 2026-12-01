<#
  Release gate (add-readme-version-gate): for a regular release tag vX.Y.Z the README must name exactly this
  version in its version line, so the first page of the repository never lags behind the release.
  Prerelease tags (vX.Y.Z-suffix) are not checked: the README keeps naming the latest regular release.

    ./build/Test-ReadmeVersion.ps1 -Tag v0.6.3 [-Readme README.md]

  Fix when it fails: open a pull request that sets the version line of README.md to the new version, merge it,
  then push the tag.
#>
param(
    [Parameter(Mandatory)] [string] $Tag,
    [string] $Readme = (Join-Path (Split-Path $PSScriptRoot -Parent) 'README.md')
)
$ErrorActionPreference = 'Stop'

if ($Tag -notmatch '^v\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw "Invalid tag: $Tag" }
if ($Tag.Contains('-')) {
    Write-Host "Prerelease $Tag`: README version not checked."
    return
}

# The version line, e.g. > **Current version: [v0.6.2](https://github.com/trosinde/app-launcher/releases/latest)** – ...
$pattern = '\*\*Current version: \[(v\d+\.\d+\.\d+)\]\(https://github\.com/[^)]+/releases/latest\)\*\*'
$found = @(Select-String -Path $Readme -Pattern $pattern -AllMatches | ForEach-Object { $_.Matches } | ForEach-Object { $_.Groups[1].Value })
if ($found.Count -ne 1) {
    throw "README must contain exactly one version line '**Current version: [vX.Y.Z](.../releases/latest)**', found $($found.Count)."
}
if ($found[0] -ne $Tag) {
    throw "README names $($found[0]), expected $Tag. Set the version line of README.md to $Tag in a pull request and merge it; then delete the tag $Tag and push it again on the merge commit."
}
Write-Host "README names $Tag."
