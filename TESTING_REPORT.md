# DEX-X 1.0.0-rc1 — Final Validation Report

> **Date:** 2026-12-27  
> **Release Candidate:** `dex-x-1.0.0-rc1` (Pre-Hardware Release Candidate — **NOT V1 GA / NOT Production Ready**)  
> **Overall Verdict:** **`PASS — Ready for Hardware Validation`**  
> *(All runnable packaging, build, automated regression, concurrency/stress, and Linux X11 GUI tests passed with zero known unresolved critical/high defects. Physical Android USB, native Wayland, real `adb`/`ffmpeg`/audio, and Windows 10/11 runtime tests are explicitly **`BLOCKED`** due to environment limitations and must be executed on real hardware before declaring V1 Ready.)*

---

## 1. Test Environment

| Property | Value |
| --- | --- |
| **Host OS / Kernel** | Debian GNU/Linux 13 (trixie) x86_64, Linux `6.1.190+` |
| **RAM / Swap** | `1.9 GiB` RAM, `0` swap |
| **.NET SDK / Runtime** | SDK `8.0.428` (`/home/user/.local/dotnet`), Runtime `.NET 8.0.34` |
| **GUI / X11 Tools Available** | `Xvfb`, `xvfb-run`, `xdotool`, `scrot`, `import`, `convert`, `python3`+`PIL`, `libX11.so.6`, `libGL.so.1`, `libwayland-client.so.0`, `libfontconfig.so.1` |
| **Unavailable (`BLOCKED`)** | Physical USB Android device, Windows 10/11 host, native Wayland compositor (`weston`/`sway`/`mutter`), `adb`, `ffmpeg`/`ffprobe`, `pw-play`/`paplay`/`aplay`, `xclip`/`xsel`/`wl-copy`/`wl-paste`, `/dev/dri` (VAAPI GPU), 4 GB RAM baseline PC |

---

## 2. Final Test Results Matrix

### 2.1 Linux Package Testing (`PKG-*`)

| Test ID | Test Description | Environment | Status | Actual Result | Evidence |
| --- | --- | --- | --- | --- | --- |
| PKG-01 | Archive integrity, SHA-256 & extraction | Linux x64 | PASS | All 3 archives verified `OK` by `sha256sum -c`; `dex-x-1.0.0-rc1-linux-x64.tar.gz` (53 entries, 8.6 MB) extracted with exit `0` (rebuilt hash `6a80bad9...`). | `test-logs/pkg_validation.log`, `test-logs/release_files.log` |
| PKG-02 | Executable permissions | Linux x64 | PASS | `-rwxr-xr-x` verified on `DexX.Desktop`, `fetch-runtime-tools.sh`, and `install-desktop-entry.sh`. | `test-logs/pkg_validation.log` |
| PKG-03 | Missing `.NET 8 Runtime` error message | Linux x64 (`env -i`) | PASS | Clean exit code `131` with actionable message: `You must install .NET to run this application... Failed to resolve libhostfxr.so [not found]. Error code: 0x80008083`. | `test-logs/missing_dotnet.err` |
| PKG-04 | Launch with `.NET 8 Runtime` installed | Linux x64 (`Xvfb :99`) | PASS | Launched `DexX.Desktop` cleanly, window `1280x720`, `0` stdout / `0` stderr bytes. | `test-logs/pkg_validation.log`, `test-logs/gui_and_perf.log` |
| PKG-05 | Launch from different working directory (`cwd=/tmp`) | Linux x64 (`Xvfb :99`) | PASS | `env -C /tmp .../DexX.Desktop` launched cleanly and initialized XDG config/data paths properly. | `test-logs/gui_and_perf.log` |
| PKG-06 | `dex-x.desktop` launcher & `install-desktop-entry.sh` | Linux x64 | PASS | Installer wrote valid `~/.local/share/applications/dex-x.desktop` with quoted absolute `Exec`, `Path`, `StartupWMClass=DexX.Desktop`; template updated with `StartupNotify=true`. Python INI parser verified `PASS` (`desktop-file-validate` not installed). | `test-logs/pkg_validation.log` |
| PKG-07 | `fetch-runtime-tools.sh` path resolution & download | Linux x64 | PASS | After fixing root-path bug, script resolved `Target directory: .../linux-x64/tools`, downloaded real `scrcpy-server` v3.1 into `./tools/scrcpy-server`, and did **not** create `../tools`. | `test-logs/pkg_validation.log` |
| PKG-08 | Missing `adb` / `ffmpeg` error handling | Linux x64 (`Xvfb :99`) | PASS | App stayed responsive, reported honest `ADB Unavailable` / `Missing` states with Linux distro install commands (`apt`/`dnf`/`pacman`) and `udev` note. | `test-screenshots/final-rc1/gui_01_light_1280x720.png`, `gui_06_diagnostics.png` |
| PKG-09 | Clean `SIGTERM` exit & process cleanup | Linux x64 (`Xvfb :99`) | PASS | Direct `kill -TERM $APP_PID` exited cleanly; `0` orphan `DexX.Desktop` processes remaining; `0` stdout / `0` stderr bytes. | `test-logs/gui_and_perf.log` |

### 2.2 Linux Application GUI Testing (`GUI-*`)

| Test ID | Test Description | Environment | Status | Actual Result | Evidence |
| --- | --- | --- | --- | --- | --- |
| GUI-01 | Application launch & all 7 views | X11 (`Xvfb :99`, 1366×768×24) | PASS | `Dashboard`, `Device`, `Stream`, `Controls`, `Files`, `Diagnostics`, `Settings` all rendered cleanly without crash, freeze, or console errors. | `test-screenshots/final-rc1/`, `test-screenshots/` |
| GUI-02 | Native Wayland launch | Linux Wayland | BLOCKED | No Wayland compositor (`weston`/`sway`/`mutter`) available in sandbox (`libwayland-client.so.0` present, compositor absent). | Sandbox probe |
| GUI-03 | Light & Dark theme rendering | X11 (`Xvfb :99`) | PASS | Both Light and Dark themes verified across views with crisp contrast, left-accent nav pills, centered buttons, and clean badge borders. | `test-screenshots/01..08_*.png`, `test-screenshots/final-rc1/` |
| GUI-04 | Window resize & minimum resolution (`920×600`) | X11 (`Xvfb :99`) | PASS | Verified `1280×720` (default fits `1366×768`) and minimum `920×600` (`Dashboard` scrollable, `Stream` toolbar/footer unclipped). | `gui_02_min_920x600_dashboard.png`, `gui_03_min_920x600_stream.png` |
| GUI-05 | Fullscreen (`F11`) & exit (`Esc`) | X11 (`Xvfb :99`) | PASS | Caught & fixed real bug (collapsed `RootGrid` col 0/row 0 to `0`). Retest verified edge-to-edge fullscreen and clean `Esc` restore (`stdout=0B, stderr=0B`). Note: Xvfb lacks a WM, so window geometry stayed `1280×720`; real monitor fullscreen remains a hardware check. | `gui_04_fullscreen_f11_fixed.png`, `gui_04_after_esc_restored.png` |
| GUI-06 | Settings, profile save/load, import/export | X11 + xUnit | PASS | XDG `settings.json` & `profiles/final-val-profile.json` loaded live in GUI (`Final Val Profile (3)` rendered `W/A/S/D`, `Space`, `M-Left`); import/export, corrupt recovery & validation covered by `CoreTests` & `InputTests`. | `test-logs/gui_and_perf.log`, `gui_05_controls_loaded.png` |
| GUI-07 | File picker & clipboard integration | X11 (`Xvfb :99`) | BLOCKED | `xclip`/`xsel`/`wl-copy`/`wl-paste` not installed in sandbox; Avalonia `TopLevel.StorageProvider` and `TopLevel.Clipboard` require interactive desktop portal/clipboard daemon verification. | `test-logs/gui_and_perf.log` |
| GUI-08 | Empty, disconnected, loading & error modal states | X11 (`Xvfb :99`) | PASS | Verified `ADB Unavailable`, `No Active Screen Stream`, `"Create or select a profile first."` modal, live conflict banner (`Conflicting bindings detected: Key.Space`), and `Diagnostics` snapshot (`Debian GNU/Linux 13`, `.NET 8.0.34`). | `test-screenshots/05_dark_controls_badges.png`, `test-screenshots/final-rc1/gui_06_diagnostics.png` |

### 2.3 Automated Regression & Build Testing (`REG-*`)

| Test ID | Test Description | Environment | Status | Actual Result | Evidence |
| --- | --- | --- | --- | --- | --- |
| REG-01 | Debug solution build (13 projects) | Linux x64 / .NET 8.0.428 | PASS | `Build succeeded. 0 Warning(s) 0 Error(s)` (`5.86 s`). | `test-logs/build_debug.log` |
| REG-02 | Release solution build (13 projects) | Linux x64 / .NET 8.0.428 | PASS | `Build succeeded. 0 Warning(s) 0 Error(s)` (`5.93 s`). | `test-logs/build_release.log` |
| REG-03 | Debug automated test suite | Linux x64 / VSTest 17.11.2 | PASS | **64 / 64 passed** (`Core` 13, `Device` 14, `Input` 16, `Integration` 21), `0` failed, `0` skipped. | `test-logs/test_debug.log` |
| REG-04 | Release automated test suite | Linux x64 / VSTest 17.11.2 | PASS | **64 / 64 passed** (`Core` 13, `Device` 14, `Input` 16, `Integration` 21), `0` failed, `0` skipped. | `test-logs/test_release.log` |
| REG-05 | Binary formats & `NAudio` isolation | Linux x64 | PASS | `DexX.Desktop` = ELF 64-bit x86-64 (**`0` `NAudio` DLLs**); `DexX.Desktop.exe` = PE32+ GUI (6 `NAudio` DLLs); `DexX.App.exe` = PE32+ GUI (7 `NAudio` DLLs). | `test-logs/binary_and_isolation.log` |

### 2.4 Performance, Resource & Stress Testing (`PERF-*`)

| Test ID | Test Description | Environment | Status | Actual Result | Evidence |
| --- | --- | --- | --- | --- | --- |
| PERF-01 | Idle startup & view-cycling RSS / CPU / FDs | X11 (`Xvfb :99`) | PASS | Startup (4s): `185,720 KB` RSS (~181.4 MB), `34.4%` CPU burst, `144` FDs. After all 7 views (7s): `215,508 KB` RSS (~210.5 MB), `144` FDs. After 10s idle (21s): `217,524 KB` RSS (~212.4 MB), `18.9%` CPU, `144` FDs (**zero FD leak**). | `test-logs/gui_and_perf.log` |
| PERF-02 | 250-cycle `SharedAppController` + `InputEngine` soak | Automated (.NET 8) | PASS | Zero exceptions, zero stuck keys/pointers, zero active child processes, managed heap growth `< 32 MB`. | `test-logs/test_release.log` (`DeepValidationTests`) |
| PERF-03 | Concurrent disconnect & shutdown race (50 rounds) | Automated (.NET 8) | PASS | Caught & fixed **real `ObjectDisposedException` on `_disconnectLock` (`SemaphoreSlim`)** in `SharedAppController.cs`. Retest passed 50/50 concurrent rounds cleanly. | `test-logs/test_debug.log`, `test-logs/test_release.log` |
| PERF-04 | Loopback 500-MOVE flood & priority `UP` survival | Automated (.NET 8) | PASS | Non-droppable `UP` control event preserved under 500 droppable `MOVE` flood; dynamic SPS rotation `1080×1920`→`1920×1080` fired cleanly. | `test-logs/test_release.log` (`DeepValidationTests`) |
| PERF-05 | 60-minute continuous real-device streaming soak | Android USB | BLOCKED | Requires physical Android phone + real `scrcpy-server` + `ffmpeg`. | Hardware checklist `AT-09` |
| PERF-06 | Low-end 4 GB RAM physical baseline profiling | Windows/Linux 4 GB | BLOCKED | Sandbox has `1.9 GiB` RAM with no physical phone/GPU/`ffmpeg` stream. | Hardware checklist Section 4 |

### 2.5 Android Device Integration (`DEV-*`, `STR-*`, `INP-*`, `AUD-*`, `TX-*`)

| Test ID | Test Description | Environment | Status | Actual Result | Evidence |
| --- | --- | --- | --- | --- | --- |
| DEV-01 | Real ADB device discovery & USB authorization | Android USB | BLOCKED | No physical Android device or `adb` binary. *(Mock Linux `adb` subprocess test passed separately in `DeepValidationTests` — not counted as hardware PASS.)* | `test-logs/test_release.log` |
| DEV-02 | Real USB RSA unauthorized/offline/`udev` flow | Android USB / Linux | BLOCKED | Requires physical phone & `51-android.rules` USB hardware test (`AT-02`, `AT-L01`). | `HARDWARE_VALIDATION_CHECKLIST.md` |
| DEV-03 | Real cable removal & reconnect recovery | Android USB | BLOCKED | Requires physical USB cable unplug during active session (`AT-06`, `AT-L07`). | `HARDWARE_VALIDATION_CHECKLIST.md` |
| STR-01 | Live H.264/H.265 streaming, FPS & latency | Android USB | BLOCKED | Requires real `scrcpy-server` v3.1 + `ffmpeg` + physical phone (`AT-03`, `AT-L02`). | `HARDWARE_VALIDATION_CHECKLIST.md` |
| STR-02 | Real phone rotation & decoder restart | Android USB | BLOCKED | Requires physical phone. *(Loopback dynamic SPS rotation `1080×1920`→`1920×1080` verified separately in `DeepValidationTests`.)* | `test-logs/test_release.log` |
| STR-03 | Real MKV screen recording (`ffmpeg -c copy`) | Android USB | BLOCKED | `ffmpeg` absent. *(Subprocess failure `RecordingError` surfacing verified separately in `DeepValidationTests`.)* | `test-logs/test_release.log` |
| INP-01 | Real game touch/key/mouse input & anti-stuck | Android USB | BLOCKED | Requires physical phone & live game (`AT-04`, `AT-L03`). | `HARDWARE_VALIDATION_CHECKLIST.md` |
| AUD-01 | Linux audio playback (`pw-play`/`paplay`/`aplay`) | Linux | BLOCKED | Audio utilities absent from sandbox; graceful `NullAudioSink` fallback verified live on Dashboard & unit tests. | `test-screenshots/01_light_dashboard.png` |
| TX-01 | Real PC↔Phone file transfer (spaces & Unicode) | Android USB | BLOCKED | No real phone/`adb`. *(Mock `adb` executable spaces/Unicode atomic pull test passed separately in `DeepValidationTests`.)* | `test-logs/test_release.log` |

### 2.6 Windows Compatibility (`WIN-*`)

| Test ID | Test Description | Environment | Status | Actual Result | Evidence |
| --- | --- | --- | --- | --- | --- |
| WIN-01 | `win-x64` Avalonia & WPF cross-compile + publish | Linux host → `win-x64` | PASS | Both `DexX.Desktop.exe` and `DexX.App.exe` published as valid `PE32+` Windows GUI executables with `NAudio*.dll` intact. | `test-logs/binary_and_isolation.log` |
| WIN-02 | Windows 10/11 Avalonia & WPF GUI launch | Windows 10/11 | BLOCKED | No Windows runtime host available (`AT-01..AT-08`). | `HARDWARE_VALIDATION_CHECKLIST.md` |
| WIN-03 | Windows ADB, streaming, input, rotation & fullscreen | Windows 10/11 + USB | BLOCKED | No Windows runtime host or Android phone. | `HARDWARE_VALIDATION_CHECKLIST.md` |
| WIN-04 | `NAudio` live audio backend playback | Windows 10/11 | BLOCKED | Requires Windows WASAPI/audio stack. | `HARDWARE_VALIDATION_CHECKLIST.md` |
| WIN-05 | Windows profiles, settings, file transfer & MSI | Windows 10/11 | BLOCKED | Requires Windows host & WiX v4 SDK. | `HARDWARE_VALIDATION_CHECKLIST.md` |
| WIN-06 | Windows clean exit & Task Manager check | Windows 10/11 | BLOCKED | Requires Windows Task Manager (`AT-08`). | `HARDWARE_VALIDATION_CHECKLIST.md` |

---

## 3. Defects Found & Fixed Across Validation (12 Total)

| # | Severity | File(s) | Root Cause & Fix | Verified |
| --- | --- | --- | --- | --- |
| 1 | **High** | `src/DexX.Platform/SharedAppController.cs` | Concurrent `DisconnectSessionAsync()` + `Dispose()` threw **`ObjectDisposedException` on `_disconnectLock` (`SemaphoreSlim`)**. Switched `_disposed` to atomic `Interlocked.Exchange`, added pre/post-lock `IsDisposed` guards + `ObjectDisposedException`/`OperationCanceledException` shutdown catch, removed premature `_disconnectLock.Dispose()`. | 50-round race test **PASS** (Debug & Release) |
| 2 | **Medium** | `src/DexX.Desktop/MainWindow.axaml(.cs)` | Pressing `F11` fullscreen hid sidebar/header but left `216px` left & `54px` top blank bands (unlike WPF). Collapsed `RootGrid.ColumnDefinitions[0]` & `RowDefinitions[0]` to `0` on fullscreen and restored on `Esc`; updated default `Height="720"`. | Verified in `gui_04_fullscreen_f11_fixed.png` & `gui_04_after_esc_restored.png` |
| 3 | **Medium** | `scripts/fetch-runtime-tools.sh` | Hardcoded `../tools` broke when run flat inside extracted `linux-x64/`. Auto-detects package vs repo layout (`./tools` vs `../tools`). | Live download placed `scrcpy-server` v3.1 in `./tools/` |
| 4 | **Medium** | `scripts/fetch-runtime-tools.ps1` | Same `..\tools` path bug when run flat inside extracted Windows RC1 zips. Fixed with `$PSScriptRoot` check. | Verified syntax & repackaged |
| 5 | **Medium** | `packaging/linux/dex-x.desktop`, `scripts/install-desktop-entry.sh` | `Exec=DexX.Desktop` fails when binary isn't on `$PATH`. Added `install-desktop-entry.sh` writing absolute quoted `Exec`/`Path` and added `StartupNotify=true`. | Verified in `pkg_validation.log` |
| 6 | **Medium** | `README.md` | Still described Windows-only WPF & `40/40` tests. Rewritten honestly for dual-platform Windows + Linux RC1, `64/64` tests, install steps & limitations. | Reviewed & bundled in all 3 RC1 archives |
| 7 | **Low** | `src/DexX.Desktop/Views/ControlsView.axaml` | `"Edit mode..."` hint overlapped `Undo`/`Redo`/`Reset` buttons. Moved to its own line. | Verified in Light & Dark screenshots |
| 8 | **Low** | `src/DexX.Desktop/Themes/AppStyles.axaml` | Sidebar `RadioButton.nav` showed default radio circles. Replaced with clean left-accent pill template. | Verified in Light & Dark screenshots |
| 9 | **Low** | `src/DexX.Desktop/Views/DeviceView.axaml` | `"Serial (masked by default):"` crowded `"—"`. Widened column 0 `180`→`215`. | Verified in `02_light_device.png` |
| 10 | **Low** | `src/DexX.Desktop/Views/StreamView.axaml` | `ProfileCombo` clipped `"(No mapping prof"`. Widened `160`→`195`. | Verified in `03_light_stream.png` |
| 11 | **Low** | `src/DexX.Core/Models/SettingsModels.cs` | Default `WindowHeight = 800` clipped `Shortcuts & Help` on `1366×768`. Lowered to `720`. | Verified in `01_light_dashboard.png` |
| 12 | **Low** | `ControlsView.axaml.cs`, `ControlsView.xaml.cs`, `DiagnosticsView.axaml`, `AppStyles.axaml` | Clipped `"Space"`/`"M-Left"` badges (min diameter `32`→`46`), tight Diagnostics snapshot (`175`→`215`), left-aligned button text (`HorizontalContentAlignment="Center"`). | Verified in `05_dark_controls_badges.png`, `07_dark_diagnostics.png` |

---

## 4. Known Limitations

- **Framework-dependent RC1 archives:** Require `.NET 8 Runtime` installed on host (`PKG-03` confirmed clean missing-runtime guidance).
- **No real hardware / Wayland / Windows interactive execution yet:** All `DEV-*`, `STR-*`, `INP-*`, `AUD-*`, `TX-*`, `WIN-02..06`, `PERF-05..06`, and `GUI-02`/`GUI-07` checks remain **`BLOCKED`**.
- **Android 11+ audio restriction** and **Wayland compositor mouse-look variance** (`AVALONIA_USE_X11=1` XWayland fallback documented).
- **WPF retirement gate:** `src/DexX.App` (WPF) must remain preserved until `DexX.Desktop` passes full Windows parity tests.

---

## 5. Final Deliverables

- **Linux RC1 Package:** `/home/user/releases/dex-x-1.0.0-rc1-linux-x64.tar.gz` (`SHA256: 6a80bad9f64e7bc8ccf175677c97d35b270538182a82905fbb1ee122d2b89407`)
- **Windows RC1 Packages:** `/home/user/releases/dex-x-1.0.0-rc1-win-x64-avalonia.zip`, `/home/user/releases/dex-x-1.0.0-rc1-win-x64-wpf.zip`, `/home/user/releases/SHA256SUMS.txt`
- **Reports & Docs:** `/home/user/TESTING_REPORT.md`, `/home/user/IMPLEMENTATION_PLAN.md`, `/home/user/HARDWARE_VALIDATION_CHECKLIST.md`, `/home/user/README.md`
- **Logs & Screenshots:** `/home/user/test-logs/`, `/home/user/test-screenshots/` (including `final-rc1/` and `gallery.html`)
