# DEX-X — Cross-Platform Android USB Gaming Desktop

DEX-X is a **dual-platform desktop application for Windows 10/11 (64-bit) and Linux desktop (64-bit, X11 & Wayland)** that lets you play Android games on your PC using the **real processing power of your physically connected Android phone** over USB.

DEX-X is **not** an Android emulator. The phone runs Android, game logic, CPU/GPU workloads, and memory natively. The PC acts as a low-overhead display, audio playback, input, control-mapping, file-transfer, and diagnostics terminal.

> **Current Status (`1.0.0-rc1`):** Pre-hardware Release Candidate (**NOT V1 GA / NOT production-ready**). Release build (`0` warnings, `0` errors), Debug build, **64/64** automated tests, package checks, and real Linux X11 (`Xvfb :99`) GUI checks pass. Physical USB Android, native Wayland, real `adb`/`ffmpeg`/`scrcpy-server`/audio, and Windows 10/11 interactive runtime tests remain **`BLOCKED`** pending real hardware validation (`TESTING_REPORT.md`, `HARDWARE_VALIDATION_CHECKLIST.md`).

---

## Core Capabilities

- **Dual-platform architecture (`ADR-008`):**
  - Six shared `net8.0` libraries (`DexX.Core`, `DexX.Diagnostics`, `DexX.Device`, `DexX.Streaming`, `DexX.Input`, `DexX.Transfer`).
  - Shared `DexX.Platform` orchestration (`SharedAppController`, `AudioSinkFactory`, `SubprocessAudioSink`).
  - **`DexX.Desktop` (Avalonia UI 11):** Runs on **Windows 10/11** and **Linux desktop (X11 & Wayland)**. Zero `NAudio` assemblies in Linux builds.
  - **`DexX.App` (WPF, preserved):** Continues building and shipping for **Windows 10/11** until Avalonia passes full Windows hardware parity tests.
- **Real ADB discovery & authorization handling:** Enumerates `device`, `unauthorized`, `offline`, `no permissions` (Linux `udev`), and no-device states; supports multi-device selection; parses model, manufacturer, Android API, resolution, and battery.
- **Live screen streaming (`scrcpy-server` v3.1 protocol):** Isolated `adb forward` tunnel (`scid`-scoped), H.264/H.265 decoding via FFmpeg with hardware acceleration probing (Windows: `d3d11va`, `dxva2`, `qsv`, `cuda`; Linux: `vaapi` via `/dev/dri/renderD*`, `cuda`) + automatic software fallback, dynamic SPS rotation handling, bounded channels, and single reused frame buffer.
- **Display modes & presets:** Fit (default), 1:1 Native, Stretch, Fullscreen (`F11`/`Esc`), Low-Resource (`720px / 2 Mbps / 30 FPS`), Balanced, High Quality, and Custom presets.
- **Real keyboard & mouse input:** Priority non-droppable queue for critical `DOWN`/`UP` events, anti-stuck `ReleaseAllActiveInputs()` on focus loss / `Ctrl+Alt+R` / Edit mode / disconnect, navigation buttons (`Back`, `Home`, `Recents`, `Rotate`, `Screen Off/On`), optional best-effort relative mouse-look (with XWayland fallback on Linux Wayland).
- **Visual mapping editor & portable profiles:** Normalized `[0..1]` JSON profiles shared seamlessly between Windows and Linux; Single Tap, Press-and-Hold, Repeated Tap, WASD Directional Pad; interactive key capture; duplicate-binding conflict warnings; Undo/Redo; strict import validation. No fake presets bundled.
- **Audio, recording, transfers, clipboard & diagnostics:**
  - Android 11+ audio forwarding via `NAudio` (Windows) or `pw-play` → `paplay` → `aplay` (Linux) with graceful video-only `NullAudioSink` fallback.
  - Stream-to-disk MKV recording (`ffmpeg -c copy`), screenshot capture, PC↔Phone file transfer with spaces/Unicode support & conflict policies, opt-in clipboard sync (disabled by default), rotating size-capped logs, and sanitized `.zip` support bundles.
- **Safe process cleanup:** Every child process is tracked and terminated on disconnect, error, or exit.

---

## Installation & Quick Start

### Linux Desktop (64-bit, X11 & Wayland)

**Easiest — Self-Contained Packages (NO `.NET 8` runtime install needed!):**

- **Ubuntu / Debian / Linux Mint (`.deb`):**
  ```bash
  sudo apt install ./dex-x_1.0.0~rc1-1_amd64.deb
  dex-x
  ```
  *(Installs `/opt/dex-x/`, `/usr/bin/dex-x`, app icon, and desktop menu shortcut; automatically pulls recommended `adb`, `ffmpeg`, `curl`, and udev rules.)*
- **Any Linux Distro (`.AppImage`):**
  ```bash
  chmod +x DEX-X-1.0.0-rc1-x86_64.AppImage
  ./DEX-X-1.0.0-rc1-x86_64.AppImage
  ```
  *(For XWayland fallback on Wayland: `AVALONIA_USE_X11=1 ./DEX-X-1.0.0-rc1-x86_64.AppImage`)*
- **Runtime `scrcpy-server` v3.1 (needed once for streaming):**
  ```bash
  mkdir -p ~/.local/share/DEX-X/tools
  curl -fsSL https://github.com/Genymobile/scrcpy/releases/download/v3.1/scrcpy-server-v3.1 \
    -o ~/.local/share/DEX-X/tools/scrcpy-server
  ```

**Alternative — Portable `.tar.gz` (Framework-Dependent):**

1. **Prerequisites:** `.NET 8 Runtime`, `adb`, `ffmpeg`, `curl`, and optional audio utility (`pw-play`, `paplay`, or `aplay`):
   - **Ubuntu/Debian:** `sudo apt install -y adb ffmpeg curl android-sdk-platform-tools-common dotnet-runtime-8.0`
   - **Fedora:** `sudo dnf install -y android-tools ffmpeg curl dotnet-runtime-8.0`
   - **Arch Linux:** `sudo pacman -S --needed android-tools ffmpeg curl dotnet-runtime-8.0`
   - *(If `adb devices` shows `no permissions`, install `51-android.rules` / `android-udev-rules` and add your user to `plugdev`, then re-login — never run DEX-X as `root`.)*
2. **Extract & verify archive:**
   ```bash
   sha256sum -c SHA256SUMS.txt --ignore-missing
   tar -xzf dex-x-1.0.0-rc1-linux-x64.tar.gz && cd linux-x64
   ```
3. **Fetch runtime tools (`scrcpy-server` v3.1 into `./tools/scrcpy-server`):**
   ```bash
   ./fetch-runtime-tools.sh
   ```
4. **Launch DEX-X:**
   ```bash
   ./DexX.Desktop                        # Native X11 or Wayland session
   AVALONIA_USE_X11=1 ./DexX.Desktop     # Optional XWayland fallback on Wayland
   ```
5. **Optional application-menu launcher:**
   ```bash
   ./install-desktop-entry.sh            # Installs ~/.local/share/applications/dex-x.desktop
   ```

### Windows 10/11 (64-bit)

1. **Prerequisites:** `.NET 8 Desktop Runtime` (x64), USB data cable, and Android **USB debugging** enabled.
2. **Extract & fetch tools (PowerShell):**
   ```powershell
   Expand-Archive dex-x-1.0.0-rc1-win-x64-avalonia.zip -DestinationPath .\dex-x-av
   cd .\dex-x-av\win-x64-avalonia
   .\fetch-runtime-tools.ps1
   .\DexX.Desktop.exe
   ```
   *(The preserved WPF shell is also available in `dex-x-1.0.0-rc1-win-x64-wpf.zip` as `DexX.App.exe`.)*

### Building from Source

```bash
# Linux
./scripts/build-linux.sh
./scripts/publish-linux.sh
```

```powershell
# Windows
powershell -ExecutionPolicy Bypass -File .\scripts\build-windows.ps1
powershell -ExecutionPolicy Bypass -File .\scripts\publish-release.ps1
```

---

## Honest Limitations

- **Hardware validation pending:** Physical Android USB streaming, authorization, rotation, real `adb`/`ffmpeg`/`scrcpy-server`, Linux audio backends, native Wayland, Windows 10/11 interactive runtime, 4 GB RAM baseline profiling, and 60-minute soak testing are not yet executed.
- **Audio capture:** Requires Android 11 (API 30)+ and app/OEM `AudioPlaybackCapture` support.
- **Wayland mouse-look:** Relative pointer lock varies by compositor; use `AVALONIA_USE_X11=1` (XWayland) if needed.
- **Framework-dependent RC1 archives:** Require `.NET 8 Runtime` installed on the host.
- **Game compatibility:** Some Android games alter or reject injected touch events.

---

## Documentation

- `TESTING_REPORT.md` — Final validation matrix (`PASS` / `FAIL` / `BLOCKED`) and evidence
- `HARDWARE_VALIDATION_CHECKLIST.md` — Mandatory `AT-01..AT-09` (Windows) and `AT-L01..AT-L08` (Linux) checklist
- `DEX-X.md` — Master dual-platform specification
- `IMPLEMENTATION_PLAN.md` — Requirement-by-requirement progress
- `ARCHITECTURE.md` / `ARCHITECTURE_DECISIONS.md` — Architecture & `ADR-001..ADR-008`
- `BUILDING.md` — Reproducible build & publish steps
- `TROUBLESHOOTING.md` — USB, `udev`, ADB, stream, audio, and input fixes
- `PRIVACY_AND_SECURITY.md` — Trust model, permissions, sanitization, XDG/local logs
- `THIRD_PARTY_NOTICES.md` — Dependencies and licenses
- `docs/COMPATIBILITY_MATRIX.md` — Windows & Linux device matrix
