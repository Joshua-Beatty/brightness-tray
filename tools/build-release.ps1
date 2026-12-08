# Builds the release files into dist\:
#   BrightnessTray-<version>-setup.exe      installer, .NET included
#   BrightnessTray-<version>-portable.zip   single exe, needs the .NET 9 Desktop Runtime
#   SHA256SUMS.txt
# Needs the .NET 9 SDK and Inno Setup 6.  Usage:  pwsh tools\build-release.ps1 -Version 0.1.0
param([Parameter(Mandatory)][string]$Version)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$dist = Join-Path $root 'dist'
$project = Join-Path $root 'src\BrightnessTray.App'

$iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
if (-not $iscc) {
    $iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" |
        Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $iscc) { throw 'Inno Setup 6 (ISCC.exe) was not found. Install it with: winget install JRSoftware.InnoSetup' }

if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }

# Self-contained folder for the installer: works on a PC without .NET.
dotnet publish $project -c Release -r win-x64 --self-contained true "-p:Version=$Version" -p:DebugType=none -o "$dist\app"
if ($LASTEXITCODE) { throw 'Self-contained publish failed.' }

# Small single exe for people who already have the runtime.
dotnet publish $project -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true "-p:Version=$Version" -p:DebugType=none -o "$dist\portable"
if ($LASTEXITCODE) { throw 'Portable publish failed.' }
Compress-Archive -Path "$dist\portable\BrightnessTray.exe" -DestinationPath "$dist\BrightnessTray-$Version-portable.zip"

& $iscc "/DAppVersion=$Version" "/DSourceDir=$dist\app" /Qp (Join-Path $root 'installer\BrightnessTray.iss')
if ($LASTEXITCODE) { throw 'Installer build failed.' }

$files = Get-ChildItem $dist -File | Where-Object Extension -in '.exe', '.zip'
$files | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower())  $($_.Name)" } |
    Set-Content (Join-Path $dist 'SHA256SUMS.txt')

Get-ChildItem $dist -File | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
