# Builds AscentSyncTool.exe (Release) and Installer\Output\AscentSyncSetup.exe (needs Inno Setup 6).
# Usage (from anywhere):  .\AscentSyncTool\build.ps1
# The installer version is read from MainForm.Version, so bump it there only.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$msbuild = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (-not $msbuild) { throw 'MSBuild not found (install Visual Studio or Build Tools).' }

# The ClickOnce manifest settings in the csproj are unused by the installer; turn them off so the
# build doesn't need the temporary signing certificate.
& $msbuild "$root\AscentSyncTool.csproj" /restore /p:Configuration=Release /p:GenerateManifests=false /p:SignManifests=false /v:minimal /nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }

$m = Select-String -Path "$root\MainForm.cs" -Pattern 'const string Version\s*=\s*"([^"]+)"' | Select-Object -First 1
if (-not $m) { throw 'Could not read Version from MainForm.cs' }
$version = $m.Matches[0].Groups[1].Value

$iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") |
        Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
    Write-Warning 'Inno Setup 6 not found - exe built, installer skipped. Install from https://jrsoftware.org/isdl.php and re-run.'
    return
}

& $iscc "/DAppVersion=$version" "$root\Installer\AscentSync.iss"
if ($LASTEXITCODE -ne 0) { throw "Installer build failed ($LASTEXITCODE)" }
Write-Host "Installer (v$version): $root\Installer\Output\AscentSyncSetup.exe" -ForegroundColor Green
