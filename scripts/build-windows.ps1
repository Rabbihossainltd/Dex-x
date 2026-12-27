#Requires -Version 5.1
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..")
Push-Location $root
try {
    Write-Host "Restoring & building DEX-X ($Configuration)..." -ForegroundColor Cyan
    dotnet restore DEX-X.sln
    dotnet build DEX-X.sln -c $Configuration --no-restore

    if (-not $SkipTests) {
        Write-Host "`nRunning automated test suites..." -ForegroundColor Cyan
        dotnet test DEX-X.sln -c $Configuration --no-build
    }

    Write-Host "`nBuild completed successfully." -ForegroundColor Green
}
finally {
    Pop-Location
}
