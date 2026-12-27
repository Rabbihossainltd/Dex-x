# DEX-X Implementation Plan & Requirement Checklist

> **Specification:** `DEX-X.md` (mandatory product contract)  
> **Last updated:** 2026-12-27  
> **Status legend:**  
> - `[ ]` Not started  
> - `[-]` Implemented and compiled (`0` warnings / `0` errors), pending Windows GUI or physical USB Android hardware runtime verification  
> - `[x]` Implemented and verified with automated tests / build evidence  
> - `[!]` Blocked in this Linux sandbox (requires physical Android phone over USB and/or Windows 10/11 desktop host)

---

## Phase 0 — Repository & Environment Audit

- [x] Read entire `DEX-X.md` specification (44,216 bytes, 1,036 lines).
- [x] Audit repository structure (empty workspace containing only `uploads/DEX-X.md`).
- [x] Verify .NET 8.0.428 SDK and WPF `net8.0-windows` (`win-x64`) cross-compilation producing real `PE32+` GUI executable.
- [x] Verify official `Genymobile/scrcpy` v3.1 wire protocol headers (`control_msg.h`, `control_msg.c`, `demuxer.c`, `device_msg.h`, `device_msg.c`, `binary.h`, `DesktopConnection.java`, `Options.java`).
- [x] Copy `DEX-X.md` to repository root, create `IMPLEMENTATION_PLAN.md` and `ARCHITECTURE_DECISIONS.md`.

---

## Phase 1 — Foundation, Diagnostics & ADB

- [x] **FR-001 (P0):** Dashboard view implemented & compiled with real connection status (`ConnectionState`) and next steps; `[-]`: interactive Windows UI pending host check.
- [x] **FR-002 (P0):** Missing/unusable ADB detection (`ToolLocator`, `AdbClient.CheckAvailabilityAsync`, `ErrorCatalog.AdbMissing`).
- [-] **FR-003 (P0):** First-time Android onboarding guide (Developer Options, USB debugging, RSA prompt) compiled in `DashboardView`.
- [x] **FR-004 (P0):** Multi-device selection model (`SessionManager.SelectDevice`) and `DashboardView` device selector ComboBox.
- [-] **FR-005 (P0):** Loading, empty, success, warning, and error states implemented across all 7 views.
- [-] **FR-006 (P1):** Global keyboard shortcuts (`Ctrl+Alt+R`, `F11`, `Esc`, `Ctrl+E`) and Shortcuts dialog in `MainWindow`.
- [x] **FR-007 (P1):** UI preference persistence (window width/height/maximized, theme, scale mode) via `JsonSettingsStore`.
- [x] **FR-010 (P0):** ADB availability and version parsing verified (`AdbOutputParserTests`).
- [x] **FR-011 (P0):** Real `adb devices -l` enumeration & parsing verified (`AdbOutputParserTests`).
- [x] **FR-012 (P0):** Distinguishes `device`, `unauthorized`, `offline`, and no-device states verified (`SessionManagerTests`).
- [x] **FR-013 (P0):** Parses manufacturer, model, Android version, API level, `wm size` (preferring Override), and battery level (`AdbClient` / `AdbOutputParserTests`).
- [-] **FR-014 (P0):** Auto-refresh polling loop (2.5s) + manual Refresh button in `AppController` / `MainWindow`.
- [-] **FR-015 (P0):** Common USB troubleshooting fixes in `DashboardView`, `ErrorCatalog`, and `TROUBLESHOOTING.md`.
- [-] **FR-016 (P0):** Explicit confirmation dialog before `adb kill-server` / `start-server` explaining impact on other ADB tools (`DiagnosticsView`).
- [x] **FR-017 (P1):** Device selection by stable ADB serial implemented in `SessionManager`.
- [x] **FR-018 (P0):** Serial masking and path/serial sanitization verified (`CoreTests`, `DiagnosticsBundleTests`).
- [x] **FR-150 (P0):** Versioned JSON settings persistence verified (`CoreTests`).
- [x] **FR-151 (P0):** `ResetToDefaults()` implemented with confirmation dialog in `SettingsView`.
- [x] **FR-152 (P0):** Corrupt settings recovery preserving `.corrupt.<timestamp>.bak` verified (`CoreTests`).
- [x] **FR-153 (P0):** No ADB private keys or authorization secrets stored in settings.
- [x] **FR-154 (P1):** Settings export/import stripping device serial verified (`CoreTests`).
- [x] **FR-160 (P0):** Diagnostics snapshot covers app version, OS/arch, .NET version, ADB/scrcpy/FFmpeg, device, stream, decoder, audio, input, profile, recent errors (`SupportBundleExporter`, `DiagnosticsView`).
- [x] **FR-161 (P0):** Structured timestamped severity logging (`RotatingFileLogger`).
- [x] **FR-162 (P0):** Size-capped rotating logs verified (`DiagnosticsBundleTests`).
- [x] **FR-163 (P0):** Copy diagnostics & export sanitized `.zip` support bundle verified (`DiagnosticsBundleTests`).
- [x] **FR-164 (P0):** Bundle redacts serials/user paths by default and excludes keys/personal files (`DiagnosticsBundleTests`).
- [x] **FR-165 (P0):** Explicit error reporting (`ErrorCatalog` + `DexXException` + global exception handlers + logged errors).

---

## Phase 2 — Connection Session & Video Streaming

- [x] **FR-020 (P0):** Explicit 11-state `SessionStateMachine` & `SessionManager` verified (`StateMachineTests`, `SessionManagerTests`).
- [-] **FR-021 (P0):** UI buttons dynamically disabled during `Connecting`/`Disconnecting` states.
- [x] **FR-022 (P0):** Cable removal handling in `SessionManager` (`DeviceReady`/`Streaming` → `NoDevice`) verified; physical unplug pending AT-06.
- [-] **FR-023 (P0):** Error/offline recovery state transitions & bounded shutdown wait in `ScrcpySessionClient.StopAsync`.
- [x] **FR-024 (P0):** Disconnect calls `InputEngine.ReleaseAllActiveInputs()` and stops server/decoder/recorder (`InputTests`).
- [-] **FR-025 (P0):** `ProcessTracker.KillAllOwned()` wired into `AppController.Dispose`, `OnExit`, `OnSessionEnding`, and unhandled exceptions; Windows Task Manager check pending AT-08.
- [-] **FR-026 (P1):** Explicit Connect/Reconnect action after disconnect in `MainWindow` / `DashboardView`.
- [x] **FR-030 (P0):** Real `scrcpy-server` v3.1 wire-protocol transport verified via end-to-end TCP loopback test (`ScrcpyProtocolTests`); physical phone pending AT-03.
- [-] **FR-031 (P0):** Live H.264/H.265 streaming pipeline (no screenshot polling); physical phone pending AT-03.
- [x] **FR-032 (P0):** Aspect-ratio-preserving Fit default + Stretch mode verified (`ViewportTransformTests`).
- [-] **FR-033 (P0):** Window resize & `F11` fullscreen without restarting phone session (`MainWindow`, `StreamView`).
- [x] **FR-034 (P0):** Configurable MaxSize (rounded multiple of 8), Bitrate, MaxFps, Codec (`SettingsValidator`, `ScrcpyOptionsBuilder`).
- [x] **FR-035 (P0):** `EffectiveStreamConfig` reports actual negotiated resolution, codec, decoder, audio, and control status.
- [-] **FR-036 (P0):** Version mismatch detection (`ScrcpyVersionMismatch`), decoder error reporting, corrupt packet size guard, and disconnect handling.
- [x] **FR-037 (P0):** Bounded `Channel` (`DropOldest`, video=12, audio=32) + latest-frame `Interlocked.Exchange` coalescing in `StreamView`.
- [x] **FR-038 (P0):** Fit and 1:1 Native scaling modes verified (`ViewportTransformTests`).
- [-] **FR-039 (P1):** Screen-off control (`SetDisplayPower`) with explicit warning confirmation dialog.
- [x] **FR-040 (P1):** Rotate device control message serialization (`SerializeRotateDevice`) verified (`ScrcpyProtocolTests`).
- [x] **FR-050 (P0):** Zero PC-side Android emulator code or process anywhere in repository.
- [-] **FR-051 (P0):** FFmpeg `-hwaccels` probing (`d3d11va`/`dxva2`/`qsv`/`cuda`) + automatic software fallback implemented (`FfmpegVideoDecoder`); Windows GPU test pending AT-07.
- [-] **FR-052 (P0):** Reusable double-buffer BGRA arrays + single reused `WriteableBitmap`.
- [x] **FR-053 (P0):** Bounded channels and buffers throughout streaming and audio pipelines.
- [-] **FR-054 (P0):** Async background loops keep WPF UI thread responsive.
- [x] **FR-055 (P0):** Low-Resource preset (`720px / 2 Mbps / 30 FPS / H.264`).
- [-] **FR-056 (P0):** Real measured FPS/bitrate/dropped frame stats with honest `"Not available"` when unmeasured.
- [-] **FR-057 (P1):** Effective decoder, dropped frames, resolution, bitrate exposed in Stream bar and Diagnostics.
- [x] **FR-058 (P0):** Honest performance disclaimers documented in `README.md`, `DiagnosticsSnapshot`, and `TESTING.md`.

---

## Phase 3 — Keyboard & Mouse Input

- [x] **FR-060 (P0):** Exact `scrcpy` v3.1 control serialization (`INJECT_KEYCODE`, `INJECT_TOUCH_EVENT`, `INJECT_SCROLL_EVENT`, `INJECT_TEXT`, nav) verified byte-for-byte (`ScrcpyProtocolTests`).
- [-] **FR-061 (P0):** Clear focus/Play-Edit capture indicator and release hint (`Ctrl+Alt+R`).
- [x] **FR-062 (P0):** Bidirectional coordinate mapping verified (`ViewportTransformTests`).
- [x] **FR-063 (P0):** Keyboard-to-touch execution verified (`InputTests`).
- [-] **FR-064 (P0):** Mouse-button-to-touch execution wired in `StreamView` + `InputRuntimeEngine`.
- [x] **FR-065 (P0):** Separate key-down/up tracking + `ReleaseAllActiveInputs()` verified (`InputTests`).
- [-] **FR-066 (P0):** Global `Ctrl+Alt+R` handler in `Window_PreviewKeyDown` (cannot be swallowed by game).
- [x] **FR-067 (P0):** Physical key-code table (`AndroidKeyCodes`) distinct from `SerializeInjectText`.
- [-] **FR-068 (P1):** Optional relative mouse-look touch-pan mode with explicit compatibility disclosure.
- [-] **FR-069 (P1):** Configurable mouse sensitivity and X/Y inversion.
- [x] **FR-070 (P0):** Honest game-compatibility disclosures in UI, Diagnostics, and docs.

---

## Phase 4 — Visual Game Mapping Editor & Profiles

- [-] **FR-080 (P0):** Visual mapping editor layered over captured phone screenshot preview (`ControlsView`).
- [-] **FR-081 (P0):** Add, drag-move, resize radius, edit label/binding/interval, and delete controls.
- [x] **FR-082 (P0):** Single Tap, Press-and-Hold, Repeated Tap, Directional Pad (WASD), keyboard and mouse bindings supported.
- [-] **FR-083 (P0):** Key/button badge visibly rendered on controls in both Editor and Play overlay.
- [x] **FR-084 (P0):** Duplicate/conflict detection verified (`MappingAndProfileTests`) + warning banner in `ControlsView`.
- [x] **FR-085 (P0):** `MappingUndoStack` undo/redo verified (`MappingAndProfileTests`) + confirmed Reset.
- [x] **FR-086 (P0):** Versioned JSON profile persistence verified (`MappingAndProfileTests`).
- [x] **FR-087 (P0):** Multiple profiles with optional package-name association.
- [-] **FR-088 (P0):** Manual profile dropdown in `StreamView` and list in `ControlsView`.
- [x] **FR-089 (P1):** Import/export with strict schema validation and malformed/unsafe JSON rejection verified (`MappingAndProfileTests`).
- [x] **FR-090 (P0):** Normalized `[0..1]` coordinate transforms verified (`ViewportTransformTests`).
- [x] **FR-091 (P0):** Edit mode emits zero control messages (`InputRuntimeEngineTests`).
- [x] **FR-092 (P0):** Zero fake game presets shipped.

---

## Phase 5 — Audio, Device Actions, File Transfer, Recording & Clipboard

- [-] **FR-100 (P1):** `FfmpegAudioDecoder` + `NAudioAudioSink` implemented (Opus/AAC/FLAC/RAW → 48 kHz PCM); physical Android 11+ test pending.
- [-] **FR-101 (P1):** Mute button and volume slider wired in `StreamView` and `SettingsView`.
- [x] **FR-102 (P1):** `CodecIdDisabled` (0) handled cleanly in loopback test without aborting video (`ScrcpyProtocolTests`).
- [-] **FR-103 (P1):** Single `NAudioAudioSink` instance with full stop/dispose on disconnect.
- [x] **FR-104 (P1):** Audio latency & Android 11+ restrictions documented (`README.md`, `TROUBLESHOOTING.md`, `DeviceCapabilities`).
- [-] **FR-110 (P1):** Back, Home, Recents toolbar buttons wired to `InputEngine.SendNavigationAction`.
- [-] **FR-111 (P1):** Screenshot capture saves PNG from live `WriteableBitmap` or falls back to `adb exec-out screencap -p`.
- [-] **FR-112 (P1):** App list & validated package launcher in `DeviceView` (`PathAndPackageValidator.IsValidPackageName` verified).
- [x] **FR-113 (P1):** Rotate command wired & serialized (`ScrcpyProtocolTests`).
- [-] **FR-114 (P1):** Action failures display accurate user-facing messages and log details.
- [-] **FR-120..FR-125 (P1):** `FileTransferService` + `FilesView` implement user-initiated PC↔Phone transfers, progress/speed regex parsing, cancel + temp partial file cleanup, conflict policies (`Ask`/`Rename`/`Skip`/`Overwrite`), path validation, and error classification. Physical ADB transfer test pending.
- [-] **FR-130..FR-132 (P2):** Opt-in clipboard sync (disabled by default, verified clamped by `SettingsValidator`), direction selector in `SettingsView`.
- [-] **FR-140..FR-144 (P1):** Stream-to-disk MKV recording via `FfmpegStreamRecorder` (`-c copy`, bounded queue, elapsed time, stop/finalize); live FFmpeg run pending Windows/tool host.

---

## Phase 6 — Build, Tests, Scripts, Installer & Documentation

- [x] Solution builds cleanly in Release mode: **`0 Warning(s), 0 Error(s)`** across all 11 projects.
- [x] `dotnet test DEX-X.sln -c Release`: **46 passed, 0 failed, 0 skipped** (Core 13, Device 14, Input 9, Integration 10).
- [x] `dotnet publish src/DexX.App/DexX.App.csproj -c Release -r win-x64 --self-contained false`: succeeded, verified `DexX.App.exe` is `PE32+ executable for MS Windows 6.00 (GUI), x86-64, 6 sections` (149K exe, 144K dll).
- [x] PowerShell scripts created: `scripts/fetch-runtime-tools.ps1`, `scripts/build-windows.ps1`, `scripts/publish-release.ps1`.
- [-] WiX v4 installer project created (`installer/DexX.Installer.wixproj`, `installer/Package.wxs`) — MSI compile requires Windows host with WiX SDK.
- [x] Full documentation suite created: `README.md`, `DEX-X.md`, `IMPLEMENTATION_PLAN.md`, `ARCHITECTURE.md`, `ARCHITECTURE_DECISIONS.md`, `BUILDING.md`, `TESTING.md`, `TROUBLESHOOTING.md`, `PRIVACY_AND_SECURITY.md`, `THIRD_PARTY_NOTICES.md`, `CHANGELOG.md`, `docs/COMPATIBILITY_MATRIX.md`.

---

## Mandatory Hardware Acceptance Tests (Release Gate — Section 10.4)

- [!] **AT-01 — First connection:** Blocked (no physical Android phone or Windows host in sandbox). Manual steps in `TESTING.md`.
- [!] **AT-02 — Unauthorized device:** Blocked (requires physical Android RSA dialog). Manual steps in `TESTING.md`.
- [!] **AT-03 — Live streaming:** Blocked (requires physical Android display + Windows WPF runtime). Manual steps in `TESTING.md`.
- [!] **AT-04 — Keyboard/mouse:** Blocked on physical device (protocol & anti-stuck lifecycle verified by automated tests).
- [!] **AT-05 — Mapping profile:** Blocked on Windows GUI (persistence, conflict, undo/redo, transform, and validation verified by automated tests).
- [!] **AT-06 — Cable removal:** Blocked on physical USB cable (disconnect state transition verified by automated tests).
- [!] **AT-07 — Low-resource operation:** Blocked (requires Windows 10 4 GB RAM baseline PC).
- [!] **AT-08 — Clean exit:** Blocked on Windows Task Manager verification.
- [!] **AT-09 — 60-minute soak test:** Blocked (requires real phone + Windows host).

---

## Strict Engineering Review Pass (2026-12-27)

- [x] Fixed `FileTransferService` overwrite-failure data-loss guard & `SafeProcessRunner`/`ProcessTracker` integration (regression test verified).
- [x] Added `H264SpsParser` + dynamic portrait↔landscape decoder restart in `ScrcpySessionClient` (regression test verified).
- [x] Split `ScrcpySessionClient` control queue into priority (non-droppable) and droppable channels via `IsDroppable` (regression test verified).
- [x] Reworked `FfmpegVideoDecoder` (3-slot BGRA pool, accurate drop count & `QueueDepth`, 2s sliding bitrate, throttled `RESET_VIDEO`, runtime HW→SW fallback, bounded 2s shutdown).
- [x] Hardened `FfmpegAudioDecoder` (bounded 1s task wait on stop) and `FfmpegStreamRecorder` (stderr reader + `RecordingError` event).
- [x] Fixed `InputRuntimeEngine` repeater `isDown` pairing and unmatched `HandleDirectMouseUp` guard (regression tests verified).
- [x] Wired `AppController` (`StreamError`, `VideoSizeChanged`, `RecordingError`, guarded async `Disconnected`, FFmpeg version probe, theme application on save, `LastSelectedDeviceSerial` preference — regression test verified).
- [x] Fixed UX & safety issues across `StreamView`, `ControlsView`, `SettingsView`, `DeviceView`, `DashboardView`, `DiagnosticsView`, and `MainWindow` (compiled cleanly; Windows interactive runtime verification remains pending).
- [!] **V1 Release Gate Status:** **NOT released** — AT-01..AT-09 physical USB Android & Windows 10/11 runtime tests **and** cross-platform Linux support (`AT-L01`..`AT-L08`) remain mandatory before release.

---

## Phase 7 — Cross-Platform Support (Windows + Linux Desktop, per ADR-008)

> Status: **`1.0.0-rc1` — `PASS — Ready for Hardware Validation` (NOT V1 GA).** Debug & Release build `0` warnings / `0` errors, **64/64** automated tests, full Linux package tests (`PKG-01..09`), and X11 `Xvfb` GUI tests pass with 12 real defects fixed (see `TESTING_REPORT.md`). `src/DexX.App` (WPF) preserved untouched. Hardware, native Wayland, real `adb`/`ffmpeg`/audio, and Windows interactive tests remain **`BLOCKED`**.

- [x] Update `DEX-X.md` to declare Windows 10/11 and Linux desktop (X11 & Wayland) as official target platforms and update dual-platform release gate.
- [x] Audit entire codebase for Windows-only coupling (`DexX.Core`, `DexX.Diagnostics`, `DexX.Device`, `DexX.Streaming`, `DexX.Input`, `DexX.Transfer` already target `net8.0`; only `DexX.App` WPF + `NAudio` is Windows-locked).
- [x] Evaluate cross-platform UI frameworks and document `ADR-008` recommending **Avalonia UI 11** (preserving `DexX.App` WPF intact until parity is verified).
- [x] Update `ARCHITECTURE.md`, `TESTING.md`, `BUILDING.md`, `TROUBLESHOOTING.md`, and `docs/COMPATIBILITY_MATRIX.md` with Linux X11/Wayland architecture, test plan, and matrix rows.
- [x] **Phase 7.1 — Platform Abstractions (`DexX.Core` + `DexX.Platform`):** `IPlatformPaths` (Windows `LocalApplicationData` vs Linux XDG), `IDisplayServerInfo` (X11/Wayland/XWayland/Windows detection), `HardwareAccelProbe` (`/dev/dri/renderD*` VAAPI check), `DecoderPreference.Vaapi` (appended safely at ordinal 6), OS-aware `ErrorCatalog` strings, `DexXErrorCode.LinuxUdevPermissionDenied` in `AdbOutputParser`, extended Linux paths in `ToolLocator`, cross-framework `AndroidKeyCodes` token aliases (verified by automated tests).
- [x] **Phase 7.2 — Linux Audio Sink & Shared Orchestration (`DexX.Platform`):** `SubprocessAudioSink` (`pw-play` → `paplay` → `aplay` runtime fallback) + UI-independent `SharedAppController` (zero WPF/Avalonia deps; `DexX.App` WPF untouched).
- [x] **Phase 7.3–7.4 — Avalonia UI 11 Desktop Shell (`src/DexX.Desktop`):** Implemented all 7 views (`Dashboard`, `Device`, `Stream`, `Controls`, `Files`, `Diagnostics`, `Settings`), Light/Dark themes, coalesced BGRA32 `WriteableBitmap` video rendering, `TopLevel.StorageProvider`, `TopLevel.Clipboard`, X11/Wayland runtime detection + `AVALONIA_USE_X11=1` XWayland option, and full parity with strict-review fixes.
- [x] **Phase 7.5 — Build, Publish & Linux Tooling:** Added `scripts/fetch-runtime-tools.sh`, `scripts/build-linux.sh`, `scripts/publish-linux.sh`, `packaging/linux/dex-x.desktop`. Verified `linux-x64` ELF x86-64 `DexX.Desktop`, `win-x64` PE32+ `DexX.Desktop.exe`, and preserved `win-x64` PE32+ `DexX.App.exe` (WPF). 56/56 automated tests passed.
- [!] **Phase 7.6 — Dual-Platform Hardware & Interactive GUI Testing:** Final pre-hardware RC1 validation completed with verdict **`PASS — Ready for Hardware Validation`** — **64/64 tests pass in both Debug & Release (`0` warnings, `0` errors), full Linux package suite (`PKG-01..PKG-09`) verified, real X11 `Xvfb` GUI (`920×600`, `1280×720`, `F11`/`Esc`, Light & Dark), 12 real bugs/defects fixed (incl. `SharedAppController` concurrent `Dispose` race, `F11` fullscreen grid collapse, `fetch-runtime-tools` path bug, and `install-desktop-entry.sh`)** — see `TESTING_REPORT.md`. Physical USB Android, native Wayland, real `adb`/`ffmpeg`/audio, Windows 10/11 interactive GUI (`AT-01`..`AT-09`, `AT-L01`..`AT-L08`), and 4 GB RAM baseline profiling remain **`BLOCKED`** before retiring WPF or releasing V1.


