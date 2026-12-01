#Requires -RunAsAdministrator
<#
  E2E of simplify-helper-programs-ui (tasks 5.1, 5.2, 5.3), everything by UI Automation, no manual clicks
  (design D6). TEST VM ONLY: needs a fresh VM (snapshot), creates accounts and changes protection, removes
  everything again at the end.

  5.1 Wizard: add the TestApp ("Add EXE…" file dialog), data folder and registry key, add the TestHelper under
      "Helper programs" ("Add EXE…"), "Learn…" without a second wizard pass (saves first), operator uses the
      TestApp, suggestions list the TestHelper, "Apply", finish. Checks apps.json and the shortcuts.
  5.2 Probes (spec test-applications): every probe of TestApp, TestHelper and TestHelper.Blocked through AppStart
      (TestApp buttons in the operator session; the helpers are started by the TestApp) and directly as the
      operator; the result files are asserted, and the TestApp UI must show the same verdict.
  5.3 verify: the report contains the section "Approved applications and helper programs" and the JSON key
      applications with the TestApp and the TestHelper.

  Output: <StageDir>\protection-run.txt (one PASS/FAIL line per check), probe JSON files protection-*.json,
  screenshots protection-*.png. The operator session must be logged on (auto-logon of the test account).
#>
param(
    [Parameter(Mandatory)] [string] $MsiPath,
    [string] $StageDir = $PSScriptRoot
)
$ErrorActionPreference = 'Stop'
$MsiPath = (Resolve-Path $MsiPath).Path
Start-Transcript -Path (Join-Path $StageDir 'protection-run.txt') -Force | Out-Null
. (Join-Path $PSScriptRoot 'E2E.Common.ps1')

$TestAppDir = Join-Path $CurDir 'TestApp'
$Helper = Join-Path $TestAppDir 'AppStart.TestHelper.exe'
$Blocked = Join-Path $TestAppDir 'AppStart.TestHelper.Blocked.exe'
$ProbeDir = Join-Path $env:ProgramData 'AppStartProbes'
$ReportDir = Join-Path $AppStartData 'Reports'

# ------------------------------------------------------------------ UI Automation helpers

function Find-ById($root, [string] $automationId) {
    return $root.FindFirst('Descendants', (New-Object System.Windows.Automation.PropertyCondition($UIA::AutomationIdProperty, $automationId)))
}

function Find-ByName($root, [string] $name, $controlType = $null) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($UIA::NameProperty, $name)
    if ($controlType) {
        $cond = New-Object System.Windows.Automation.AndCondition($cond,
            (New-Object System.Windows.Automation.PropertyCondition($UIA::ControlTypeProperty, $controlType)))
    }
    return $root.FindFirst('Descendants', $cond)
}

function Wait-Until([scriptblock] $condition, [int] $timeoutSec = 30) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    do {
        $r = & $condition
        if ($r) { return $r }
        Start-Sleep -Milliseconds 300
    } while ((Get-Date) -lt $deadline)
    return $null
}

function Invoke-Id($root, [string] $automationId, [int] $timeoutSec = 30) {
    # Waits until the element exists and is enabled, then invokes it (also when scrolled out of view).
    $e = Wait-Until { $x = Find-ById $root $automationId; if ($x -and $x.Current.IsEnabled) { $x } } $timeoutSec
    if (-not $e) { throw "Element $automationId not found or not enabled" }
    $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Set-IdValue($root, [string] $automationId, [string] $value) {
    $e = Find-ById $root $automationId
    if (-not $e) { throw "Field $automationId not found" }
    $e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($value)
}

function Find-DialogWith([int] $processId, [scriptblock] $match) {
    # Top-level windows of the process and the dialogs below them.
    $winCond = New-Object System.Windows.Automation.PropertyCondition($UIA::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window)
    foreach ($top in @(Get-ProcessWindows $processId)) {
        foreach ($w in @($top) + @($top.FindAll('Descendants', $winCond))) { if (& $match $w) { return $w } }
    }
    return $null
}

function Wait-DialogWithName([int] $processId, [string] $name, [int] $timeoutSec = 30) {
    return Wait-Until { Find-DialogWith $processId { param($w) Find-ByName $w $name } } $timeoutSec
}

if (-not ('AppStartE2E.FileDialog' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
namespace AppStartE2E {
public static class FileDialog {
    delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr hwnd, uint msg, IntPtr w, string l);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    const uint WM_SETTEXT = 0x000C, BM_CLICK = 0x00F5;

    static string ClassOf(IntPtr h) { var sb = new StringBuilder(256); GetClassName(h, sb, sb.Capacity); return sb.ToString(); }

    static bool Below(IntPtr h, IntPtr root, int id) {
        for (var p = h; p != IntPtr.Zero && p != root; p = GetParent(p)) { if (GetDlgCtrlID(p) == id) return true; }
        return false;
    }

    /// Sets the file name (Edit below control 1148, else control 1148 itself) and clicks "Open" (button 1).
    /// fileNameWindow: any window of the dialog, e.g. control 1148; the dialog is its root window (GA_ROOT).
    public static string SetFileName(IntPtr fileNameWindow, string path) {
        if (fileNameWindow == IntPtr.Zero) return "control 1148 has no window handle";
        var dialog = GetAncestor(fileNameWindow, 2);
        var all = new List<IntPtr>();
        EnumChildWindows(dialog, (h, l) => { all.Add(h); return true; }, IntPtr.Zero);
        IntPtr edit = IntPtr.Zero, combo = IntPtr.Zero, open = IntPtr.Zero;
        foreach (var h in all) {
            var cls = ClassOf(h);
            if (edit == IntPtr.Zero && cls == "Edit" && Below(h, dialog, 1148)) edit = h;
            if (combo == IntPtr.Zero && GetDlgCtrlID(h) == 1148) combo = h;
            if (open == IntPtr.Zero && cls == "Button" && GetDlgCtrlID(h) == 1 && IsWindowVisible(h)) open = h;
        }
        var target = edit != IntPtr.Zero ? edit : combo;
        if (target == IntPtr.Zero) return "no file name window among " + all.Count + " child windows";
        if (open == IntPtr.Zero) return "no Open button among " + all.Count + " child windows";
        SendMessage(target, WM_SETTEXT, IntPtr.Zero, path);
        PostMessage(open, BM_CLICK, IntPtr.Zero, IntPtr.Zero);
        return "ok (" + (edit != IntPtr.Zero ? "Edit" : ClassOf(combo)) + ", " + all.Count + " child windows)";
    }
}
}
'@
}

function Select-FileInDialog([int] $processId, [string] $path) {
    # Common file dialog (OpenFileDialog): "File name" edit has AutomationId 1148, "Open" has AutomationId 1.
    $dlg = Wait-Until { Find-DialogWith $processId { param($w) Find-ById $w '1148' } } 30
    if (-not $dlg) { throw 'File dialog does not appear' }
    Start-Sleep -Milliseconds 500
    # Windows 11 26200: AutomationId 1148 is the "File name" combo box without ValuePattern. Order: an element 1148
    # with ValuePattern, an Edit inside the combo box, then keyboard input into the focused field (Enter = Open).
    $combo = Find-ById $dlg '1148'
    $byId = New-Object System.Windows.Automation.PropertyCondition($UIA::AutomationIdProperty, '1148')
    $isEdit = New-Object System.Windows.Automation.PropertyCondition($UIA::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)
    $field = @($dlg.FindAll('Descendants', $byId)) + @($combo.FindAll('Descendants', $isEdit)) |
        Where-Object { [bool]$_.GetCurrentPropertyValue($UIA::IsValuePatternAvailableProperty) } | Select-Object -First 1
    if (-not $field) {
        # Windows 11 26200 (rc.3): below 1148 UI Automation shows only Panes without ValuePattern and SetFocus fails.
        # Win32 instead: WM_SETTEXT on the Edit window below control 1148, then BM_CLICK on "Open" (control 1).
        # rc.4: $dlg can be the wizard window (WPF, no child windows) that contains the dialog in the UIA tree;
        # start from the window of control 1148, the helper walks up to the dialog.
        $result = [AppStartE2E.FileDialog]::SetFileName([IntPtr]$combo.Current.NativeWindowHandle, $path)
        Write-Host "File dialog without ValuePattern on the file name field, Win32: $result"
        if ($result -notlike 'ok*') { throw "File name not set in the file dialog ($result)" }
        if (-not (Wait-Until { -not (Find-DialogWith $processId { param($w) Find-ById $w '1148' }) } 15)) {
            throw "File dialog did not close after WM_SETTEXT and BM_CLICK ($result)"
        }
        return
    }
    $field.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($path)
    $open = $dlg.FindFirst('Children', (New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition($UIA::AutomationIdProperty, '1')),
        (New-Object System.Windows.Automation.PropertyCondition($UIA::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))))
    if (-not $open) { $open = Find-ById $dlg '1' }
    $open.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    [void](Wait-Until { -not (Find-DialogWith $processId { param($w) Find-ById $w '1148' }) } 15)
}

function Get-IdText($root, [string] $automationId) {
    $e = Find-ById $root $automationId
    if ($e) { return $e.Current.Name } else { return $null }
}

# ------------------------------------------------------------------ probe helpers

function Read-ProbeRun([string] $file) {
    if (-not $file -or -not (Test-Path $file)) { return $null }
    $run = Get-Content $file -Raw -Encoding UTF8 | ConvertFrom-Json
    Copy-Item $file (Join-Path $StageDir ("protection-{0}" -f (Split-Path $file -Leaf))) -Force
    return $run
}

function Get-Probe($run, [string] $name) { return @($run.probes) | Where-Object { $_.name -eq $name } | Select-Object -First 1 }

function Format-Probe($p) {
    if (-not $p) { return '<missing>' }
    return "$($p.name): $($p.actual) (expected $(@($p.expected) -join '/'))$(if ($p.detail) { ", $($p.detail)" })"
}

function Check-Run([string] $prefix, $run, [bool] $throughAppStart) {
    # One check per probe of the run, plus the identity and the overall verdict.
    if (-not $run) { Check "$prefix`: result file written" $false; return }
    Check "$prefix`: result file, through AppStart = $throughAppStart" ($run.throughAppStart -eq $throughAppStart) $run.throughAppStartReason
    foreach ($p in @($run.probes)) { Check "$prefix`: probe $($p.name)" ([bool]$p.asExpected) (Format-Probe $p) }
    Check "$prefix`: all probes as expected (passed)" ([bool]$run.passed) "$(@($run.probes | Where-Object { -not $_.asExpected }).Count) not as expected"
}

function Invoke-OperatorProbeRun([pscredential] $op, [string] $exe, [string] $label) {
    $probe = Start-OperatorProbe $op 'probe-run' $exe
    $line = Complete-OperatorProbe $probe 180
    Write-Host "  [operator] $label -> $line"
    return Read-ProbeRun "$($probe.Out).json"
}

function Open-TestApp([pscredential] $op) {
    Start-Sleep -Seconds 3   # SessionGate cooldown
    $t = Get-Date
    Start-ShortcutAs $op $script:Lnk | Out-Null
    $apps = @(Wait-TestApp $t 1 40)
    if (-not $apps) { return $null }
    $win = Wait-ProcessWindow $apps[0].Id 30
    Start-Sleep -Seconds 2
    return @{ Id = $apps[0].Id; Window = $win; Since = $t }
}

function Close-TestApp($app) {
    if ($app -and $app.Window) { Close-UiWindow $app.Window }
    Start-Sleep -Seconds 1
    Stop-TestApps
}

$wiz = $null
try {
    Write-Host "== Windows $((Get-CimInstance Win32_OperatingSystem).Version), MSI $MsiPath"
    if (Get-AppStartProduct) { throw 'AppStart is already installed. Run the test only on a fresh test VM (snapshot).' }
    Initialize-WorkDir
    New-TestAppPrerequisites
    Remove-Item $ProbeDir -Recurse -Force -ErrorAction SilentlyContinue

    $code = Install-AppStartMsi $MsiPath (Join-Path $StageDir 'protection-msi.log')
    Check 'Preparation: MSI installed' ($code -eq 0) "exit $code"
    Check 'Preparation: TestHelper.Blocked shipped next to the TestApp' ((Test-Path $Helper) -and (Test-Path $Blocked)) $TestAppDir
    # appstart-user before the wizard: the wizard's password fields are PasswordBoxes (no UI Automation value).
    $password = New-RandomPassword
    $r = Invoke-Setup @('add-user', '--name', 'appstart-user', '--password-stdin') $password -Quiet
    $op = New-OperatorCredential 'appstart-user' $password
    Check 'Preparation: operator account appstart-user' ((Get-LocalUser 'appstart-user' -ErrorAction SilentlyContinue) -ne $null) "exit $($r.Exit)"

    # ================================================================ 5.1 wizard by UI Automation
    $wiz = Start-Process $SetupExe -WorkingDirectory $CurDir -PassThru
    $win = Wait-ProcessWindow $wiz.Id 60
    if (-not $win) { throw 'Window "AppStart Setup" does not appear' }
    [void](Wait-Until { (Find-ById $win 'AppAddExe').Current.IsEnabled } 60)

    Invoke-Id $win 'AppAddExe'
    Select-FileInDialog $wiz.Id $PackagedTestApp
    $prot = Wait-Until { Find-ByName $win "Protection for $TestAppName" } 30
    Check 'Wizard: main application added through "Add EXE…" (file dialog)' ($null -ne $prot)
    Set-IdValue $win 'DataDir' $TestDataDir
    Set-IdValue $win 'RegistryKey' $TestRegKeyCli
    Check 'Wizard: helper list empty, "No helper programs (all blocked)"' ($null -ne (Find-ById $win 'HelpersEmpty') -and -not (Find-ByName $win 'AppStart.TestHelper.exe'))

    Invoke-Id $win 'HelperAddExe'
    Select-FileInDialog $wiz.Id $Helper
    Check 'Wizard: TestHelper added under "Helper programs" through "Add EXE…"' ($null -ne (Wait-Until { Find-ByName $win 'AppStart.TestHelper.exe' } 20))
    Check 'Wizard: no mode selection and no extra window for helper programs' ((-not (Find-ById $win 'ChildModeBox')) -and (-not (Find-ById $win 'HelpersButton')))

    # "Learn…" saves first (design D2), then learning mode, without a second wizard pass
    Invoke-Id $win 'HelperLearn'
    $learn = Wait-DialogWithName $wiz.Id 'End learning mode' 120
    $AppId = Get-TestAppId $PackagedTestApp
    $cfg = if ($AppId) { @((Get-Content $ConfigPath -Raw -Encoding UTF8 | ConvertFrom-Json).apps) | Where-Object { $_.id -eq $AppId } }
    $script:Lnk = (@(Get-LauncherShortcuts) | Where-Object { $_.Arguments -eq "--app $AppId" } | Select-Object -First 1).Path
    Check 'Learn… before finishing: TestApp saved (apps.json, allowlist with TestHelper, shortcut), learning mode open' (
        $learn -and $cfg -and $cfg.childProcesses -eq 'allowlist' -and @($cfg.allowedChildren).exe -contains $Helper -and $script:Lnk) "AppId=$AppId lnk=$($script:Lnk)"
    if (-not $learn) { throw 'Learning mode dialog does not appear' }

    $app = Open-TestApp $op
    if ($app) {
        Invoke-Id $app.Window 'HelperButton'
        Start-Sleep -Seconds 5
    } else { Check 'Learning mode: TestApp started through its shortcut' $false }
    Close-TestApp $app
    Start-Sleep -Seconds 4   # the learn dialog refreshes every 2 s
    Save-WindowShot $learn (Join-Path $StageDir 'protection-learn.png')
    $end = Find-ByName $learn 'End learning mode' ([System.Windows.Automation.ControlType]::Button)
    if (-not $end) { throw 'Button "End learning mode" missing' }
    $end.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $result = Wait-DialogWithName $wiz.Id 'Discard' 30
    Check 'Learning mode: suggestions list the TestHelper' ($result -and (Find-ByName $result 'AppStart.TestHelper.exe')) ''
    if ($result) {
        $take = @($result.FindAll('Descendants', (New-Object System.Windows.Automation.PropertyCondition($UIA::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))) |
            Where-Object { $_.Current.Name -like 'Apply *program*' } | Select-Object -First 1
        if ($take -and $take.Current.IsEnabled) { $take.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
    }
    [void](Wait-Until { -not (Find-DialogWith $wiz.Id { param($w) Find-ByName $w 'Discard' }) } 20)
    Check 'Learning mode: after "Apply" the TestHelper is in the inline helper list' ($null -ne (Find-ByName $win 'AppStart.TestHelper.exe'))
    Check 'Learning mode: "Cancel keeps it approved" note shown' ($null -ne (Find-ById $win 'SavedByLearn'))
    $scroll = Find-ById $win 'AppsScroll'
    if ($scroll) { try { $scroll.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern).SetScrollPercent(-1, 100) } catch { } }
    Save-WindowShot $win (Join-Path $StageDir 'protection-wizard-helpers.png')

    # Finish: step 2 (operator exists), step 3 apply + verify
    Invoke-Id $win 'Next'
    Invoke-Id $win 'Next'
    [void](Wait-Until { $f = Find-ById $win 'Finish'; $f -and $f.Current.IsEnabled } 300)
    Save-WindowShot $win (Join-Path $StageDir 'protection-wizard-summary.png')
    Invoke-Id $win 'Finish'
    $wiz.WaitForExit(30000) | Out-Null
    Check 'Wizard: finished with exit code 0' ($wiz.HasExited -and $wiz.ExitCode -eq 0) "exit $(if ($wiz.HasExited) { $wiz.ExitCode } else { 'running' })"

    $cfg = @((Get-Content $ConfigPath -Raw -Encoding UTF8 | ConvertFrom-Json).apps)
    $testApp = $cfg | Where-Object { $_.id -eq $AppId }
    Check 'apps.json: TestApp with childProcesses allowlist and the TestHelper in allowedChildren' (
        $testApp.childProcesses -eq 'allowlist' -and @($testApp.allowedChildren).exe -contains $Helper) ($testApp | ConvertTo-Json -Depth 4 -Compress)
    Check 'apps.json: only the TestApp is an application; TestHelper.Blocked is never allowed' (
        $cfg.Count -eq 1 -and @($testApp.allowedChildren).exe -notcontains $Blocked) "apps $($cfg.Count)"
    $links = @(Get-LauncherShortcuts)
    $shell = New-Object -ComObject WScript.Shell
    $helperLinks = @(Get-ChildItem ([Environment]::GetFolderPath('CommonDesktopDirectory')), ([Environment]::GetFolderPath('CommonPrograms')) -Filter '*.lnk' -Recurse -ErrorAction SilentlyContinue |
        Where-Object { $shell.CreateShortcut($_.FullName).TargetPath -like '*TestHelper*' -or $_.BaseName -like '*TestHelper*' })
    Check 'Shortcuts: only the TestApp has AppStart shortcuts, the helper none' (
        $links.Count -ge 1 -and @($links | Where-Object { $_.Arguments -ne "--app $AppId" }).Count -eq 0 -and $helperLinks.Count -eq 0) "launcher links $($links.Count), helper links $($helperLinks.Count)"

    # ================================================================ 5.2 probes through AppStart (operator session, UI)
    $app = Open-TestApp $op
    if ($app) {
        $t = Get-Date
        Invoke-Id $app.Window 'ProbeAllButton'
        $status = Wait-Until { $s = Get-IdText $app.Window 'ProbeStatus'; if ($s -like '*Result file:*') { $s } } 180
        $file = if ($status -match 'Result file:\s*(.+\.json)\s*$') { $Matches[1].Trim() } else { $null }
        $run = Read-ProbeRun $file
        Save-WindowShot $app.Window (Join-Path $StageDir 'protection-testapp-probes.png')
        Check-Run 'TestApp through AppStart' $run $true
        if ($run) {
            # The UI shows the same verdict as the result file (spec "Operator session").
            $mismatch = @(@($run.probes) | Where-Object {
                $badge = Get-IdText $app.Window "Probe.$($_.name).Badge"
                $badge -ne $(if ($_.asExpected) { 'As expected' } else { 'Not as expected' })
            } | ForEach-Object name)
            Check 'TestApp UI shows the results of the result file' ($mismatch.Count -eq 0) "differs: $($mismatch -join ', ')"

            $helperRun = (Get-Probe $run 'start-helper').child
            Check-Run 'TestHelper through AppStart (started by the TestApp)' $helperRun $true
            $grand = Get-Probe $helperRun 'start-grandchild'
            Check 'Grandchild: cmd.exe started by the TestHelper is ended by the service' ($grand -and $grand.actual -in 'ended', 'blocked') (Format-Probe $grand)

            $blockedProbe = Get-Probe $run 'start-blocked'
            $ev = @(Get-AppStartEvents 1206 $t | Where-Object { $_.Message -like '*AppStart.TestHelper.Blocked.exe*' })
            Check 'Never-allowed helper: TestHelper.Blocked ended, marker not written, event 1206 names it' (
                $blockedProbe -and $blockedProbe.actual -in 'ended', 'blocked' -and $blockedProbe.markerWritten -eq $false -and $ev.Count -ge 1) "$(Format-Probe $blockedProbe), events $($ev.Count)"
        }
    } else { Check 'TestApp started through its shortcut in the operator session' $false }
    Close-TestApp $app
    Stop-OperatorCmd

    # ================================================================ 5.2 probes directly as operator
    Check-Run 'TestApp directly as operator' (Invoke-OperatorProbeRun $op $PackagedTestApp 'TestApp') $false
    Check-Run 'TestHelper directly as operator' (Invoke-OperatorProbeRun $op $Helper 'TestHelper') $false
    Check-Run 'TestHelper.Blocked directly as operator' (Invoke-OperatorProbeRun $op $Blocked 'TestHelper.Blocked') $false
    Stop-OperatorCmd

    # ================================================================ 5.3 verify report
    $before = @(Get-ChildItem $ReportDir -Filter 'verify-*.json' -ErrorAction SilentlyContinue | ForEach-Object FullName)
    $v = Invoke-Setup @('verify')
    $json = Get-ChildItem $ReportDir -Filter 'verify-*.json' | Where-Object { $before -notcontains $_.FullName } | Sort-Object LastWriteTime | Select-Object -Last 1
    if (-not $json) { $json = Get-ChildItem $ReportDir -Filter 'verify-*.json' | Sort-Object LastWriteTime | Select-Object -Last 1 }
    $html = if ($json) { [IO.Path]::ChangeExtension($json.FullName, '.html') }
    Check 'verify: exit code 0' ($v.Exit -eq 0) "exit $($v.Exit)"
    if ($json) {
        Copy-Item $json.FullName (Join-Path $StageDir 'protection-verify.json') -Force
        $report = Get-Content $json.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
        $entry = @($report.applications) | Where-Object { $_.appId -eq $AppId }
        $helperEntry = @($entry.helpers) | Where-Object { $_.path -eq $Helper }
        Check 'Report JSON: key applications with the TestApp (state Ok) and the TestHelper (state Ok)' (
            $entry -and $entry.state -eq 'Ok' -and $helperEntry -and $helperEntry.state -eq 'Ok') ($entry | ConvertTo-Json -Depth 4 -Compress)
        Check 'Report JSON: previous keys present' ($null -ne $report.checks -and $null -ne $report.deviations -and $null -ne $report.exitCode)
    } else { Check 'Report JSON written' $false }
    if ($html -and (Test-Path $html)) {
        Copy-Item $html (Join-Path $StageDir 'protection-verify.html') -Force
        $text = Get-Content $html -Raw -Encoding UTF8
        Check 'Report HTML: section "Approved applications and helper programs" lists TestApp and TestHelper' (
            $text -like '*Approved applications and helper programs*' -and $text -like "*AppStart.TestHelper.exe*" -and $text -like "*$TestAppName*") ''
    } else { Check 'Report HTML written' $false }
}
catch {
    Check 'Test run without exception' $false "$($_.Exception.Message) @ $($_.InvocationInfo.ScriptLineNumber)"
}
finally {
    Stop-TestApps
    Stop-OperatorCmd
    if ($wiz -and -not $wiz.HasExited) { try { $wiz.Kill() } catch { } }
    Invoke-E2ECleanup -extraPaths @($ProbeDir)
    Write-Summary
    Stop-Transcript | Out-Null
}
# Exit code for Invoke-Uat.ps1 and the release gate: 1 when any check failed.
if (@($results | Where-Object { $_ -like 'FAIL*' }).Count -gt 0) { exit 1 }
exit 0
