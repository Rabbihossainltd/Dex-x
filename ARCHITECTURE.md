# DEX-X Architecture

> **Status (2026-12-27):** Current implementation has 6 cross-platform `net8.0` libraries + Windows WPF `DexX.App`. Per `ADR-008`, the **proposed cross-platform target** adds platform abstractions, Linux audio/udev/XDG/VAAPI support, and a shared **Avalonia UI 11** desktop shell (`DexX.Desktop`) while preserving `DexX.App` (WPF) untouched until full parity is verified on both Windows and Linux.

## Module Layout

| Project | Target | Responsibility |
| --- | --- | --- |
| `DexX.Core` | `net8.0` | Models, interfaces (incl. proposed `IPlatformPaths`, `IPlatformCapabilities`, `IDisplayServerInfo`), `SessionStateMachine` (11 states), `ErrorCatalog`, `SettingsValidator`, `PathAndPackageValidator`, `JsonSettingsStore`. |
| `DexX.Diagnostics` | `net8.0` | `RotatingFileLogger` (size-capped rolling logs + memory ring buffer), `SupportBundleExporter` (sanitized `.zip`). |
| `DexX.Device` | `net8.0` | `ProcessTracker`, `SafeProcessRunner` (`ArgumentList`, timeouts, cancellation, kill tree), `ToolLocator`, `AdbOutputParser`, `AdbClient`, `SessionManager`. |
| `DexX.Streaming` | `net8.0` | Exact `Genymobile/scrcpy` v3.1 protocol client (`ScrcpyConstants`, `ScrcpyControlMessageSerializer` with `IsDroppable`, `ScrcpyDeviceMessageDeserializer`, `ScrcpyStreamDemuxer`, `ConfigPacketMerger`, `H264SpsParser`, `ScrcpyOptionsBuilder`, `ScrcpySessionClient` with dual priority/droppable control channels & dynamic rotation restart), `FfmpegVideoDecoder` (3-slot BGRA pool, HW→SW runtime fallback, sliding-window bitrate, throttled keyframe reset), `FfmpegAudioDecoder`, `FfmpegStreamRecorder` (stderr monitoring + `RecordingError`). |
| `DexX.Input` | `net8.0` | `MappingModels`, `ViewportTransform` (`Fit` / `NativeOneToOne` / `Stretch`), `AndroidKeyCodes`, `MappingValidator`, `ProfileStore`, `MappingUndoStack`, `InputRuntimeEngine` (anti-stuck lifecycle). |
| `DexX.Transfer` | `net8.0` | `FileTransferService` (user-initiated `adb push`/`pull`, conflict policies, temp partial rename, cancellation cleanup). |
| `DexX.App` *(existing, preserved)* | `net8.0-windows` | Existing Windows WPF desktop shell (`NAudioAudioSink`, 7 views, Light/Dark themes, DPI-aware `app.manifest`). Preserved intact until Avalonia parity is verified. |
| `DexX.Desktop` *(proposed, ADR-008)* | `net8.0` (`win-x64`, `linux-x64`) | Cross-platform **Avalonia UI 11** desktop shell targeting Windows 10/11, Linux X11, and Linux Wayland with shared `WriteableBitmap` streaming, `TopLevel.StorageProvider`, `TopLevel.Clipboard`, Light/Dark themes, and all 7 screens. |
| `DexX.Platform` *(proposed, ADR-008)* | `net8.0` | OS-specific services: XDG vs Windows `LocalApplicationData` paths, `udev` vs driver diagnostics, Linux `pw-play`/`paplay`/`aplay` audio sink vs Windows `NAudioAudioSink` wrapper, `/dev/dri/renderD128` VAAPI probe, X11 vs Wayland session detection. |

## Core Data Flow

```text
Android Phone (Physical USB)
   │  app_process scrcpy-server v3.1 (pushed to /data/local/tmp/scrcpy-server.jar)
   ▼  adb forward tcp:<ephemeral> localabstract:scrcpy_<scid>
ScrcpySessionClient
   ├─► Video socket ──► ConfigPacketMerger ──► FfmpegStreamRecorder (optional MKV -c copy)
   │                                      └──► FfmpegVideoDecoder (HW probe / SW fallback, bounded Channel<byte[]>)
   │                                                └──► StreamView (latest-frame coalesced WriteableBitmap)
   ├─► Audio socket ──► FfmpegAudioDecoder (Opus/AAC/FLAC→PCM or RAW) ──► NAudioAudioSink (bounded 250 ms buffer)
   └─► Control socket ◄── InputRuntimeEngine (keyboard, mouse, D-pad, repeaters, nav, release-all)
                      └──► ScrcpyDeviceMessageDeserializer ──► Opt-in clipboard handler
```

## Session State Machine

```text
AdbUnavailable ↔ NoDevice ↔ DeviceUnauthorized ↔ DeviceOffline ↔ DeviceReady
                                                                      │
                                                                      ▼
                                                                 Connecting
                                                                   │    │
                                                                   ▼    ▼
                                                              Connected/Streaming ↔ Recovering
                                                                   │
                                                                   ▼
                                                             Disconnecting ──► DeviceReady / NoDevice / Offline / Error
```

Invalid transitions (such as `NoDevice → Streaming`) are explicitly rejected by `SessionStateMachine`.

## Process & Resource Ownership

- Every external binary is executed with `ProcessStartInfo.ArgumentList` (no `cmd.exe` or shell string concatenation).
- All long-running processes (`adb shell app_process`, video `ffmpeg`, audio `ffmpeg`, recording `ffmpeg`, and `adb push`/`pull` file transfers via `FileTransferService`) register inside `ProcessTracker` and run via `SafeProcessRunner` so closing the app or cancelling safely terminates child process trees.
- On disconnect, cable drop, unhandled exception, Windows session ending, or window close:
  1. `InputRuntimeEngine.ReleaseAllActiveInputs()` sends UP events for all held touches, D-pad sticks, repeaters, and Android keycodes.
  2. `FfmpegStreamRecorder.StopAsync()` closes stdin cleanly so the MKV header finalizes.
  3. `ScrcpySessionClient.StopAsync()` closes sockets, stops decoder/audio, kills server process, and runs `adb forward --remove`.
  4. `ProcessTracker.KillAllOwned()` guarantees zero orphaned child processes.

## Memory & Low-End PC Strategy

- **Bounded queues:** Video encoder queue (`Channel` capacity 12, `DropOldest`), audio queue (capacity 32, `DropOldest`), NAudio output buffer (250 ms, `DiscardOnBufferOverflow = true`).
- **Reusable buffers:** `FfmpegVideoDecoder` alternates two pre-allocated BGRA byte buffers (`_bufferA` / `_bufferB`).
- **Single bitmap:** `StreamView` allocates one `WriteableBitmap` and updates it in-place with `WritePixels`.
- **Frame coalescing:** `StreamView` overwrites `_pendingFrame` via `Interlocked.Exchange` so slow UI threads drop stale frames instead of queueing unbounded `Dispatcher` callbacks.
