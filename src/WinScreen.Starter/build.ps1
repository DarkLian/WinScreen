param([Parameter(Mandatory=$true)][string]$Output)
$ErrorActionPreference = 'Stop'
$Output = [IO.Path]::GetFullPath($Output)
New-Item (Split-Path $Output) -ItemType Directory -Force | Out-Null
$source = Join-Path $PSScriptRoot 'Starter.c'
if ($env:WINSCREEN_ZIG) {
    & $env:WINSCREEN_ZIG cc -target x86_64-windows-gnu -municode -O2 -Wall -Wextra -Werror $source -o $Output '-Wl,--subsystem,windows' -lshell32 -lole32 -luuid
} else {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (!(Test-Path $vswhere)) {
        if ($env:GITHUB_ACTIONS) { throw 'MSVC C++ build tools are required in CI.' }
        if (Test-Path -LiteralPath $Output) { Remove-Item -LiteralPath $Output }
        Write-Warning 'Administrator starter unavailable: install MSVC C++ build tools.'; exit 0
    }
    $vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (!$vs) {
        if ($env:GITHUB_ACTIONS) { throw 'MSVC C++ build tools are required in CI.' }
        if (Test-Path -LiteralPath $Output) { Remove-Item -LiteralPath $Output }
        Write-Warning 'Administrator starter unavailable: install MSVC C++ build tools.'; exit 0
    }
    $vcvars = Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'
    $obj = [IO.Path]::ChangeExtension($Output, '.obj')
    & cmd /d /c "call `"$vcvars`" >nul && cl /nologo /std:c11 /O2 /W4 /WX `"$source`" /Fo`"$obj`" /link /OUT:`"$Output`" /SUBSYSTEM:WINDOWS shell32.lib ole32.lib uuid.lib"
}
if ($LASTEXITCODE) { throw 'Administrator starter build failed' }
