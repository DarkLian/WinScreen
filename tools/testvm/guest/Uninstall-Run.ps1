<#
  Runs in the VM's desktop (a one-off task from Invoke-TestVmUninstall.ps1): installs WinScreen, makes a window
  see-through with it, and uninstalls it, once for each way to answer the question about deleting what it saved.
  Writes what happened to out\.
#>
param([Parameter(Mandatory)][string]$Root, [string]$Only)

$ErrorActionPreference = 'Stop'
$out = Join-Path $Root 'out'
New-Item -ItemType Directory -Force $out | Out-Null
function Say([string]$text) { "$(Get-Date -Format 'HH:mm:ss') $text" | Add-Content (Join-Path $out 'uninstall-run.log') }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type -Namespace UninstallRun -Name Native -MemberDefinition @'
[DllImport("user32.dll")] public static extern int GetWindowLong(System.IntPtr window, int index);
[DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, System.IntPtr extra);
[DllImport("user32.dll")] public static extern System.IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern bool PostMessage(System.IntPtr window, int message, System.IntPtr w, System.IntPtr l);
'@
$automation = [System.Windows.Automation.AutomationElement]
$scope = [System.Windows.Automation.TreeScope]

function Find-Question {
    foreach ($window in $automation::RootElement.FindAll($scope::Children, [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, 'WinScreen'))) {
        $button = $window.FindFirst($scope::Descendants, [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, 'Delete'))
        if ($button) { return @{ window = $window; delete = $button } }
    }
}
function Save-Picture([string]$name) {
    $area = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = [System.Drawing.Bitmap]::new($area.Width, $area.Height)
    $graphics = [System.Drawing.Graphics]::FromImage($picture)
    $graphics.CopyFromScreen($area.Location, [System.Drawing.Point]::Empty, $area.Size)
    $picture.Save((Join-Path $out "$name.png"))
    $graphics.Dispose(); $picture.Dispose()
}

# Through Windows' Run box, so the uninstaller is started by the program in front, as from Windows' list of apps.
function Start-ByHand {
    foreach ($key in @(0x5B, 0), @(0x52, 0), @(0x52, 2), @(0x5B, 2)) { [UninstallRun.Native]::keybd_event($key[0], 0, $key[1], [IntPtr]::Zero) } # Win+R
    Start-Sleep -Seconds 2
    [System.Windows.Forms.SendKeys]::SendWait("^a`"$app\Update.exe`" --uninstall{ENTER}")
    $until = (Get-Date).AddSeconds(15)
    while ((Get-Date) -lt $until) {
        if ($started = Get-Process Update -ErrorAction SilentlyContinue | Select-Object -First 1) { return $started }
        Start-Sleep -Milliseconds 100
    }
    Save-Picture 'not-started'
    throw 'The uninstaller did not start.'
}

$data = Join-Path $env:APPDATA 'WinScreen'
$app = Join-Path $env:LOCALAPPDATA 'WinScreen'
$program = Join-Path $app 'current\WinScreen.exe'

function Test-Uninstall([string]$name, [string]$setup, [switch]$Silent, [string]$answer = 'none') {
    if ($Only -and $Only -ne $name) { return }
    $result = [ordered]@{ name = $name; changed = $false; asked = $false; onTop = $false; seconds = 0; dataKept = $false; windowBack = $false; gone = $false; error = $null }
    Say "== $name"
    $notepad = $null
    try {
        Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
        New-Item -ItemType Directory -Force $data | Out-Null
        '{"Updates":0,"WelcomeShown":true,"Language":"en"}' | Set-Content (Join-Path $data 'settings.json') -Encoding UTF8
        $installing = Start-Process $setup -ArgumentList '--silent' -PassThru
        if (-not $installing.WaitForExit(180000)) { throw 'The installer did not finish in 3 minutes.' }
        if (-not (Test-Path $program)) { throw 'Nothing installed.' }
        $notepad = Start-Process notepad.exe -PassThru
        Start-Sleep -Seconds 3
        $window = (Get-Process -Id $notepad.Id).MainWindowHandle
        if (-not (Get-Process WinScreen -ErrorAction SilentlyContinue)) { Start-Process $program | Out-Null }
        Start-Sleep -Seconds 8
        $before = [UninstallRun.Native]::GetWindowLong($window, -20)
        $run = Start-Process $program -ArgumentList '--run', 'ToggleClickThrough', '--window', 'title:Notepad' -PassThru -Wait
        Say "Click-through: exit $($run.ExitCode)"
        Start-Sleep -Seconds 3
        $changed = [UninstallRun.Native]::GetWindowLong($window, -20)
        $result.changed = $changed -ne $before
        Say ("Style {0:X} then {1:X}; {2}; running: {3}" -f $before, $changed, ((Get-ChildItem $data).Name -join ' '), @(Get-Process WinScreen -ErrorAction SilentlyContinue).Count)

        $clock = [Diagnostics.Stopwatch]::StartNew()
        $uninstalling = if ($Silent) { Start-Process (Join-Path $app 'Update.exe') -ArgumentList '--uninstall', '--silent' -PassThru } else { Start-ByHand }
        $clock.Restart()
        $asked = 0
        while ($clock.Elapsed.TotalSeconds -lt 100 -and -not $uninstalling.HasExited) {
            $question = Find-Question
            if ($question -and -not $result.asked) {
                $result.asked = $true
                $asked = $clock.Elapsed.TotalSeconds
                Start-Sleep -Milliseconds 700
                Save-Picture "$name-question"
                $handle = [IntPtr]$question.window.Current.NativeWindowHandle
                $result.onTop = ([UninstallRun.Native]::GetWindowLong($handle, -20) -band 8) -ne 0 # WS_EX_TOPMOST
                Say "In front: $([UninstallRun.Native]::GetForegroundWindow() -eq $handle)"
                Say ("Asked after $([int]$asked) s; at $($question.window.Current.BoundingRectangle); offscreen $($question.window.Current.IsOffscreen); style {0:X} {1:X}" -f [UninstallRun.Native]::GetWindowLong($handle, -16), [UninstallRun.Native]::GetWindowLong($handle, -20))
                if ($answer -eq 'delete') { $question.delete.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
                if ($answer -eq 'escape') { [UninstallRun.Native]::PostMessage([IntPtr]$question.window.Current.NativeWindowHandle, 0x10, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null }
            }
            if ($result.asked -and -not $question -and $result.seconds -eq 0) {
                $result.seconds = [int]($clock.Elapsed.TotalSeconds - $asked)
                Say "The question went after $($result.seconds) s"
            }
            # Its own last message, which waits for a click.
            if (-not (Test-Path $program)) {
                $done = $automation::RootElement.FindFirst($scope::Children, [System.Windows.Automation.PropertyCondition]::new($automation::ProcessIdProperty, $uninstalling.Id))
                if ($done) { Start-Sleep 2; Save-Picture "$name-done"; $uninstalling.Kill(); break }
            }
            Start-Sleep -Milliseconds 300
        }
        Say "Uninstalled after $([int]$clock.Elapsed.TotalSeconds) s"
        Start-Sleep -Seconds 2
        $after = [UninstallRun.Native]::GetWindowLong($window, -20)
        $result.windowBack = $after -eq $before
        $result.gone = -not (Test-Path $program)
        $result.dataKept = Test-Path (Join-Path $data 'settings.json')
        Say ("Style {0:X}; data: {1}" -f $after, ((Get-ChildItem $data -ErrorAction SilentlyContinue).Name -join ' '))
    }
    catch { $result.error = "$_"; Say "Failed: $_" }
    finally {
        Get-Process WinScreen, Update -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        if ($notepad) { Stop-Process -Id $notepad.Id -Force -ErrorAction SilentlyContinue }
        Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WinScreen' -Recurse -ErrorAction SilentlyContinue
        foreach ($log in Get-ChildItem $env:LOCALAPPDATA, $app, $env:TEMP -Filter '*velopack*.log' -ErrorAction SilentlyContinue) { Copy-Item $log.FullName (Join-Path $out "$name-$($log.Name)") -Force }
        # The uninstaller deletes its own folder a few seconds after it ends, whatever is in it by then.
        Start-Sleep -Seconds 8
        Remove-Item $app -Recurse -Force -ErrorAction SilentlyContinue
    }
    [pscustomobject]$result
}

$results = @()
try {
    $setup = (Get-ChildItem (Join-Path $Root 'installer') -Filter '*-Setup.exe' | Select-Object -First 1).FullName
    $before = Get-ChildItem (Join-Path $Root 'before') -Filter '*-Setup.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($before) { $results += Test-Uninstall 'before' $before.FullName -Silent }
    $results += Test-Uninstall 'silent' $setup -Silent
    $results += Test-Uninstall 'unanswered' $setup
    $results += Test-Uninstall 'closed' $setup -answer escape
    $results += Test-Uninstall 'delete' $setup -answer delete
    $layout = Join-Path $Root 'layout\AppxManifest.xml'
    if (Test-Path $layout) {
        Add-AppxPackage -Register $layout
        $results += Test-Uninstall 'store' $setup
        Get-AppxPackage '*WinScreen*' | Remove-AppxPackage
    }
}
catch { Say "Failed: $_" }
finally {
    ConvertTo-Json @($results) | Set-Content (Join-Path $out 'result.json')
    $wrong = @($results | Where-Object { $_.name -ne 'before' -and ($_.error -or -not $_.gone -or -not $_.changed -or -not $_.windowBack -or
        $_.asked -ne ($_.name -notin 'silent', 'store') -or $_.asked -ne $_.onTop -or $_.dataKept -eq ($_.name -eq 'delete')) })
    $(if ($results.Count -ge $(if ($Only) { 1 } else { 4 }) -and $wrong.Count -eq 0) { 0 } else { 1 }) | Set-Content (Join-Path $out 'exitcode.txt')
}
