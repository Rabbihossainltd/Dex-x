#Requires -Version 5.1
param(
    [string]$OutputDir = (Join-Path $PSScriptRoot "..\dist\win-x64"),
    [switch]$SelfContained,
    [switch]$BuildMsi
)

$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..")
Push-Location $root
try {
    New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
    $scArg = if ($SelfContained) { "true" } else { "false" }

    Write-Host "Publishing DexX.App (win-x64, self-contained=$scArg)..." -ForegroundColor Cyan
    dotnet publish "src\DexX.App\DexX.App.csproj" `
        -c Release `
        -r win-x64 `
        --self-contained $scArg `
        -o $OutputDir

    $toolsSrc = Join-Path $root "tools"
    if (Test-Path $toolsSrc) {
        Write-Host "Bundling external tools directory..." -ForegroundColor Cyan
        Copy-Item -Path $toolsSrc -Destination (Join-Path $OutputDir "tools") -Recurse -Force
    }
    else {
        Write-Warning "tools\ directory not found. Run scripts\fetch-runtime-tools.ps1 or configure tool paths in Settings."
    }

    Copy-Item "README.md", "THIRD_PARTY_NOTICES.md", "PRIVACY_AND_SECURITY.md", "CHANGELOG.md" -Destination $OutputDir -Force

    if ($BuildMsi) {
        Write-Host "Building WiX v4 MSI installer..." -ForegroundColor Cyan
        dotnet build "installer\DexX.Installer.wixproj" -c Release -p:PublishDir="$OutputDir"
    }

    Write-Host "`nRelease output ready at: $OutputDir" -ForegroundColor Green
}
finally {
    Pop-Location
}
