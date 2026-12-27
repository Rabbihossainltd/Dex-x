# Testing & Verification Report

## Automated Test Results (Executed 2026-12-27)

Environment: Debian 13 (trixie) x86_64, .NET 8.0.428 SDK, Release configuration.

Command:
```bash
dotnet build DEX-X.sln -c Release -v minimal
dotnet test DEX-X.sln -c Release --no-build -v minimal
```

| Test Project | Passed | Failed | Skipped | Coverage Summary |
| --- | ---: | ---: | ---: | --- |
| `DexX.Core.Tests` | 13 | 0 | 0 | State machine transitions & rejection, `ForceReset`, corrupt settings backup/recovery, value clamping, clipboard off-by-default, serial stripping on export, package validation & injection rejection, export path/serial sanitization, complete `ErrorCatalog`. |
| `DexX.Device.Tests` | 14 | 0 | 0 | `adb version` parsing, `adb devices -l` multi-device & state parsing (`device`/`offline`/`unauthorized`), `wm size` override priority, battery parsing, package list sorting, error classification, `SafeProcessRunner` spaces/non-ASCII & timeout handling, `SessionManager` full lifecycle including cable drop. |
| `DexX.Input.Tests` | 9 | 0 | 0 | `ViewportTransform` Fit letterboxing & bidirectional mapping, Stretch fill, duplicate/D-pad conflict detection, profile save/load/reject-malformed-or-unsafe, undo/redo stack, Edit-mode silence, `ReleaseAllActiveInputs` UP verification for touch + keycode, spurious `HandleDirectMouseUp` guard, `Mouse.Middle`/`Mouse.X1` bindings. |
| `DexX.Integration.Tests` | 10 | 0 | 0 | Exact `scrcpy` v3.1 control message byte layout, UTF-8 rune-safe truncation, fragmented/complete clipboard device messages, SPS/PPS `ConfigPacketMerger`, end-to-end TCP loopback `scrcpy` v3.1 session, rotating file logger + sanitized ZIP support bundle, `IsDroppable` priority classification, `H264SpsParser` cropped 1920×1080 Annex-B parsing, `FileTransferService` overwrite-failure data-loss protection (exiting `/bin/false`), `SessionManager` preferred-serial auto-selection. |
| **Total** | **46** | **0** | **0** | **0 warnings, 0 errors across 11 projects.** |

### Real Defects Caught & Fixed During Strict Review (2026-12-27)
- `FileTransferService`: overwrite transfer failure/cancellation previously deleted pre-existing remote files; now preserves pre-existing files on overwrite failure and routes transfer processes through `SafeProcessRunner`/`ProcessTracker`.
- `FfmpegVideoDecoder` + `H264SpsParser` + `ScrcpySessionClient`: added dynamic portrait↔landscape SPS resolution detection and decoder restart, 3-slot BGRA frame pool (preventing tearing), accurate drop accounting & `QueueDepth`, 2-second sliding-window bitrate, throttled `RESET_VIDEO` keyframe recovery, runtime HW→SW fallback, and bounded 2-second shutdown.
- `ScrcpySessionClient`: split control queue into unbounded priority channel (UP/DOWN/KEY/POWER/RESET) and bounded droppable channel (MOVE/HOVER/SCROLL) so rapid mouse motion can never drop a release event; closed `_audioTcp` when audio codec is disabled/errored; added cancellation check before `StreamStarted`.
- `FfmpegAudioDecoder` & `FfmpegStreamRecorder`: bounded wait before stopping audio sink; added stderr reader loop & `RecordingError` event to surface recording failures instead of silent exits.
- `InputRuntimeEngine`: paired repeater `isDown` flag so cancellation never emits orphan UP events; guarded `HandleDirectMouseUp` against unmatched releases.
- `AppController`: subscribed to `StreamError`, `VideoSizeChanged`, and `RecordingError`; wrapped async `Disconnected` handler in `try/catch`; probed/cached real FFmpeg version for diagnostics; persisted & applied theme on save; wired `LastSelectedDeviceSerial` into `SessionManager`.
- `StreamView`, `ControlsView`, `SettingsView`, `DeviceView`, `DashboardView`, `DiagnosticsView`, `MainWindow`: responsive `WrapPanel` toolbars, distinct PLAY/EDIT color state, `Escape` cancel on key capture, Mouse button binding buttons (LMB/RMB/MMB/X1/X2), preserved profile selection across save/duplicate/import, live frame preview reuse, 9:16 outline guide, `PathSettings` folder inputs + Browse dialogs + numeric validation banner, `StreamView.Cleanup()` timer stop on close, `"Unknown"` resolution fallback, `ConfirmBeforeRestartingAdb` honoring, and app-list empty state.

### Real Defect Caught During Testing
- During loopback integration testing, `ScrcpySessionClient.StopAsync()` awaited demux/control background tasks without a bounded timeout; added a 2-second `Task.WhenAny` safeguard so stalled sockets during USB unplug can never hang app shutdown.
- Aligned the loopback test mock server with `DesktopConnection.java` by sending the dummy byte immediately after accepting the video socket before accepting audio/control sockets.

## Manual Hardware Acceptance Tests (Blocked in Linux Sandbox)

Because this build sandbox has no physical Windows 10/11 desktop and no USB-attached Android phone, **none of the hardware acceptance tests below have been marked complete**. Run them on a real Windows PC + Android phone before declaring a public V1 release:

### AT-01 — First Connection
1. Launch `DexX.App.exe` with no phone connected. Confirm Dashboard shows **No Device**.
2. Plug in an authorized Android phone via USB data cable.
3. Confirm model, Android version, API level, resolution, and battery appear accurately.
4. Click **Connect & Stream** and confirm status transitions `Connecting...` → `Streaming Live`.

### AT-02 — Unauthorized Device
1. Revoke USB debugging authorizations on the phone and reconnect.
2. Confirm DEX-X shows **Unauthorized** and displays RSA approval guidance.
3. Unlock phone and tap **Allow**. Confirm DEX-X refreshes automatically to **Device Ready**.

### AT-03 — Live Streaming & Display Scaling
1. Start streaming and play animated content (or swipe home screens/game).
2. Confirm video moves continuously (check real measured FPS readout).
3. Switch `Fit`, `1:1 Native`, and `Stretch`; resize window and toggle `F11` fullscreen.
4. Confirm aspect ratio and stream stability without restarting the phone session.

### AT-04 — Keyboard & Mouse Input + Anti-Stuck Guarantee
1. Click inside the stream in `PLAY` mode and verify tap, drag, scroll, and mapped key controls.
2. Hold a mapped movement key (`W`) and either switch Windows apps (`Alt+Tab`), press `Ctrl+Alt+R`, switch to `EDIT` mode, or unplug the USB cable.
3. Confirm no touch or key remains stuck on the phone.

### AT-05 — Mapping Profiles
1. Open **Controls**, click **Capture Screen Preview**, create a profile, add Tap/Hold/Repeat/D-pad controls, verify duplicate-key conflict warning, Undo/Redo, and Save.
2. Restart DEX-X and reload the profile; verify positions persist across window resize/rotation.
3. Export JSON and re-import. Attempt to import a malformed JSON file and confirm safe rejection.

### AT-06 — Cable Removal During Active Session
1. Unplug the USB cable during live streaming (and optionally recording).
2. Confirm UI remains responsive, inputs stop, processes terminate, partial state clears, and reconnecting recovers cleanly.

### AT-07 — Low-End Windows 10 Baseline (4 GB RAM, Integrated GPU)
1. Switch to **Low-Resource** preset (`720px / 2 Mbps / 30 FPS`).
2. Record real CPU %, RAM MB, effective decoder (`d3d11va` vs software CPU), FPS, and dropped frames in `docs/COMPATIBILITY_MATRIX.md`.
3. Verify in Task Manager no Android emulator process is running.

### AT-08 — Clean Exit
1. Close DEX-X during an active streaming session.
2. Verify in Task Manager that no `adb` child helper (`app_process` forward), `ffmpeg.exe`, or `DexX.App.exe` remains running.
3. Confirm phone display and touch remain normal.

### AT-09 — 60-Minute Soak Test
1. Stream continuously for 60 minutes on real hardware.
2. Record memory trend, crashes, dropped frames, thermal notes, and reconnect behavior. Do **not** mark complete without performing this run.

## Linux Desktop Acceptance Tests (Blocked Until Avalonia Migration & Physical USB Device)

Run independently on **both X11 and Wayland** sessions (do **not** mark complete based on compilation alone):

- **AT-L01 — ADB & `udev` Permission Handling:** Verify `adb` discovery via PATH/`~/Android/Sdk/platform-tools`/`tools/`, test missing `udev` rule (`no permissions` → actionable guidance), then install `51-android.rules` and verify authorized phone detection without `root`.
- **AT-L02 — Live Streaming (X11 & Wayland):** Stream real Android screen in Avalonia desktop shell on both X11 and Wayland; verify portrait↔landscape rotation, scaling modes, fullscreen, and measured FPS/bitrate. Note effective decoder (`vaapi` / `cuda` / software CPU).
- **AT-L03 — Keyboard, Mouse & Anti-Stuck Input:** Verify taps, drags, scroll, mapped keys, D-pad, mouse aux buttons, focus loss (`Alt+Tab`), `Ctrl+Alt+R`, and `EDIT` mode release-all. Document Wayland compositor limits on relative mouse look (and test `AVALONIA_USE_X11=1` XWayland fallback).
- **AT-L04 — Mapping Profiles & Portability:** Create/save a profile on Linux, copy JSON to Windows (and vice versa), verify identical normalized positions and key mappings.
- **AT-L05 — Audio Playback:** Test Android 11+ audio on PipeWire (`pw-play`), PulseAudio (`paplay`), and fallback when unavailable (video continues cleanly).
- **AT-L06 — XDG Paths, File Transfer & Recording:** Verify config/logs/profiles under XDG dirs, PC↔Phone `adb push`/`pull` with spaces & Unicode, and MKV recording.
- **AT-L07 — Cable Removal & Recovery:** Unplug USB during active stream/recording; confirm clean teardown and reconnect.
- **AT-L08 — Clean Exit (`SIGTERM` / Process Tree):** Close DEX-X during active session; verify zero leftover `adb`/`ffmpeg`/`app_process` processes via `ps`/`pgrep`.

