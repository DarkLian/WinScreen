<#
  Builds, tests and packages WinScreen.

    .\build.ps1                     Everything, on a real Windows desktop. The final step runs the
                                    packaged WinScreen.exe and takes over the mouse and keyboard
                                    for a few seconds.
    .\build.ps1 -SkipInteractive    Logic tests and packaging only; no desktop input.
    .\build.ps1 -DesktopTests -SkipInteractive
                                    Includes native desktop tests; may use the mouse/keyboard.
    .\build.ps1 -CI                 For build servers with no desktop: logic tests only.
    .\build.ps1 -Beta 4 -SkipTests  No tests at all, when the owner asks for a build without them.
    .\build.ps1 -Beta 4             A numbered local beta: version 0.8.0-beta.4 (the version in Directory.Build.props
                                    plus .4), kept in dist\local\0.8.0-beta.4\<arch>. Never published.
    .\build.ps1 -Release -Version 0.8.0-beta
                                    A published release, as the Release workflow builds it from the tag v0.8.0-beta.
    .\build.ps1 -Version 1.2.3      Use this version instead of the one in Directory.Build.props.
    .\build.ps1 -Architecture arm64 A compile check only: ARM64 isn't officially supported. Builds the program into
                                    dist\win-arm64 and stops; no installer, portable zip or update feed. Tests run
                                    only on a machine that can run ARM64 code.
    .\build.ps1 -Stage Publish      Stops once the program is in dist\win-<arch>, so its files can be
                                    code-signed before they go into the installer.
    .\build.ps1 -Stage Pack         Makes the installer from what's already in dist\win-<arch>.
    .\build.ps1 -Version 1.2.4 -PreviousPackage <folder>\WinScreen-1.2.3-full.nupkg
                                    Also makes a delta update from that release's full package.
    .\build.ps1 -Store              Also makes the Microsoft Store package (tools\store\New-StorePackage.ps1), unsigned.

  Every build is local unless -Release is given. A local build goes to dist\local\<version>\<arch>, and its installer
  and portable zip are named with the version, the release type and the architecture, for example
  WinScreen-0.8.0-beta.4-local-x64-Setup.exe. Its program's file description says "WinScreen (local build)".
  A release goes to dist\release with Velopack's own names (WinScreen-win-Setup.exe), which code signing expects; the
  Release workflow renames them to WinScreen-<version>-release-x64-Setup.exe after signing.
  Only x64 is packaged and released, on the update channel "win". The ARM64 copies of 0.8.1-beta and earlier look for
  their own channel ("win-arm64"), which is no longer published, so they can never take an x64 update.
  Each package folder gets two update feeds: releases.win.json (the full package, for copies from before deltas) and
  updates.win.json (the full package, the delta when there is one, and what the full package holds).
#>
param(
    [switch]$SkipInteractive,
    [switch]$SkipTests,
    [switch]$CI,
    [switch]$DesktopTests,
    [string]$Version,
    [ValidateRange(1, 999)][int]$Beta,
    [switch]$Release,
    [ValidateSet('x64', 'arm64')][string]$Architecture = 'x64',
    [string]$UpdateRepository = 'DarkLian/WinScreen',
    [switch]$SignUpdates,
    [string]$PreviousPackage,
    [switch]$Store,
    [ValidateSet('All', 'Publish', 'Pack')][string]$Stage = 'All'
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

$userDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
$dotnet = if (Test-Path $userDotnet) { $userDotnet } else { 'dotnet' }

if ($UpdateRepository -and ($UpdateRepository -notmatch '\A[A-Za-z0-9_-]+/[A-Za-z0-9_.-]+\z' -or $UpdateRepository.Split('/')[1] -in '.', '..')) {
    throw 'UpdateRepository must be a GitHub owner/repository name.'
}
$updateProperty = "-p:UpdateRepository=$UpdateRepository"
if ($UpdateRepository -and -not (Test-Path -LiteralPath 'src\WinScreen\Updates\update-public-key.pem')) {
    throw 'An embedded update verification public key is required.'
}

function Step([string]$title, [string[]]$arguments) {
    Write-Output "== $title"
    & $dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "$title failed." }
}

if ($Release -and -not $Version) { throw 'A release takes its version from its tag: pass -Version.' }
if ($Release -and $Beta) { throw '-Beta is for local builds; a release is numbered by its tag.' }
if ($Beta -and $Version) { throw 'Give either -Beta or -Version.' }
if ($Store -and ($Stage -eq 'Publish' -or $Architecture -ne 'x64')) { throw 'The Microsoft Store package is made with the installer, for x64.' }
if (-not $Version) {
    $Version = ([xml](Get-Content 'Directory.Build.props')).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
    if ($Beta) {
        if ($Version -notmatch '-(alpha|beta|rc)\z') { throw "Local betas number a prerelease version; $Version isn't one." }
        $Version = "$Version.$Beta"
    }
}
$releaseType = if ($Release) { 'release' } else { 'local' }
$releaseTypeProperty = "-p:WinScreenReleaseType=$releaseType"

$packaged = $Architecture -eq 'x64'
if (-not $packaged) {
    if ($Release -or $Stage -eq 'Pack') { throw "Only x64 is packaged and released. -Architecture $Architecture is a compile check." }
    $Stage = 'Publish'
}
$runtime = "win-$Architecture"
$channel = 'win'
$architectureProperty = "-p:WinScreenArchitecture=$Architecture"
$canTest = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant() -eq $Architecture
$program = Join-Path $PSScriptRoot "dist\$runtime"
$packageFolder = Join-Path $PSScriptRoot $(if ($Release) { 'dist\release' } else { "dist\local\$Version\$Architecture" })
if ($Beta -and $packaged -and $Stage -ne 'Pack' -and (Test-Path (Join-Path $packageFolder '*-Setup.exe'))) {
    throw "$Version is already built in $packageFolder. Local betas aren't rebuilt: use the next number."
}
foreach ($folder in $(if ($packaged) { $program, $packageFolder } else { , $program })) {
    $resolvedOutput = [IO.Path]::GetFullPath($folder)
    if (-not $resolvedOutput.StartsWith([IO.Path]::GetFullPath($PSScriptRoot) + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Build output is outside the workspace: $resolvedOutput"
    }
    # Packing on its own uses the program that's already there, which may have been signed since.
    if ((Test-Path $folder) -and -not ($Stage -eq 'Pack' -and $folder -eq $program)) { Remove-Item $folder -Recurse -Force }
}
if ($Stage -eq 'Pack' -and -not (Test-Path (Join-Path $program 'WinScreen.exe'))) {
    throw "Nothing to pack in $program. Run with -Stage Publish first."
}
if ($Stage -eq 'Pack') {
    $built = (Get-Item (Join-Path $program 'WinScreen.exe')).VersionInfo.ProductVersion
    if ($built -ne $Version) { throw "$program has version $built, not $Version. Run with -Stage Publish first." }
}

if ($Stage -ne 'Pack') {
Step 'Build'@('build', 'WinScreen.slnx', '-c', 'Release', "-p:Version=$Version", $updateProperty, $architectureProperty, $releaseTypeProperty)

$filter = if ($CI -or ($SkipInteractive -and -not $DesktopTests)) { 'Category!=RealWindows&Category!=Interactive' } else { 'Category!=Interactive' }
if ($SkipTests) {
    Write-Output '== Test skipped (-SkipTests)'
}
elseif ($canTest) {
    Step 'Test' @('test', 'WinScreen.slnx', '-c', 'Release', '--no-build', '--filter', $filter, $architectureProperty)
}
else {
    Write-Output "== Test skipped: this machine can't run $Architecture code."
}

# Self-contained, so people don't have to install .NET first.
Step 'Package' @('publish', 'src\WinScreen\WinScreen.csproj', '-c', 'Release', '-o', $program,
    '--self-contained', 'true', '-p:DebugType=embedded', "-p:Version=$Version", $updateProperty, $architectureProperty, $releaseTypeProperty)

if ($canTest -and -not $CI -and -not $SkipInteractive -and -not $SkipTests) {
    $env:WINSCREEN_EXE = Join-Path $program 'WinScreen.exe'
    Step 'Test the packaged program' @('test', 'WinScreen.slnx', '-c', 'Release', '--no-build', '--filter', 'Category=Interactive', $architectureProperty)
    Remove-Item Env:\WINSCREEN_EXE
}
}

if ($Stage -eq 'Publish') {
    Write-Output "Done: $program"
    return
}

Step 'Restore packaging tool'@('tool', 'restore')
if ($PreviousPackage) {
    # vpk makes the delta from the newest older full package in its output folder; the feeds step removes it again.
    if ((Split-Path $PreviousPackage -Leaf) -notmatch '\AWinScreen-[0-9A-Za-z.+_-]+-full\.nupkg\z' -or -not (Test-Path -LiteralPath $PreviousPackage)) {
        throw "PreviousPackage must be an existing WinScreen-<version>-full.nupkg: $PreviousPackage"
    }
    New-Item -ItemType Directory -Force $packageFolder | Out-Null
    Copy-Item -LiteralPath $PreviousPackage $packageFolder
}
$packageArguments = @('tool', 'run', 'vpk', '--', 'pack',
    '--packId', 'WinScreen', '--packVersion', $Version, '--packDir', $program, '--mainExe', 'WinScreen.exe',
    '--runtime', $runtime, '--channel', $channel, '--packTitle', 'WinScreen', '--packAuthors', 'WinScreen', '--icon', 'src\WinScreen\Assets\WinScreen.ico',
    '--outputDir', $packageFolder)
if ($env:WINSCREEN_AUTHENTICODE_SIGN_PARAMS) {
    $packageArguments += @('--signParams', $env:WINSCREEN_AUTHENTICODE_SIGN_PARAMS)
}
Step 'Make the installer' $packageArguments
Step 'Write the update feeds' @('run', '--project', 'tools\WinScreen.UpdateSigning\WinScreen.UpdateSigning.csproj', '-c', 'Release', '--',
    'feeds', $packageFolder, $Version)

$installer = Join-Path $packageFolder "WinScreen-$channel-Setup.exe"
if (-not $Release) {
    # A local build carries its version and type in its file names, so copies of different builds can't be confused.
    $name = "WinScreen-$Version-$releaseType-$Architecture"
    Rename-Item $installer "$name-Setup.exe"
    Rename-Item (Join-Path $packageFolder "WinScreen-$channel-Portable.zip") "$name-Portable.zip"
    $installer = Join-Path $packageFolder "$name-Setup.exe"
}
Write-Output "Done: $installer"

if ($Store) {
    Write-Output '== Make the Microsoft Store package'
    & (Join-Path $PSScriptRoot 'tools\store\New-StorePackage.ps1') -Version $Version -Program $program -Output (Join-Path $packageFolder 'store')
}

if ($SignUpdates) {
    foreach ($feed in "releases.$channel.json", "updates.$channel.json") {
        Step "Sign $feed" @('run', '--project', 'tools\WinScreen.UpdateSigning\WinScreen.UpdateSigning.csproj', '-c', 'Release', '--',
            'sign', (Join-Path $packageFolder $feed), (Join-Path $PSScriptRoot 'src\WinScreen\Updates\update-public-key.pem'))
    }
}
