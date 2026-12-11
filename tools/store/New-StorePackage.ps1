<#
.SYNOPSIS
  Makes the Microsoft Store package (MSIX) from a published WinScreen.

.DESCRIPTION
  Takes the program in dist\win-x64 (.\build.ps1 -Stage Publish makes it; build.ps1 -Store does both) and writes an
  unsigned .msix: the Store signs what is submitted to it. Windows installs an unsigned or self-signed one only where
  its certificate is trusted.

  -IdentityName, -Publisher, -PublisherDisplayName and -DisplayName are the ones Partner Center gives the app (Product
  identity). Put them in identity.json beside this script (the same names) so every package gets them. Without them the
  package is only for trying out, and the Store refuses it.

.EXAMPLE
  .\New-StorePackage.ps1 -Version 1.8.0 -Output dist\store
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Version,
    [string]$Program = (Join-Path $PSScriptRoot '..\..\dist\win-x64'),
    [Parameter(Mandatory)][string]$Output,
    [string]$IdentityName,
    [string]$Publisher,
    [string]$PublisherDisplayName,
    [string]$DisplayName
)

$ErrorActionPreference = 'Stop'

$identity = @{ IdentityName = 'WinScreen.Trial'; Publisher = 'CN=WinScreen Trial'; PublisherDisplayName = 'WinScreen'; DisplayName = 'WinScreen' }
$identityFile = Join-Path $PSScriptRoot 'identity.json'
if (Test-Path $identityFile) {
    $given = [IO.File]::ReadAllText($identityFile) | ConvertFrom-Json
    foreach ($name in @($identity.Keys)) { if ($given.$name) { $identity[$name] = $given.$name } }
}
foreach ($name in @($identity.Keys)) { if ($PSBoundParameters[$name]) { $identity[$name] = $PSBoundParameters[$name] } }

# The package's version is four numbers, and the Store keeps the last for itself: 1.8.0 is 1.8.0.0. A local beta, which
# never goes there, is told apart by it: 1.8.0-beta.3 is 1.8.0.3.
if ($Version -notmatch '\A(\d+\.\d+\.\d+)(?:-(?:alpha|beta|rc)(?:\.(\d+))?)?\z') { throw "Not a version: $Version" }
$packageVersion = '{0}.{1}' -f $Matches[1], $(if ($Matches[2]) { $Matches[2] } else { '0' })

$Program = (Resolve-Path $Program).Path
foreach ($needed in 'WinScreen.exe', 'WinScreen.Hover.dll', 'Settings\WinScreen.Settings.exe', 'Settings\WinScreen.Settings.pri') {
    if (-not (Test-Path (Join-Path $Program $needed))) { throw "$Program has no $needed." }
}
$built = (Get-Item (Join-Path $Program 'WinScreen.exe')).VersionInfo.ProductVersion
if ($built -ne $Version) { throw "$Program has version $built, not $Version." }

# Windows' packaging programs come with the Windows App SDK's packages, which building WinScreen restores.
$packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
$tools = Get-ChildItem (Join-Path $packages 'microsoft.windows.sdk.buildtools\*\bin\*\x64\makeappx.exe') -ErrorAction SilentlyContinue |
    Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1 -ExpandProperty DirectoryName
if (-not $tools) { throw 'makeappx.exe was not found. Build WinScreen first.' }
function Invoke-Tool([string]$name, [string[]]$arguments) {
    $said = & (Join-Path $tools $name) @arguments
    if ($LASTEXITCODE -ne 0) { throw "$name failed: $($said | Select-Object -Last 5)" }
}

New-Item -ItemType Directory -Force $Output | Out-Null
$Output = (Resolve-Path $Output).Path
$layout = Join-Path $Output 'layout'
if (Test-Path $layout) { Remove-Item $layout -Recurse -Force }
Copy-Item $Program $layout -Recurse
# The administrator sign-in task's: a package has no such task, as nothing would remove it on uninstall.
Remove-Item (Join-Path $layout 'WinScreen.Starter.exe') -ErrorAction SilentlyContinue
Copy-Item (Join-Path $PSScriptRoot 'Assets') (Join-Path $layout 'Assets') -Recurse

$manifest = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'AppxManifest.xml'))
$values = $identity + @{ Version = $packageVersion }
foreach ($name in $values.Keys) { $manifest = $manifest.Replace("{$name}", [Security.SecurityElement]::Escape($values[$name])) }
[IO.File]::WriteAllText((Join-Path $layout 'AppxManifest.xml'), $manifest, [Text.UTF8Encoding]::new($false))

# The package's one index of resources: which icon goes where, and all of the Settings program's. In a package WinUI
# looks only here, not in Settings\WinScreen.Settings.pri, and without its own it ends as it opens.
$resources = Join-Path $Output 'resources'
if (Test-Path $resources) { Remove-Item $resources -Recurse -Force }
New-Item -ItemType Directory $resources | Out-Null
Copy-Item (Join-Path $layout 'Assets') $resources -Recurse
Copy-Item (Join-Path $layout 'AppxManifest.xml') $resources
Copy-Item (Join-Path $layout 'Settings\WinScreen.Settings.pri') $resources
# The few files that index names are taken from the package's own root.
Copy-Item (Join-Path $layout 'Settings\Microsoft.UI.Xaml') (Join-Path $layout 'Microsoft.UI.Xaml') -Recurse
$config = Join-Path $Output 'priconfig.xml'
Invoke-Tool 'makepri.exe' @('createconfig', '/cf', $config, '/dq', 'en-US', '/o')
# One file for every screen scale: it would otherwise be split into parts, which need a bundle.
$settings = [xml][IO.File]::ReadAllText($config)
$null = $settings.resources.RemoveChild($settings.resources.packaging)
$settings.Save($config)
Invoke-Tool 'makepri.exe' @('new', '/pr', $resources, '/cf', $config, '/mn', (Join-Path $resources 'AppxManifest.xml'), '/of', (Join-Path $layout 'resources.pri'), '/o')

$package = Join-Path $Output "WinScreen-$Version-x64-Store.msix"
Invoke-Tool 'makeappx.exe' @('pack', '/o', '/d', $layout, '/p', $package)
Remove-Item $resources -Recurse -Force
Remove-Item $config
Write-Output $package
