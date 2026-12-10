<#
  Runs in the VM's desktop (a one-off task from Invoke-TestVmUpdate.ps1): installs the older release, lets it find the
  newer one in the release folder (WINSCREEN_UPDATE_FOLDER, local builds only), waits for the download, closes
  WinScreen so the update installs, and writes what happened to out\.
#>
param([Parameter(Mandatory)][string]$Root, [int]$WaitSeconds = 300)

$ErrorActionPreference = 'Stop'
$out = Join-Path $Root 'out'
New-Item -ItemType Directory -Force $out | Out-Null
$result = [ordered]@{ installed = $null; downloaded = $false; updatedTo = $null; delta = $null; error = $null }
function Say([string]$text) { "$(Get-Date -Format 'HH:mm:ss') $text" | Add-Content (Join-Path $out 'update-run.log') }

Add-Type -Namespace UpdateRun -Name Native -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern System.IntPtr FindWindow(string cls, string title);
[DllImport("user32.dll")] public static extern bool PostMessage(System.IntPtr window, int message, System.IntPtr w, System.IntPtr l);
'@

try {
    $data = Join-Path $Root 'data'
    New-Item -ItemType Directory -Force $data | Out-Null
    '{"Updates":2,"WelcomeShown":true}' | Set-Content (Join-Path $data 'settings.json') -Encoding UTF8
    $env:WINSCREEN_DATA = $data
    $env:WINSCREEN_UPDATE_FOLDER = Join-Path $Root 'feed'
    $app = Join-Path $env:LOCALAPPDATA 'WinScreen'
    $program = Join-Path $app 'current\WinScreen.exe'

    $setup = Get-ChildItem (Join-Path $Root 'installer') -Filter '*-Setup.exe' | Select-Object -First 1
    Say "Installing $($setup.Name)"
    $installing = Start-Process $setup.FullName -ArgumentList '--silent' -PassThru
    if (-not $installing.WaitForExit(180000)) { throw 'The installer did not finish in 3 minutes.' }
    if (-not (Test-Path $program)) { throw "Nothing installed at $program (installer exit $($installing.ExitCode))." }
    $result.installed = (Get-Item $program).VersionInfo.ProductVersion
    Say "Installed $($result.installed)"

    Start-Sleep -Seconds 3
    if (-not (Get-Process WinScreen -ErrorAction SilentlyContinue)) {
        Say 'Starting WinScreen'
        Start-Process $program | Out-Null
    }
    $log = Join-Path $data 'winscreen.log'
    $deadline = (Get-Date).AddSeconds($WaitSeconds)
    while ((Get-Date) -lt $deadline) {
        if ((Test-Path $log) -and (Select-String -Path $log -Pattern 'update\.downloaded' -Quiet)) { $result.downloaded = $true; break }
        Start-Sleep -Seconds 2
    }
    if (-not $result.downloaded) { throw "No update downloaded in $WaitSeconds seconds." }
    $line = Select-String -Path $log -Pattern 'update\.downloaded' | Select-Object -Last 1
    $result.delta = $line.Line -match 'delta=yes'
    Say "Downloaded: $($line.Line)"

    $window = [UpdateRun.Native]::FindWindow([NullString]::Value, 'WinScreen.HotkeyHost')
    if ($window -eq [IntPtr]::Zero) { throw 'WinScreen is not running to close.' }
    [UpdateRun.Native]::PostMessage($window, 0x10, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null # WM_CLOSE
    Say 'Closed WinScreen'
    $deadline = (Get-Date).AddSeconds(180)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 2
        if ((Get-Process WinScreen, Update -ErrorAction SilentlyContinue)) { continue }
        $now = (Get-Item $program -ErrorAction SilentlyContinue).VersionInfo.ProductVersion
        if ($now -and $now -ne $result.installed) { $result.updatedTo = $now; break }
    }
    Say "Now $((Get-Item $program -ErrorAction SilentlyContinue).VersionInfo.ProductVersion)"
}
catch {
    $result.error = "$_"
    Say "Failed: $_"
}
finally {
    foreach ($file in @(Get-ChildItem (Join-Path $env:LOCALAPPDATA 'WinScreen') -Filter '*.log' -ErrorAction SilentlyContinue).FullName + (Join-Path $Root 'data\winscreen.log')) {
        if (Test-Path $file) { Copy-Item $file $out -Force }
    }
    Get-ChildItem (Join-Path $env:LOCALAPPDATA 'WinScreen\packages') -ErrorAction SilentlyContinue |
        Select-Object Name, Length | ConvertTo-Json | Set-Content (Join-Path $out 'packages.json')
    $result | ConvertTo-Json | Set-Content (Join-Path $out 'result.json')
    $(if ($result.updatedTo -and $result.delta -and -not $result.error) { 0 } else { 1 }) | Set-Content (Join-Path $out 'exitcode.txt')
}
