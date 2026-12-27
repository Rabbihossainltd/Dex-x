# Building DEX-X

## Requirements

- **.NET 8 SDK** (verified with `8.0.428`)
- Optional on Windows for MSI packaging: **WiX Toolset v4 SDK** (`WixToolset.Sdk/4.0.5`)

## Build & Test (Windows PowerShell)

```powershell
# Download official adb.exe, scrcpy-server v3.1, and ffmpeg.exe into .\tools\
.\scripts\fetch-runtime-tools.ps1

# Restore, compile Release, and run all 4 test suites
.\scripts\build-windows.ps1 -Configuration Release

# Publish runnable Windows x64 folder (framework-dependent)
.\scripts\publish-release.ps1

# Publish self-contained (no .NET runtime pre-install required)
.\scripts\publish-release.ps1 -SelfContained

# Publish and build WiX v4 MSI installer (Windows host)
.\scripts\publish-release.ps1 -SelfContained -BuildMsi
```

## Build & Test (Cross-Compile on Linux / CI)

WPF projects compile on Linux .NET 8 SDK because `DexX.App.csproj` enables `<EnableWindowsTargeting>true</EnableWindowsTargeting>`.

```bash
dotnet restore DEX-X.sln
dotnet build DEX-X.sln -c Release --no-restore
dotnet test DEX-X.sln -c Release --no-build
```

The produced Windows binary is located at:
`src/DexX.App/bin/Release/net8.0-windows/win-x64/DexX.App.exe`

Verified binary format in build environment:
`PE32+ executable for MS Windows 6.00 (GUI), x86-64, 6 sections`.

## Build & Test (Linux Desktop — Avalonia `DexX.Desktop`)

```bash
# Check/install adb, ffmpeg, audio backend, and download scrcpy-server v3.1
./scripts/fetch-runtime-tools.sh

# Build all 13 projects (including DexX.Desktop & preserved DexX.App WPF) and run all tests
./scripts/build-linux.sh

# Publish self-contained Linux x64 portable archive + dex-x.desktop entry
./scripts/publish-linux.sh
```

Output archive: `artifacts/dex-x-linux-x64.tar.gz` (contains `DexX.Desktop`, `dex-x.desktop`, `README.md`, `THIRD_PARTY_NOTICES.md`).

To run explicitly under XWayland on a Wayland session:
```bash
AVALONIA_USE_X11=1 ./DexX.Desktop
```

## Notes

- Two desktop UI heads currently coexist cleanly:
  - **`src/DexX.Desktop`** (Avalonia UI 11, `net8.0`, targets **Windows 10/11 + Linux X11/Wayland** via `SharedAppController` / `DexX.Platform`).
  - **`src/DexX.App`** (WPF, `net8.0-windows`, preserved untouched for Windows safety until Avalonia passes full hardware parity).
- Third-party binaries (`adb`, `scrcpy-server`, `ffmpeg`) are intentionally **not** committed to the repository.
- On first launch without `tools/`, DEX-X honestly reports each missing runtime tool on Dashboard and Diagnostics and lets you browse to existing copies in **Settings → Tool Paths**.
