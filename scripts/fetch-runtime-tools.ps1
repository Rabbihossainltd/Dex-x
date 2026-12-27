#Requires -Version 5.1
<#
.SYNOPSIS
    Downloads official pinned runtime tools required by DEX-X into .\tools\
    - Android SDK Platform-Tools (adb.exe)
    - Genymobile scrcpy-server v5.2 (Android 17 + Virtual Display desktop mode; DEX-X also falls back cleanly to v3.1)
    - FFmpeg Windows essentials build (ffmpeg.exe)
.DESCRIPTION
    DEX-X intentionally does not commit third-party binaries into the repository.
    Run this script on Windows before launching or packaging DEX-X.
#>
param(
    [string]$OutputDir = $(
        if ((Test-Path (Join-Path $PSScriptRoot "DexX.Desktop.exe")) -or (Test-Path (Join-Path $PSScriptRoot "DexX.App.exe"))) {
            Join-Path $PSScriptRoot "tools"
        } else {
            Join-Path $PSScriptRoot "..\tools"
        }
    )
)

$ErrorActionPreference = "Stop"
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$tmp = Join-Path ([System.IO.Path]::GetTempPath()) ("dexx-tools-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null

try {
    # 1. Android SDK Platform-Tools (ADB)
    Write-Host "[1/3] Downloading Android SDK Platform-Tools (latest official Google release)..." -ForegroundColor Cyan
    $ptZip = Join-Path $tmp "platform-tools.zip"
    Invoke-WebRequest -Uri "https://dl.google.com/android/repository/platform-tools-latest-windows.zip" -OutFile $ptZip
    $ptDest = Join-Path $OutputDir "platform-tools"
    if (Test-Path $ptDest) { Remove-Item -Recurse -Force $ptDest }
    Expand-Archive -Path $ptZip -DestinationPath $OutputDir -Force
    Write-Host "      Installed adb.exe -> $ptDest\adb.exe" -ForegroundColor Green

    # 2. scrcpy-server v5.2 (Android 17 + Virtual Display desktop mode)
    Write-Host "[2/3] Downloading scrcpy-server v5.2..." -ForegroundColor Cyan
    $scrcpyUrl = "https://github.com/Genymobile/scrcpy/releases/download/v5.2/scrcpy-server-v5.2"
    $scrcpyDest = Join-Path $OutputDir "scrcpy-server"
    Invoke-WebRequest -Uri $scrcpyUrl -OutFile $scrcpyDest
    $hash = (Get-FileHash -Path $scrcpyDest -Algorithm SHA256).Hash
    Write-Host "      Installed scrcpy-server v5.2 (SHA256: $hash)" -ForegroundColor Green

    # 3. FFmpeg Windows essentials
    Write-Host "[3/3] Downloading FFmpeg Windows essentials (gyan.dev)..." -ForegroundColor Cyan
    $ffZip = Join-Path $tmp "ffmpeg.zip"
    Invoke-WebRequest -Uri "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip" -OutFile $ffZip
    $ffExtract = Join-Path $tmp "ffmpeg-extract"
    Expand-Archive -Path $ffZip -DestinationPath $ffExtract -Force
    $ffBin = Get-ChildItem -Path $ffExtract -Filter "ffmpeg.exe" -Recurse | Select-Object -First 1
    if (-not $ffBin) { throw "ffmpeg.exe not found inside downloaded archive." }
    $ffDestBin = Join-Path $OutputDir "ffmpeg\bin"
    New-Item -ItemType Directory -Force -Path $ffDestBin | Out-Null
    Copy-Item -Path $ffBin.FullName -Destination (Join-Path $ffDestBin "ffmpeg.exe") -Force
    Write-Host "      Installed ffmpeg.exe -> $ffDestBin\ffmpeg.exe" -ForegroundColor Green

    Write-Host "`nAll runtime tools downloaded to: $OutputDir" -ForegroundColor Green
    Write-Host "Review THIRD_PARTY_NOTICES.md for upstream license terms before redistribution."
}
finally {
    if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp }
}
