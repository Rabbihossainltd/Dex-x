# Changelog

## [1.0.0] — 2026-12-27 (Initial Implementation)

### Added
- Complete modular .NET 8 solution (`DexX.Core`, `DexX.Diagnostics`, `DexX.Device`, `DexX.Streaming`, `DexX.Input`, `DexX.Transfer`, `DexX.App`).
- Explicit 11-state `SessionStateMachine` with transition validation and safe disconnect/recovery handling.
- Safe process execution (`SafeProcessRunner` via `ArgumentList`) and `ProcessTracker` orphan cleanup.
- Real ADB discovery, multi-device enumeration, state parsing, property/capability inspection, app launcher, and explicit user-confirmed ADB server restart.
- Exact `Genymobile/scrcpy` v3.1 binary wire-protocol client (`tunnel_forward=true`, `scid` isolation, 64-byte device meta, codec headers, SPS/PPS config merger, big-endian control messages, incremental device message deserializer).
- Isolated FFmpeg subprocess video decoder with hardware acceleration probing (`d3d11va`, `dxva2`, `qsv`, `cuda`), automatic software fallback, reusable double-buffer, and frame-coalesced `WriteableBitmap` display.
- Android audio streaming via FFmpeg → `NAudio` (`WaveOutEvent`, bounded 250 ms buffer, mute/volume) with graceful fallback when unsupported.
- Low-overhead stream-to-disk MKV recording (`ffmpeg -c copy`) and screenshot capture.
- Real keyboard/mouse input engine with Play/Edit separation, anti-stuck `ReleaseAllActiveInputs()` (`Ctrl+Alt+R`, focus loss, mode toggle, disconnect), normalized `[0..1]` visual mapping editor (Single Tap, Press-and-Hold, Repeated Tap, Directional Pad), conflict warnings, undo/redo, and strictly validated JSON profile import/export.
- User-initiated PC↔Phone file transfers with progress, speed, cancel cleanup, and conflict protection.
- Opt-in clipboard sync (disabled by default).
- Structured rotating logger and sanitized `.zip` diagnostics support bundles.
- Clean Windows WPF desktop UI (Light default + Dark theme, DPI-aware, 7 required screens).
- PowerShell tooling (`fetch-runtime-tools.ps1`, `build-windows.ps1`, `publish-release.ps1`) and WiX v4 installer definition (`installer/DexX.Installer.wixproj`).
- 46 passing automated unit & loopback integration tests (including strict-review regressions).

### Changed (Strict Engineering Review — 2026-12-27)
- Hardened `ScrcpySessionClient` with split priority/droppable control channels (UP/DOWN/KEY events never dropped), dynamic H.264 SPS rotation restart via `H264SpsParser`, immediate audio socket closure when audio codec disabled/errored, and `StreamStarted` cancellation guard.
- Reworked `FfmpegVideoDecoder` with 3-slot BGRA frame pool, accurate `DropOldest` drop counting & `QueueDepth`, 2-second sliding-window bitrate, throttled `RESET_VIDEO` request, runtime HW→SW fallback, and bounded 2-second shutdown.
- Fixed `FfmpegAudioDecoder` bounded stop wait and added `FfmpegStreamRecorder` stderr reader/`RecordingError` surfacing.
- Fixed `FileTransferService` data-loss bug on failed Overwrite transfers and routed transfers through `SafeProcessRunner`/`ProcessTracker`.
- Fixed `InputRuntimeEngine` repeater `isDown` pairing and unmatched `HandleDirectMouseUp` guard.
- Wired `AppController` for `StreamError`, `VideoSizeChanged`, `RecordingError`, guarded async `Disconnected`, real FFmpeg version probing, theme application on save, and `LastSelectedDeviceSerial` preference.
- Upgraded `StreamView`, `ControlsView`, `SettingsView`, `DeviceView`, `DashboardView`, `DiagnosticsView`, and `MainWindow` for responsive toolbars, accurate mouse capture/aux buttons, distinct PLAY/EDIT color state, `Escape` key-capture cancel, preserved profile selection, live-frame preview reuse, 9:16 guide, `PathSettings` + Browse + numeric validation, `"Unknown"` resolution fallback, `ConfirmBeforeRestartingAdb`, and `StreamView.Cleanup()` timer teardown.

### Known Gaps Requiring Windows / Hardware Host
- Physical USB Android device acceptance tests (AT-01..AT-09) and 60-minute soak test not yet executed.
- Windows interactive GUI/DPI scaling verification (100%, 125%, 150%) and WiX MSI build require a Windows host.
