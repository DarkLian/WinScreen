<#
.SYNOPSIS
  Uninstalling a local installer's WinScreen in a test VM, each way a person can answer the question about deleting
  what it saved.

.DESCRIPTION
  -Installer is a local build's Setup.exe. -Before, if given, is an older one, uninstalled silently first to compare.
  -StoreLayout, if given, is a Store package's layout folder: the question must not be asked with the Store's copy there.
  Results go to TestResults\vm\<Name>-uninstall-<time>: result.json, uninstall-run.log, pictures of the question and
  exitcode.txt (0 when every way went as it should).

  -Only runs one of them: silent, unanswered, closed, delete or store.

.EXAMPLE
  .\Invoke-TestVmUninstall.ps1 -Installer dist\local\9.0.2\x64\WinScreen-9.0.2-local-x64-Setup.exe
#>
[CmdletBinding()]
param(
    [string]$Name = 'WinScreen-Rework',
    [string]$CheckpointName = 'clean',
    [Parameter(Mandatory)][string]$Installer,
    [string]$Before,
    [string]$StoreLayout,
    [string]$Only,
    [int]$TimeoutMinutes = 30
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestVm.Common.ps1')
Assert-HyperVAccess

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$credential = Get-TestVmCredential $Name
if (-not (Get-VMSnapshot -VMName $Name -Name $CheckpointName -ErrorAction SilentlyContinue)) { throw "VM '$Name' has no checkpoint '$CheckpointName'." }
$results = Join-Path $repo ("TestResults\vm\$Name-uninstall-" + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force $results | Out-Null

$staging = Join-Path ([IO.Path]::GetTempPath()) ('winscreen-uninstall-' + [IO.Path]::GetRandomFileName())
New-Item -ItemType Directory -Force (Join-Path $staging 'installer') | Out-Null
Copy-Item $Installer (Join-Path $staging 'installer')
if ($Before) {
    New-Item -ItemType Directory -Force (Join-Path $staging 'before') | Out-Null
    Copy-Item $Before (Join-Path $staging 'before')
}
if ($StoreLayout) { Copy-Item $StoreLayout (Join-Path $staging 'layout') -Recurse }
Copy-Item (Join-Path $PSScriptRoot 'guest\Uninstall-Run.ps1') $staging
$bundle = Join-Path $repo "TestResults\vm\bundle-$Name-uninstall.zip"
Remove-Item $bundle -ErrorAction SilentlyContinue
& tar.exe -a -c -f $bundle -C $staging .
if ($LASTEXITCODE -ne 0) { throw 'Packing the bundle failed.' }
Remove-Item $staging -Recurse -Force

# The same lock as Invoke-TestVmRun.ps1: one run per VM at a time, this one waiting its turn.
$lock = [Threading.Mutex]::new($false, "Global\WinScreen.TestVm.$Name")
try { [void]$lock.WaitOne() } catch [Threading.AbandonedMutexException] { }
$exitCode = 1
try {
    Write-Output "== Restoring '$Name' to '$CheckpointName'"
    Stop-VM -Name $Name -TurnOff -Force -ErrorAction SilentlyContinue
    Restore-VMSnapshot -VMName $Name -Name $CheckpointName -Confirm:$false
    Start-VM -Name $Name
    $session = Wait-TestVmSession -Name $Name -Credential $credential -TimeoutSeconds 600
    try {
        Wait-TestVmDesktop -Session $session -TimeoutSeconds 300
        $guest = "$($script:GuestRoot)\uninstall"
        Invoke-Command -Session $session -ScriptBlock { param($root) Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $root -Force | Out-Null } -ArgumentList $guest
        Copy-Item -LiteralPath $bundle -Destination "$guest\bundle.zip" -ToSession $session
        Write-Output '== Uninstalling in the VM'
        Invoke-Command -Session $session -ScriptBlock {
            param($root, $task, $only)
            $ErrorActionPreference = 'Stop'
            & (Join-Path $env:SystemRoot 'System32\tar.exe') -x -f "$root\bundle.zip" -C $root
            if ($LASTEXITCODE -ne 0) { throw 'VM: unpacking failed.' }
            # Registering an unpacked Store package needs developer mode.
            $unlock = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock'
            New-Item $unlock -Force | Out-Null
            Set-ItemProperty $unlock AllowDevelopmentWithoutDevLicense 1 -Type DWord
            # As the tests' task: the signed-in person, in their desktop.
            $user = (Get-ScheduledTask -TaskName $task).Principal.UserId
            $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$root\Uninstall-Run.ps1`" -Root `"$root`" -Only `"$only`""
            $principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
            Register-ScheduledTask -TaskName 'WinScreenUninstallRun' -Action $action -Principal $principal -Force | Out-Null
            Start-ScheduledTask -TaskName 'WinScreenUninstallRun'
        } -ArgumentList $guest, $script:GuestTaskName, $Only
        Wait-Until -What 'the uninstalls to finish' -TimeoutSeconds ($TimeoutMinutes * 60) -PollSeconds 10 -Condition {
            Invoke-Command -Session $session -ScriptBlock { param($root) Test-Path "$root\out\exitcode.txt" } -ArgumentList $guest
        } | Out-Null
        Copy-Item -Path "$guest\out\*" -Destination $results -Recurse -Force -FromSession $session
        $exitCode = [int](Get-Content (Join-Path $results 'exitcode.txt') -Raw).Trim()
    }
    finally { Remove-PSSession $session -ErrorAction SilentlyContinue }
}
catch { Write-Output "Run failed: $_" }
finally {
    Write-Output "== Returning '$Name' to '$CheckpointName'"
    Stop-VM -Name $Name -TurnOff -Force -ErrorAction SilentlyContinue
    Restore-VMSnapshot -VMName $Name -Name $CheckpointName -Confirm:$false -ErrorAction SilentlyContinue
    $lock.ReleaseMutex()
    $lock.Dispose()
}
if (Test-Path (Join-Path $results 'result.json')) { Get-Content (Join-Path $results 'result.json') }
Write-Output "Results: $results (exit code $exitCode)"
exit $exitCode
