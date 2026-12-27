# Architecture Decisions — DEX-X

## ADR-001: C# 12, .NET 8, and WPF for the Windows Desktop Application
- **Status:** Accepted
- **Context:** Repository started empty. Target platform is Windows 10/11 64-bit, including low-end PCs (4 GB RAM, integrated graphics). `DEX-X.md` Section 5.1 recommends C#, modern .NET, and WPF.
- **Decision:** Build modular `net8.0` class libraries (`DexX.Core`, `DexX.Diagnostics`, `DexX.Device`, `DexX.Streaming`, `DexX.Input`, `DexX.Transfer`) paired with a `net8.0-windows` WPF UI (`DexX.App`).
- **Rationale:**
  - Native Windows 10/11 compatibility with DirectX-backed rendering, mature DPI awareness, and minimal memory overhead compared to Electron/WebView2.
  - Pure `net8.0` core libraries allow full automated unit and integration testing on both Windows and Linux CI runners.
  - Cross-compiles to real `win-x64` PE32+ binaries via `<EnableWindowsTargeting>true</EnableWindowsTargeting>`.
- **Alternatives considered:**
  - *Electron / Tauri:* Higher RAM footprint (violates low-end 4 GB PC target for Electron) or less mature Win32 raw-input/HWND/DirectX integration.
  - *WinUI 3 / Windows App SDK:* Poorer Windows 10 1809/1909 portability and heavier deployment footprint.
  - *Avalonia:* Great cross-platform story, but `DEX-X.md` explicitly targets Windows desktop with WPF recommended.

## ADR-002: Real `scrcpy-server` v3.1 Protocol Transport over ADB Tunnel Forward
- **Status:** Accepted
- **Context:** Low-latency, rootless screen mirroring, audio forwarding, and multi-touch/keyboard injection on physical Android devices over USB.
- **Decision:** Implement the exact `Genymobile/scrcpy` **v3.1** binary wire protocol directly in `DexX.Streaming` (`tunnel_forward=true`, random 31-bit `scid`, 64-byte device meta header, 12-byte video codec header, 4-byte audio codec header, 12-byte PTS/flags/size packet headers, H.264/H.265 SPS/PPS config packet merging, big-endian `ControlMessage` serializer, `DeviceMessage` deserializer).
- **Rationale:**
  - Official, battle-tested, Apache-2.0 licensed, rootless, works on Android 5.0+ (video/control) and Android 11+ (audio).
  - Using `adb forward tcp:<ephemeral> localabstract:scrcpy_<scid>` avoids conflicts with other scrcpy instances or ADB tools and requires zero inbound firewall rules.
  - Exact byte layout verified against `Genymobile/scrcpy` tag `v3.1` source (`control_msg.c`, `demuxer.c`, `device_msg.c`, `DesktopConnection.java`, `Options.java`).
- **Trade-off:** Protocol is internal to `scrcpy` and version-coupled. DEX-X explicitly checks and passes version `3.1` and fails honestly with a clear error message if a mismatched `scrcpy-server` jar is supplied.

## ADR-003: Isolated `ffmpeg` Subprocess Video/Audio Decoding with HW Probe & SW Fallback
- **Status:** Accepted
- **Context:** Need hardware-accelerated decoding (`d3d11va`, `dxva2`, `qsv`, `cuda`) when available on low-end PCs, reliable software fallback, H.264/H.265/AV1 support, and MKV/MP4 recording without native DLL crashes or unsafe pointer bugs.
- **Decision:** Define `IVideoDecoder` and `IAudioDecoder` interfaces. Ship `FfmpegSubprocessVideoDecoder` (pipes raw Annex-B packets into `ffmpeg -fflags nobuffer -flags low_delay`, outputs BGRA frames into a reusable pinned/pooled double-buffer that drops stale frames when UI falls behind) and `FfmpegAudioDecoder` + `NAudio` playback sink on Windows (`WaveOutEvent` with bounded `BufferedWaveProvider`). Recording (`FfmpegStreamRecorder`) tees raw elementary stream packets directly to `ffmpeg -c copy` so zero raw video frames accumulate in RAM.
- **Rationale:**
  - Process isolation means corrupt frames or buggy GPU drivers cannot crash DEX-X or orphan the phone session.
  - Automatic HW acceleration probing tests actual decoder availability before claiming HW mode, falling back cleanly to software decoding and reporting the **effective** mode in Diagnostics.
  - Zero LGPL/GPL static linking risk inside the DEX-X executable itself; users supply or download official FFmpeg binaries via `scripts/fetch-runtime-tools.ps1`.
- **Trade-off:** Slightly higher per-frame pipe IPC latency (~0.5–1.5 ms on localhost loopback pipe) compared to in-process `FFmpeg.AutoGen` Zero-Copy D3D11 textures. `IVideoDecoder` keeps the boundary clean for a future native D3D11VA `libavcodec` backend.

## ADR-004: Explicit State Machine & Process Ownership
- **Status:** Accepted
- **Context:** Cable removals, ADB restarts, unauthorized phones, and stuck keys are the most common failure modes in Android remote-control tools.
- **Decision:** Centralize session lifecycle inside `SessionStateMachine` with explicit allowed transition table covering all 11 states mandated in `DEX-X.md` Section 5.3. All external processes go through `ProcessRunner` / `ProcessTracker` using `ArgumentList` (never `cmd.exe` string concatenation) and are terminated in `Dispose` / app shutdown, including Windows Job Object cleanup in `DexX.App`.
- **Rationale:** Prevents invalid transitions, eliminates shell-injection bugs (including paths with spaces and non-ASCII characters), and guarantees zero orphaned helper processes.

## ADR-005: Normalized Coordinate System & Separate Edit/Play Input Engine
- **Status:** Accepted
- **Context:** Game touch mappings must survive window resize, fullscreen, letterboxing, device resolution changes, and portrait/landscape rotation.
- **Decision:** Store all mapping coordinates normalized to `[0.0, 1.0]` relative to the active phone display area (`NormalizedPoint`). Transform bidirectionally through `ViewportTransform` which accounts for Fit, 1:1 Native, and Stretch display modes. Maintain strict separation between `Edit` mode (no control messages emitted) and `Play` mode (active pointer ID allocation + held-key tracker with automatic release-all on focus loss, escape shortcut, mode switch, or disconnect).
- **Rationale:** Prevents accidental inputs during editing, eliminates stuck touches/keys, and keeps profiles portable across devices.

## ADR-006: External Runtime Tools Instead of Committing Large Binaries
- **Status:** Accepted
- **Context:** `adb.exe`, `scrcpy-server`, and `ffmpeg.exe` total ~100+ MB and carry distinct upstream licenses.
- **Decision:** Do not commit third-party binaries into source control. Provide automatic runtime discovery (`tools/`, user-configured paths, WinGet, PATH), a verified PowerShell fetch script (`scripts/fetch-runtime-tools.ps1`), and honest UI setup guidance whenever any tool is absent.
- **Rationale:** Keeps the repository clean, reproducible, and legally compliant with upstream licensing.

## ADR-007: WiX v4 for Windows Installer
- **Status:** Accepted
- **Context:** `DEX-X.md` Section 5.1 recommends WiX for Windows packaging.
- **Decision:** Provide `installer/DexX.Installer.wixproj` and `installer/Package.wxs` targeting per-user or per-machine `win-x64` installation without requiring admin privileges for normal app execution.
- **Note:** Building the `.msi` requires Windows (or WiX SDK build tools on Windows CI).

## ADR-008: Cross-Platform Architecture & Staged Migration to Avalonia UI 11
- **Status:** Accepted (Phase 7.1–7.5 implemented; Windows + Linux hardware validation pending)
- **Context:** Scope updated (2026-12-27): DEX-X must officially support **both Windows 10/11 and Linux desktop (X11 & Wayland)** with one consistent experience, without sacrificing existing Windows functionality or rewriting working shared modules.
- **Existing Audit Finding:** All 6 shared libraries (`DexX.Core`, `DexX.Diagnostics`, `DexX.Device`, `DexX.Streaming`, `DexX.Input`, `DexX.Transfer`) **already target `net8.0`** and pass 46/46 tests on Linux. Only `DexX.App` (`net8.0-windows`, WPF + `NAudio`) is Windows-locked, alongside small platform-specific spots (`ErrorModels.cs` strings, `ToolLocator.cs` Linux paths, `FfmpegVideoDecoder.cs` VAAPI probe, `AndroidKeyCodes.cs` key-token normalization, Linux `udev` error classification, and OS-specific `IAudioSink` / XDG paths).
- **UI Framework Evaluation:**
  | Framework | Windows 10/11 | Linux X11 | Linux Wayland | Low-RAM (4 GB) | XAML/Canvas Fit | Verdict |
  | --- | --- | --- | --- | --- | --- | --- |
  | **Avalonia UI 11** | Native (Skia/ANGLE) | Native (Skia/X11) | Native (Skia/Wayland) | **Yes (~60–120 MB)** | **Excellent** (near-WPF XAML, `WriteableBitmap`, `Canvas`, pointer events) | **Recommended** |
  | WPF (current) | Native | None | None | Yes | Current baseline | Windows-only — keep intact during migration |
  | .NET MAUI | Yes | **Not supported** | **Not supported** | Medium | Weak desktop canvas | Rejected |
  | Uno Platform | Yes | Partial (Skia/GTK) | Partial | Medium | Heavier deps/build quirks | Rejected |
  | GTK# / Eto.Forms | Weak look/feel | Native | Native | Yes | Weak custom gaming overlay/D-pad editor | Rejected |
  | Blazor Hybrid / Electron | Yes | Yes | Yes | **No** (Chromium RAM overhead conflicts with 4 GB target) | Web canvas IPC overhead | Rejected |
- **Proposed Target Structure (preserving current WPF project until parity is proven):**
  1. Keep all 6 `net8.0` shared libraries (`DexX.Core`, `DexX.Diagnostics`, `DexX.Device`, `DexX.Streaming`, `DexX.Input`, `DexX.Transfer`).
  2. Add `DexX.Platform` (interfaces in `DexX.Core` + OS-aware implementations for `IPlatformPaths`, `IAudioSink` factory, `IProcessSignal`, `IHardwareAccelProbe`, `IClipboardBridge`, `PlatformErrorGuidance`).
  3. Add Linux audio sink (`SubprocessAudioSink`: pipes PCM S16LE 48 kHz stereo to `pw-play` / `paplay` / `aplay` / `ffplay` as available, with honest unavailable fallback) alongside existing Windows `NAudioAudioSink` behind `IAudioSink`.
  4. Extract shared UI-agnostic view-model/controller logic (`DexX.App.Core` or enhanced `AppController` with no `System.Windows.*` imports) so both WPF and Avalonia stay thin.
  5. Add **`src/DexX.Desktop`** (Avalonia UI 11, `net8.0`, targeting `win-x64` and `linux-x64`) implementing all 7 views + Light/Dark themes + X11/Wayland support + `TopLevel.StorageProvider` file/folder pickers + `TopLevel.Clipboard`.
  6. Keep `src/DexX.App` (WPF) untouched & building until `DexX.Desktop` passes feature parity AND Windows/Linux tests; then retire or archive WPF only with user sign-off.
- **Key Migration Risks & Mitigations:**
  - *Wayland pointer lock / relative mouse-look:* Some Wayland compositors restrict cursor warping/confining; detect `WAYLAND_DISPLAY`, show honest capability note, and document `AVALONIA_USE_X11=1` / XWayland fallback.
  - *Key-token compatibility across WPF vs Avalonia:* Normalize tokens (`Key.Return`/`Enter`, `Key.Back`/`BackSpace`, `Key.Capital`/`CapsLock`, `Key.Prior`/`PageUp`, `Key.Next`/`PageDown`, `Key.Oem*`) in `AndroidKeyCodes.cs` so saved JSON profiles remain 100% portable between Windows & Linux.
  - *Linux USB `udev` permissions:* Add `DevicePermissionDenied` classification in `AdbOutputParser` & `ErrorCatalog` with exact `51-android.rules` / `plugdev` remediation.
  - *Linux audio daemon fragmentation:* Probe `pw-play` (PipeWire) → `paplay` (PulseAudio) → `aplay` (ALSA) at runtime; report exact active backend or honest disabled state without breaking video.
  - *High-frequency `WriteableBitmap` frame rendering:* Reuse pooled BGRA buffer and lock `WriteableBitmap.Lock()` directly on Avalonia UI thread with frame coalescing (zero per-frame heap allocation).
  - *Packaging parity:* Windows keeps WiX v4 MSI + portable ZIP; Linux adds `scripts/build-linux.sh`, `scripts/fetch-runtime-tools.sh`, portable `tar.gz` + `.desktop` launcher + documented AppImage/`.deb` recipes.

