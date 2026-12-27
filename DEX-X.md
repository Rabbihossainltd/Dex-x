# DEX-X — Product Requirements, Technical Specification & Delivery Contract

> **Document type:** Mandatory implementation specification  
> **Project:** DEX-X  
> **Product category:** USB-connected Android gaming desktop / physical-device remote control  
> **Target platforms:** Windows 10/11 desktop (64-bit) **and** Linux desktop (64-bit, X11 & Wayland)  
> **Primary objective:** Let a user play Android games on a low-end Windows or Linux PC while the game runs natively on the user's physically connected Android phone.  
> **Specification status:** Updated cross-platform product contract (2026-12-27). Any change that weakens a requirement must be explicitly proposed and approved before implementation.

---

## 0. Instructions to the AI Development Agent — Read Before Doing Anything

You are implementing a real desktop product, not a mockup, concept demo, tutorial, or portfolio-only UI.

**You must follow every requirement in this document. Do not silently skip, replace, simulate, or claim completion of a feature that is not genuinely implemented and tested.**

### 0.1 Non-negotiable engineering rules

1. First inspect the complete repository, existing code, project structure, build configuration, and available assets. Do not overwrite or restructure working code without understanding it.
2. Before editing, report:
   - Current repository structure.
   - Existing application framework and entry points.
   - Existing implemented features and broken features.
   - Build/run commands and current build status.
   - A concise implementation plan mapped to this document.
3. Create or update `IMPLEMENTATION_PLAN.md` and maintain a requirement checklist. Mark a requirement complete only after implementation and verification.
4. Implement working functionality, not visual placeholders. A button must perform its stated action. A setting must affect the real system. A progress indicator must reflect actual progress.
5. No fake device, fake connection, fake FPS, fake latency, fake battery, fake streaming, fake file transfer, fake success toast, or hard-coded demo data in production flows.
6. If a feature is unavailable on a particular phone, Android version, Windows version, or permission level, detect that condition and explain it clearly in the UI. Never pretend it succeeded.
7. Do not use TODOs, empty handlers, stub methods, disabled controls presented as finished features, hard-coded success responses, or comments in place of implementation.
8. Do not remove error handling, logging, accessibility, tests, or existing working functionality to make a build pass.
9. Do not silently downgrade video quality, resolution, frame rate, input accuracy, or security to make a feature appear to work. Expose the actual selected/effective values.
10. Use real device communication through ADB and a real Android screen/control transport. Do not create an Android emulator on the PC; that defeats the product's purpose.
11. All code, identifiers, filenames, code comments, logs, and technical documentation must be in English. User-facing UI may support English first and Bangla later.
12. Avoid unnecessary dependencies. Pin and document dependency versions. Respect licenses and include third-party notices.
13. Do not claim a feature is complete unless the relevant acceptance criteria and tests pass.
14. If a requirement is technically impossible under the current Android/Windows API constraints, document the exact limitation, affected devices/versions, evidence, and best available alternative. Do not silently omit it.
15. Do not stop after producing a plan or attractive UI. Continue through implementation, build, tests, and a usable release artifact unless explicitly asked to stop.

### 0.2 Definition of “done”

A feature is done only when all applicable conditions are met:

- Implemented in the actual application.
- Connected to the real underlying service/device/API.
- Has loading, success, empty, disconnected, permission-denied, timeout, and error states as applicable.
- Handles cancellation and cleanup.
- Has meaningful logs without exposing secrets.
- Has automated tests where practical and documented manual test steps where hardware is required.
- Has been built and run successfully.
- Its acceptance criteria below are demonstrably satisfied.

A screenshot of a UI, a code stub, or a successful compile alone is not proof of completion.

---

## 1. Product Vision

DEX-X is a Windows desktop application that turns a physically connected Android smartphone into the Android gaming engine for a PC gaming workstation.

The Android phone executes the Android operating system, game logic, CPU workloads, GPU rendering, game assets, and game memory **natively on the phone**. The Windows PC receives the phone's display/audio stream, decodes and displays it in a configurable desktop window, and sends user input back to the phone.

The PC is a display, input, configuration, and management terminal. It is not running a second Android emulator.

### 1.1 Core promise

**Play Android games on a Windows PC using the real processing power of your own Android phone.**

The product should make it practical for people with older or low-spec PCs to use a keyboard, mouse, and larger monitor while the connected Android phone does the game processing.

### 1.2 Product principles

- Phone-first compute: Android apps and games run on the connected phone.
- USB-first connectivity: wired USB is the default for stable, low-latency operation.
- Low-PC-overhead: avoid unnecessary CPU/GPU/RAM use on Windows.
- Real control: keyboard and mouse must be useful for actual gameplay, not just basic tapping.
- Honest capability reporting: clearly distinguish supported, unsupported, restricted, and experimental capabilities.
- Device safety: no rooting, bootloader unlocking, system modification, or data wiping as a prerequisite.
- Predictable UX: simple, compact, responsive, and understandable.
- Extensible architecture: device, streaming, input, mapping, and UI layers must remain separable.

---

## 2. Explicit Scope and Product Boundaries

### 2.1 In scope for the initial product

1. Windows desktop application.
2. ADB-based Android device discovery and connection.
3. USB debugging authorization and troubleshooting guidance.
4. Live Android screen streaming to a desktop window.
5. Resizable window, fullscreen, aspect-ratio options, and display scaling.
6. Keyboard and mouse input forwarding.
7. Game-oriented keyboard/mouse mapping editor.
8. Per-game control profiles.
9. Streaming quality and performance controls.
10. Device information and connection status.
11. Audio streaming when supported by the selected transport/device.
12. Screenshot capture.
13. Screen recording, subject to implementation and performance testing.
14. File transfer between PC and phone.
15. Clipboard synchronization where supported.
16. Logs, diagnostics, and support bundle export.
17. Safe disconnect and complete process cleanup.
18. Installer, update/version information, and user documentation.

### 2.2 Explicitly out of scope for V1

Do not build or imply these capabilities unless separately approved:

- A PC-side Android emulator or virtual Android machine.
- Multiple independent Android instances.
- Cloud gaming or remote internet streaming.
- Rooting, bootloader unlocking, or bypassing Android security.
- Game cheating, anti-cheat bypass, macros designed to violate game rules, or automation intended to gain unfair gameplay advantages.
- Guaranteed compatibility with every Android game or every phone.
- Guaranteed native PC-level mouse-lock behavior in every game.
- Guaranteed audio capture on every Android version/device.
- A custom Android ROM or replacement operating system.
- Wireless streaming as the primary path. USB is the first priority; wireless may be a later optional feature.
- Game installation or app-store replacement as a requirement for the first release.

### 2.3 Critical product truth

DEX-X does not create a new Android OS environment in V1. It remotely displays and controls the Android environment already running on the physical phone. The phone remains the source of compute and the authoritative device state.

The phrase “full Android environment on PC” must be represented honestly as a desktop window into the connected phone, not as a second virtual Android instance.

---

## 3. Target Users and Primary Use Cases

### 3.1 Target user

A user has:
- A Windows 10 or Windows 11 PC, potentially with 4 GB RAM and integrated/older graphics.
- An Android smartphone with USB debugging enabled.
- A USB data cable.
- A keyboard and mouse.
- Android games installed on the phone.

### 3.2 Main use cases

**UC-01 — Connect a phone**
1. User launches DEX-X.
2. Application checks whether ADB is available.
3. User connects the phone over USB.
4. Application detects the device and displays its model/state.
5. If authorization is required, the application explains how to approve the RSA debugging prompt on the phone.
6. User selects the device and starts the session.

**UC-02 — Play a game**
1. User starts screen streaming.
2. The phone screen appears in a desktop window.
3. User opens a game on the phone or through a supported app-launch action.
4. User selects or creates a control profile.
5. Keyboard and mouse events are forwarded to the phone.
6. User can resize or maximize the window without breaking the session.

**UC-03 — Configure controls**
1. User opens the mapping editor.
2. User adds a key/button mapping.
3. User chooses the corresponding touch position or supported input action.
4. User saves the profile for a specific game.
5. The profile can be edited, duplicated, imported/exported, and reset.

**UC-04 — Diagnose a problem**
1. User opens Diagnostics.
2. Application shows ADB state, device authorization, transport state, streaming state, and relevant permission limitations.
3. User can copy logs or export a sanitized diagnostic bundle.

**UC-05 — Disconnect safely**
1. User clicks Disconnect.
2. Input forwarding stops immediately.
3. Streaming/audio/recording processes are stopped.
4. Temporary resources are cleaned up.
5. The phone is left in a normal usable state.

---

## 4. Platform and Compatibility Requirements

### 4.1 Windows

- Target: Windows 10 64-bit and Windows 11 64-bit.
- Do not assume a dedicated GPU exists.
- Prefer hardware video decoding (`d3d11va`, `dxva2`, `qsv`, `cuda`) when available, with a reliable software-decoding fallback.
- Detect available decoder capabilities rather than assuming support.
- Avoid requiring administrator privileges for normal operation unless a specific, documented installation task requires them.
- Handle paths containing spaces and non-ASCII characters.
- Work correctly under standard Windows user accounts.
- Use DPI-aware UI scaling.
- Ensure the app does not leave ADB, streaming, or helper processes running after exit.

### 4.1.1 Linux Desktop

- Target: Modern 64-bit Linux desktop distributions (e.g., Ubuntu 22.04+/24.04+, Debian 12/13, Fedora 40+, Arch Linux).
- Support both **X11** and **Wayland** display sessions where technically feasible (via Avalonia 11 native backend detection, with documented compositor limitations and optional XWayland fallback).
- Real ADB detection via system `PATH`, distro paths (`/usr/bin`, `/usr/local/bin`), `~/Android/Sdk/platform-tools`, and app-local `tools/`.
- Detect and clearly report Linux USB permission errors (`udev` / `no permissions` / `????????????`) with actionable guidance (installing `android-udev-rules` / `51-android.rules` or joining `plugdev` group). Never require running DEX-X as `root`.
- Follow the XDG Base Directory specification for config/data/logs/cache (`~/.config/DEX-X`, `~/.local/share/DEX-X`, `~/Pictures`, `~/Videos`, `~/Downloads`).
- Prefer Linux hardware video decoding (`vaapi` when `/dev/dri/renderD128` is accessible, `cuda` when NVIDIA driver present) with reliable CPU software fallback.
- Audio playback where supported (PipeWire / PulseAudio / ALSA via an `IAudioSink` Linux backend) with graceful fallback when audio daemon or Android 11+ capture is unavailable.
- Document Wayland-specific limitations honestly (compositor-controlled pointer lock/relative look, window placement, clipboard ownership quirks, and screen/focus events).
- Provide clean process termination (`SIGTERM` → bounded wait → `SIGKILL` process tree) so zero orphan `adb`/`ffmpeg`/`app_process` processes remain on exit.
- Provide native Linux packaging options (portable tar.gz / AppImage / `.deb` specification) alongside Windows portable zip + WiX v4 MSI.
- Do not sacrifice existing Windows functionality while adding Linux support; keep one consistent DEX-X user experience across both platforms.

### 4.2 Android

- Establish and document a tested Android API-level support range.
- Detect Android version, manufacturer, model, screen size, and relevant capabilities.
- Support standard Android USB debugging authorization.
- Do not require root.
- Do not require bootloader unlocking.
- Do not require disabling Android security protections.
- Do not promise identical behavior across OEMs. Some manufacturers restrict background execution, audio capture, input injection, or display control.
- Detect permission and capability restrictions and present actionable explanations.

### 4.3 Device compatibility matrix

Maintain a real compatibility matrix containing:
- Manufacturer and model.
- Android version/API level.
- Windows or Linux version (plus X11 vs Wayland display session on Linux).
- USB mode/cable notes.
- Video transport and codec.
- Audio support.
- Input behavior.
- Known limitations.
- Test date and result.

Do not label a device “fully supported” based on detection alone. It must pass connection, stream, input, and disconnect tests.

---

## 5. Recommended Technical Architecture

The architecture must be modular. Do not put ADB, video decoding, input mapping, and UI logic into one giant class or file.

### 5.1 Suggested technology direction

The implementation agent must inspect the existing repository before selecting or changing frameworks. If the repository is empty, the recommended baseline is:

- Language: C#.
- Runtime: modern .NET with a Windows-compatible target.
- UI: Cross-platform **Avalonia UI 11** (`win-x64` + `linux-x64`, X11 & Wayland) per `ADR-008`, keeping existing Windows WPF (`DexX.App`) preserved until full feature & runtime parity is verified.
- Device communication: ADB command-line integration with structured process management (incl. Linux `udev` permission detection).
- Screen/control transport: integrate and correctly manage the scrcpy protocol/server approach or another technically justified, maintained transport.
- Video decode: a maintained FFmpeg-based or platform-native decoding path, with hardware acceleration when available (`d3d11va`/`dxva2`/`qsv`/`cuda` on Windows; `vaapi`/`cuda` on Linux) and software fallback.
- Audio playback: `IAudioSink` abstraction (`NAudio` on Windows; PipeWire `pw-play` / PulseAudio `paplay` / ALSA `aplay` on Linux, with honest fallback).
- Configuration: versioned JSON (Windows `%LOCALAPPDATA%\DEX-X`, Linux XDG directories).
- Logging: structured rotating logs.
- Packaging/Installers: WiX v4 MSI + portable ZIP on Windows; portable `tar.gz` + `.desktop` launcher + documented AppImage/`.deb` recipes on Linux.
- Tests: unit tests for logic and integration/manual hardware tests for device behavior.

These are recommendations, not permission to ignore the actual repository. Any alternative must be justified in `ARCHITECTURE_DECISIONS.md`.

### 5.2 Required logical modules

1. **Application Shell**
   - Window lifecycle, navigation, global state, settings, notifications.
2. **Device Discovery**
   - ADB availability, device enumeration, state changes, device identity.
3. **ADB Process Manager**
   - Safe process creation, argument handling, timeout, cancellation, stdout/stderr capture, cleanup.
4. **Connection Session Manager**
   - Connect/disconnect lifecycle, session state machine, recovery.
5. **Streaming Engine**
   - Video transport, packet handling, decoding, frame delivery, timing.
6. **Audio Engine**
   - Audio capability detection, transport, playback, mute/volume, cleanup.
7. **Input Engine**
   - Keyboard/mouse capture, focus handling, event translation, release of stuck keys/buttons.
8. **Mapping Engine**
   - Mapping models, editor, profile persistence, conflict validation, runtime execution.
9. **Device Actions**
   - Supported app launch, back/home/recents, rotation, screenshot, display options.
10. **File Transfer**
    - Explicit user-initiated transfer, progress, cancellation, error recovery.
11. **Clipboard Service**
    - Capability-aware synchronization with user-controlled enable/disable.
12. **Diagnostics**
    - Status checks, log collection, support bundle generation.
13. **Settings and Profiles**
    - Versioned persistence, migration, import/export, validation.
14. **Update/Installer Integration**
    - Version display and a safe update strategy; no silent executable replacement.

### 5.3 State management

Use explicit state machines, not scattered booleans.

Minimum device states:
- `AdbUnavailable`
- `NoDevice`
- `DeviceUnauthorized`
- `DeviceOffline`
- `DeviceReady`
- `Connecting`
- `Connected`
- `Streaming`
- `Recovering`
- `Disconnecting`
- `Error`

Invalid transitions must be rejected or handled explicitly. The UI must reflect the actual state.

### 5.4 Process management

Every external process must:
- Be launched with safe argument handling; never concatenate untrusted input into shell commands.
- Have a defined owner and lifecycle.
- Support cancellation and timeout.
- Capture diagnostic output.
- Be stopped on disconnect or application shutdown.
- Avoid orphaned processes.
- Avoid logging sensitive file contents or personal data.
- Be tested when paths contain spaces.

---

## 6. Core Functional Requirements

Priority definitions:
- **P0:** Mandatory for a usable V1.
- **P1:** Required for the complete V1 product experience.
- **P2:** Later enhancement; do not fake it in V1.

### 6.1 Application shell and first-run experience

**FR-001 (P0):** On launch, show a real dashboard with device connection status and clear next steps.

**FR-002 (P0):** If ADB is missing or unusable, show a clear diagnostic and a safe setup/recovery path. Do not show a false “connected” state.

**FR-003 (P0):** Provide an onboarding guide for enabling Developer Options and USB debugging. Explain that the user must approve the debugging authorization prompt on the phone.

**FR-004 (P0):** Provide a visible connection status and device selector when more than one device is connected.

**FR-005 (P0):** Show loading, empty, success, warning, and error states consistently.

**FR-006 (P1):** Provide keyboard shortcuts for common desktop actions, with discoverable shortcut help.

**FR-007 (P1):** Remember safe UI preferences such as window size and last-used settings.

### 6.2 Device discovery and ADB

**FR-010 (P0):** Detect ADB availability and version.

**FR-011 (P0):** Enumerate devices using actual ADB output and parse device state correctly.

**FR-012 (P0):** Distinguish `device`, `unauthorized`, `offline`, and no-device conditions.

**FR-013 (P0):** Display device model/manufacturer and Android version when obtainable.

**FR-014 (P0):** Refresh device list automatically on connection changes and provide a manual refresh action.

**FR-015 (P0):** Explain common USB issues: charge-only cable, wrong USB mode, missing Windows driver, unauthorized prompt, USB hub/power issue, and ADB conflict.

**FR-016 (P0):** Do not repeatedly restart the user's ADB server without explaining the action and its impact on other ADB tools.

**FR-017 (P1):** Support selecting a specific device by stable ADB serial when multiple devices exist.

**FR-018 (P0):** Never expose private device identifiers unnecessarily in screenshots, telemetry, or exported logs. Sanitize diagnostic exports.

### 6.3 Connection lifecycle

**FR-020 (P0):** Implement a robust connect/disconnect session manager.

**FR-021 (P0):** Disable incompatible actions while connecting or disconnecting.

**FR-022 (P0):** Handle cable removal during connection, streaming, recording, and file transfer.

**FR-023 (P0):** Recover from ADB server restart or device offline state without crashing the UI.

**FR-024 (P0):** Disconnect must stop input injection immediately and release all held keys/buttons.

**FR-025 (P0):** App exit must clean up all owned helper/server processes and temporary files.

**FR-026 (P1):** Offer an explicit reconnect action after an unexpected disconnection.

### 6.4 Screen streaming

**FR-030 (P0):** Stream the actual connected phone display into the desktop application.

**FR-031 (P0):** The stream must be live, not a periodic screenshot simulation.

**FR-032 (P0):** Maintain correct aspect ratio by default. Provide an optional stretch mode only if clearly labelled.

**FR-033 (P0):** Support window resize and fullscreen without unnecessarily restarting the phone session.

**FR-034 (P0):** Provide configurable video resolution/maximum dimension, bitrate, and frame-rate target within the transport's real capabilities.

**FR-035 (P0):** Show the effective stream settings, not merely the requested settings.

**FR-036 (P0):** Handle stream startup failure, decoder failure, corrupt frames, device rotation, and device disconnect.

**FR-037 (P0):** Avoid unbounded frame queues. Prefer bounded queues and dropping stale frames over allowing latency to grow indefinitely.

**FR-038 (P0):** Provide a fit-to-window mode and a 1:1/native-size mode where practical.

**FR-039 (P1):** Allow screen-off behavior only when the transport/device supports it and clearly warn the user. Do not make the phone appear broken.

**FR-040 (P1):** Support configurable display orientation/rotation where supported, without falsely claiming that all devices allow it.

### 6.5 Performance and low-end PC support

**FR-050 (P0):** The app must not launch a PC-side Android emulator.

**FR-051 (P0):** Use hardware video decoding when available and verified. Provide a software fallback.

**FR-052 (P0):** Avoid unnecessary frame copies and repeated bitmap allocation in the hot path.

**FR-053 (P0):** Use bounded buffers and predictable memory management.

**FR-054 (P0):** Keep UI responsive during streaming, device scans, file transfers, and recording.

**FR-055 (P0):** Provide a low-resource preset that reduces stream resolution, bitrate, and/or FPS to reduce PC load.

**FR-056 (P0):** Display real measured FPS/stream statistics where available. If unavailable, show “Not available,” not invented values.

**FR-057 (P1):** Provide diagnostics for decode mode, dropped frames, stream resolution, bitrate, and measured latency when those metrics can be measured reliably.

**FR-058 (P0):** Do not promise a specific FPS or latency across all PCs/phones. Document that results depend on phone, cable, codec, USB controller, decoder, and game.

### 6.6 Keyboard and mouse input

**FR-060 (P0):** Forward supported keyboard and mouse events to the connected Android device.

**FR-061 (P0):** Provide a clear focus model: explain when the stream window captures keyboard/mouse and how the user releases capture.

**FR-062 (P0):** Support mouse click/tap at the mapped display coordinate.

**FR-063 (P0):** Support keyboard-to-touch mapping for common controls.

**FR-064 (P0):** Support mouse-to-touch mapping for supported buttons/actions.

**FR-065 (P0):** Handle key-down and key-up separately. A disconnect, focus loss, or mapping change must not leave a virtual key/button stuck.

**FR-066 (P0):** Provide a configurable escape/release shortcut that cannot be accidentally swallowed by the game.

**FR-067 (P0):** Handle keyboard layouts and distinguish physical key position from typed character where relevant.

**FR-068 (P1):** Support mouse movement/relative-look mode only where the Android transport and target game make it technically possible. Clearly disclose limitations.

**FR-069 (P1):** Support configurable mouse sensitivity and inversion for relative-look mode when available.

**FR-070 (P0):** Do not claim universal game compatibility. Some games reject or interpret injected touch/input differently.

### 6.7 Game mapping editor

**FR-080 (P0):** Provide a visual mapping editor over a captured/current phone-screen preview.

**FR-081 (P0):** Users can add, move, resize, edit, and delete mapping controls.

**FR-082 (P0):** Support at minimum:
- Single tap.
- Press-and-hold.
- Repeated tap with user-configurable interval, subject to game rules.
- Directional/joystick-style touch area.
- Keyboard key binding.
- Mouse button binding.

**FR-083 (P0):** Show each mapping's assigned key/button visibly.

**FR-084 (P0):** Detect duplicate/conflicting bindings and warn the user.

**FR-085 (P0):** Provide undo/redo or a safe reset mechanism for mapping edits.

**FR-086 (P0):** Save profiles persistently in a documented, versioned format.

**FR-087 (P0):** Support multiple profiles and associate a profile with a user-selected game/app.

**FR-088 (P0):** Allow manual profile selection even if automatic game detection is unavailable.

**FR-089 (P1):** Support profile import/export with validation and safe handling of malformed files.

**FR-090 (P0):** Mapping coordinates must be normalized or otherwise robustly transformed when stream size, window size, or device resolution changes.

**FR-091 (P0):** Provide a visible “Edit controls” mode and a distinct “Play” mode. Editing must not accidentally trigger game input.

**FR-092 (P0):** Do not ship empty example profiles as if they were working game presets. Any included preset must be tested on a real device/game and labelled with its compatibility notes.

### 6.8 Audio

**FR-100 (P1):** Stream Android audio to Windows when the phone, Android version, and selected transport support it.

**FR-101 (P1):** Provide mute and desktop playback volume controls.

**FR-102 (P1):** Handle unsupported audio capture with an explicit explanation and keep video streaming functional.

**FR-103 (P1):** Prevent duplicate audio playback and cleanly stop audio on disconnect.

**FR-104 (P1):** Document audio latency and device-specific limitations.

### 6.9 Device actions

**FR-110 (P1):** Provide supported Back, Home, and Recents actions.

**FR-111 (P1):** Provide screenshot capture and save to a user-selected PC folder.

**FR-112 (P1):** Provide app launch by package name only when the action is supported and validated.

**FR-113 (P1):** Provide rotation/orientation controls only when supported.

**FR-114 (P1):** Any action that changes phone state must be explicit and must report failure accurately.

### 6.10 File transfer

**FR-120 (P1):** Allow user-selected file transfer from PC to phone using a reliable supported mechanism.

**FR-121 (P1):** Allow user-selected file transfer from phone to PC where the selected path is accessible.

**FR-122 (P1):** Show source, destination, progress, speed where measurable, completion, and errors.

**FR-123 (P1):** Support cancellation and avoid leaving partial files presented as complete.

**FR-124 (P1):** Never silently overwrite a destination file. Ask or use a safe conflict strategy.

**FR-125 (P1):** Validate paths and handle insufficient storage/permission failures.

### 6.11 Clipboard

**FR-130 (P2):** Clipboard synchronization must be opt-in and capability-aware.

**FR-131 (P2):** Do not copy sensitive clipboard contents automatically without the user enabling the feature.

**FR-132 (P2):** Clearly indicate direction and status of clipboard synchronization.

### 6.12 Recording and screenshots

**FR-140 (P1):** Screenshot must capture the actual current device frame.

**FR-141 (P1):** Screen recording must capture the real stream and produce a playable file.

**FR-142 (P1):** Provide recording state, elapsed time, output location, stop action, and error reporting.

**FR-143 (P1):** Avoid recording unbounded raw frames in memory.

**FR-144 (P1):** Document the additional PC load and storage use of recording.

### 6.13 Settings and persistence

**FR-150 (P0):** Persist user settings in a versioned, validated format.

**FR-151 (P0):** Provide Reset to Defaults with confirmation.

**FR-152 (P0):** Invalid/corrupt settings must not crash the app; recover with safe defaults and preserve a backup where practical.

**FR-153 (P0):** Do not store ADB private keys or Android authorization secrets inside the app's own settings.

**FR-154 (P1):** Provide import/export for user preferences and mapping profiles, excluding device secrets.

### 6.14 Diagnostics and logs

**FR-160 (P0):** Provide a diagnostics view with:
- App version.
- Windows version/architecture.
- ADB availability/version.
- Device connection state.
- Android version/model where available.
- Streaming state.
- Decoder path/mode.
- Effective stream configuration.
- Audio capability state.
- Input/mapping state.
- Recent errors.

**FR-161 (P0):** Use structured logs with timestamps and severity.

**FR-162 (P0):** Rotate logs and enforce a reasonable size limit.

**FR-163 (P0):** Provide “Copy diagnostics” and “Export support bundle.”

**FR-164 (P0):** Sanitize support bundles. Never include passwords, private keys, personal file contents, or unrelated device data.

**FR-165 (P0):** Never swallow exceptions silently. Show a useful user-facing error and preserve technical details in logs.

---

## 7. User Interface and Experience Requirements

### 7.1 Design direction

DEX-X should look like a polished, practical Windows utility for gaming and device management—not a generic AI-generated dashboard.

Visual principles:
- Clean, compact, modern desktop layout.
- Light theme as the default; dark theme may be offered as an optional setting.
- Neutral surfaces and restrained accent colors.
- Strong contrast and readable typography.
- Consistent spacing, alignment, and component sizing.
- Clear hierarchy without oversized hero cards.
- No unnecessary gradients, neon glows, particles, decorative animations, or excessive rounded cards.
- No emoji used as substitutes for functional icons.
- Use a consistent professional icon set such as Lucide or Fluent System Icons.
- Avoid duplicated controls, redundant labels, clutter, and decorative metrics.
- Use actual application state for all status indicators.

### 7.2 Required main screens

1. **Dashboard**
   - Connection state.
   - Device selector/details.
   - Connect/Disconnect.
   - Start/Stop Streaming.
   - Recent session/quick actions where meaningful.
2. **Device**
   - Model, Android version, connection details, supported capabilities.
3. **Gaming / Stream**
   - Live phone display.
   - Fullscreen and fit controls.
   - Stream quality controls.
   - Input capture indicator.
4. **Controls**
   - Mapping editor.
   - Profile list.
   - Save/duplicate/import/export/reset.
5. **Files**
   - PC-to-phone and phone-to-PC transfer.
6. **Diagnostics**
   - Real status, logs, export support bundle.
7. **Settings**
   - Streaming, input, appearance, paths, startup, and privacy settings.

### 7.3 UI behavior

- Every interactive control must have a clear label and accessible name.
- Use tooltips for non-obvious controls.
- Provide keyboard navigation and sensible focus order.
- Do not block the UI thread with ADB, decoding, file I/O, or long-running work.
- Confirm destructive or state-changing operations.
- Show non-blocking notifications for routine success; use actionable dialogs for serious errors.
- Do not hide errors behind generic “Something went wrong” messages when a useful cause is known.
- Ensure the app remains usable at common 1366×768 and 1920×1080 desktop sizes.
- Test at 100%, 125%, and 150% Windows display scaling.

---

## 8. Security, Privacy, and Device Safety

1. Use the official Android USB debugging authorization model. The user must approve the RSA prompt on the phone.
2. Never bypass, fake, or silently accept ADB authorization.
3. Never request root or bootloader unlocking for normal functionality.
4. Never wipe, factory-reset, or alter user data.
5. Never install an APK without explicit user action and clear package/source information.
6. Do not silently execute arbitrary shell commands supplied by a profile or imported file.
7. Validate imported mapping/configuration files and reject unexpected executable content.
8. Use safe process argument APIs; do not pass untrusted text through `cmd.exe` or PowerShell.
9. Do not collect analytics or transmit device information without explicit, informed opt-in.
10. Keep logs local by default.
11. Sanitize serial numbers, paths, and personal data in exported diagnostics unless the user explicitly chooses to include them.
12. Make file transfer user-initiated and visible.
13. Provide a privacy explanation for screen/audio capture.
14. Do not claim that USB debugging is risk-free. Explain that the user should authorize only a trusted PC and revoke authorizations from Android settings when appropriate.

---

## 9. Performance and Quality Targets

These are engineering targets to measure, not guarantees to advertise before testing.

### 9.1 Target test PC profiles

**Low-end baseline**
- Windows 10 64-bit.
- 4 GB RAM.
- Older dual-core CPU.
- Integrated graphics.
- No dedicated GPU.

**Recommended baseline**
- Windows 10/11 64-bit.
- 8 GB RAM.
- Modern dual/quad-core CPU.
- Integrated or dedicated GPU.

### 9.2 Performance objectives

- Dashboard should become interactive promptly after launch; measure cold-start time on the low-end baseline.
- UI must remain responsive during streaming and device operations.
- Streaming must use bounded queues.
- Low-resource preset must materially reduce PC resource use compared with the high-quality preset.
- Record actual CPU, RAM, GPU/decoder usage, frame rate, and dropped-frame behavior in tests.
- Do not invent target measurements. Record measured results and test environment.
- No uncontrolled memory growth during a 60-minute streaming soak test.
- No orphan processes after repeated connect/disconnect cycles.
- Input must not become stuck after focus loss, cable removal, or disconnect.

### 9.3 Latency

Measure and document:
- Input-to-visible-response latency where measurable.
- Video pipeline latency.
- Audio/video synchronization where audio is supported.
- Frame drops and decoder queue depth.

Do not claim “zero lag.” USB transport, Android scheduling, encoding, decoding, and the game itself all contribute latency.

---

## 10. Testing and Acceptance Criteria

Testing must include automated tests plus real hardware tests. A successful build is not sufficient.

### 10.1 Unit tests

At minimum test:
- ADB output parsing for multiple devices and all known device states.
- Device state transitions.
- Argument construction and path handling.
- Settings serialization, validation, and migration.
- Mapping coordinate transforms across resolutions/aspect ratios.
- Key binding conflicts.
- Input key-down/key-up lifecycle.
- Profile import validation.
- Error mapping and user-facing message generation.

### 10.2 Integration tests

Test:
- ADB missing.
- ADB available, no device connected.
- Unauthorized device.
- Authorized device.
- Multiple connected devices.
- Device disconnect during streaming.
- ADB server restart during a session.
- Stream startup failure.
- Decoder failure/fallback.
- File transfer success, cancellation, and insufficient storage.
- Application shutdown during active streaming.
- Repeated connect/disconnect.

### 10.3 Real-device test matrix

Use at least:
- One Android device from a major OEM.
- One additional Android device or a documented reason why only one is available.
- At least two Android API levels if hardware is available.
- Windows 10 low-end PC profile.
- Windows 11 or a second Windows environment if available.

Record exact device/OS/build information. Do not invent hardware test results.

### 10.4 Mandatory end-to-end acceptance tests

**AT-01 — First connection**
- Launch app with phone disconnected.
- App correctly shows no device.
- Connect authorized phone.
- App detects it and displays correct device information.
- Start a session successfully.

**AT-02 — Unauthorized device**
- Revoke USB debugging authorization or use a new PC.
- App shows unauthorized state.
- User approves the phone prompt.
- App updates to ready without requiring a fake success or app restart unless technically necessary and explained.

**AT-03 — Live streaming**
- Start streaming.
- Verify moving content updates continuously.
- Resize window and switch fullscreen.
- Confirm aspect ratio and stream stability.

**AT-04 — Keyboard/mouse**
- Verify tap, hold, key-down/up, mouse click, and mapped controls on a real device.
- Change focus and disconnect while a key is held.
- Confirm no stuck input remains.

**AT-05 — Mapping profile**
- Create a profile, save it, close the app, reopen it, and load the profile.
- Change device resolution/window size and confirm mapping positions remain correct.
- Export and re-import a valid profile.
- Reject a malformed profile safely.

**AT-06 — Cable removal**
- Remove USB cable during active streaming.
- App stops forwarding input, displays disconnection, cleans up processes, and remains responsive.
- Reconnect and recover.

**AT-07 — Low-resource operation**
- Run on the low-end test PC.
- Select low-resource preset.
- Record CPU/RAM/decoder metrics and frame behavior.
- Confirm no PC-side Android emulator process exists.

**AT-08 — Clean exit**
- Exit during an active session.
- Confirm all app-owned helper processes stop.
- Confirm phone returns to normal usable operation.
- Relaunch and reconnect successfully.

**AT-09 — Long session**
- Stream continuously for at least 60 minutes on available test hardware.
- Record crashes, memory trend, dropped frames, thermal/power observations if available, and reconnect behavior.
- Do not claim this test passed unless it was actually performed.

### 10.5 Release gate

A cross-platform V1 release must not be declared complete unless:
- All P0 requirements are implemented on **both Windows and Linux**.
- All mandatory acceptance tests on Windows (`AT-01`..`AT-09`) **and** Linux (`AT-L01`..`AT-L08`, covering X11 and Wayland) have passed independently or are explicitly listed as blocked with evidence.
- No critical/high-severity known defect remains undisclosed.
- Windows build/installer **and** Linux build/package work on clean test environments (never claim Linux verified from compile alone).
- Separate Windows and Linux build, publish, installation, and troubleshooting guides exist (including Linux `udev`, audio, and X11/Wayland notes).
- Third-party licenses/notices are included.
- Version number and release notes are present.

---

## 11. Error Handling and Recovery Requirements

Every operation must have:
- A defined timeout or cancellation policy.
- A clear success condition.
- A clear failure condition.
- A recoverable path where possible.
- A useful user-facing explanation.
- A diagnostic log entry.

At minimum, provide specific guidance for:
- ADB executable missing.
- ADB server not responding.
- Device unauthorized.
- Device offline.
- USB cable is charge-only or unstable.
- Windows driver problem.
- Multiple ADB versions/conflicting ADB server.
- Phone screen lock or authorization dialog blocking progress.
- Unsupported codec.
- Hardware decoder unavailable.
- Audio unsupported.
- Insufficient phone storage.
- File permission denied.
- Phone disconnect during operation.
- Mapping profile invalid.
- Streaming helper failed to start.

Never show a green success state for a failed or partially completed operation.

---

## 12. Documentation Deliverables

The repository must include:

- `README.md` — product overview, prerequisites, setup, build, run.
- `DEX-X.md` — this product specification.
- `IMPLEMENTATION_PLAN.md` — requirement-by-requirement implementation status.
- `ARCHITECTURE.md` — modules, data flow, process lifecycle, state machine.
- `ARCHITECTURE_DECISIONS.md` — key technical decisions and alternatives considered.
- `BUILDING.md` — exact reproducible build instructions.
- `TESTING.md` — automated and manual test instructions/results.
- `TROUBLESHOOTING.md` — ADB, USB, driver, authorization, streaming, input issues.
- `PRIVACY_AND_SECURITY.md` — permissions, ADB trust, logs, file transfer, capture behavior.
- `THIRD_PARTY_NOTICES.md` — dependencies, versions, licenses, attribution.
- `CHANGELOG.md` — user-visible changes per version.

Documentation must match actual behavior. Do not document planned features as shipped features.

---

## 13. Suggested Repository Structure

Adapt this to the existing repository instead of blindly forcing it.

```text
DEX-X/
├── DEX-X.sln
├── src/
│   ├── DexX.App/
│   │   ├── Views/
│   │   ├── ViewModels/
│   │   ├── Controls/
│   │   ├── Themes/
│   │   └── Assets/
│   ├── DexX.Core/
│   │   ├── Models/
│   │   ├── Interfaces/
│   │   ├── State/
│   │   └── Validation/
│   ├── DexX.Device/
│   │   ├── Adb/
│   │   ├── Discovery/
│   │   └── Sessions/
│   ├── DexX.Streaming/
│   │   ├── Transport/
│   │   ├── Decoding/
│   │   └── Audio/
│   ├── DexX.Input/
│   │   ├── Capture/
│   │   ├── Mapping/
│   │   └── Profiles/
│   ├── DexX.Transfer/
│   └── DexX.Diagnostics/
├── tests/
│   ├── DexX.Core.Tests/
│   ├── DexX.Device.Tests/
│   ├── DexX.Input.Tests/
│   └── DexX.Integration.Tests/
├── docs/
├── scripts/
├── installer/
├── README.md
├── DEX-X.md
├── IMPLEMENTATION_PLAN.md
├── ARCHITECTURE.md
├── ARCHITECTURE_DECISIONS.md
├── BUILDING.md
├── TESTING.md
├── TROUBLESHOOTING.md
├── PRIVACY_AND_SECURITY.md
├── THIRD_PARTY_NOTICES.md
└── CHANGELOG.md
```

---

## 14. Development Workflow — Required Sequence

### Phase 0 — Repository audit
- Inspect all files and existing functionality.
- Build the existing project before modifications.
- Record current defects and baseline.
- Confirm the framework and runtime.
- Create the implementation plan.

**Exit condition:** Repository audit and plan are documented. No code has been recklessly replaced.

### Phase 1 — Foundation and ADB
- Establish solution structure.
- Implement process manager.
- Detect ADB.
- Enumerate devices.
- Parse authorization/offline states.
- Build dashboard and diagnostics basics.

**Exit condition:** Real devices are detected and states are correctly represented.

### Phase 2 — Connection and video
- Implement session state machine.
- Integrate real screen transport.
- Decode and display live frames.
- Add resize/fullscreen and low-resource settings.
- Implement cleanup and recovery.

**Exit condition:** A real phone screen streams reliably and safely.

### Phase 3 — Input
- Implement keyboard/mouse capture.
- Implement supported input forwarding.
- Add focus/release behavior.
- Test on a real Android device.

**Exit condition:** Real input actions work and no stuck input remains after interruptions.

### Phase 4 — Mapping editor
- Build visual editor.
- Implement mapping model and coordinate transforms.
- Persist profiles.
- Add profile validation and import/export.

**Exit condition:** A user can create, save, reload, and use a real mapping profile.

### Phase 5 — Supporting features
- Audio where supported.
- Screenshots.
- File transfer.
- Recording.
- Clipboard only if safe and technically supported.

**Exit condition:** Each shipped feature passes its own tests and reports limitations honestly.

### Phase 6 — Hardening and release
- Performance profiling.
- 60-minute soak test.
- Error/recovery tests.
- Installer and clean-machine test.
- Documentation, license notices, release notes.

**Exit condition:** Release gate in Section 10.5 is satisfied.

Do not skip a phase's exit condition to begin marketing or declare the product complete.

---

## 15. Required Agent Progress Reporting

At the end of each substantial work session, report:

1. **Implemented:** exact files/modules and behavior delivered.
2. **Verified:** exact commands/tests run and their results.
3. **Hardware tested:** actual phone/Android/Windows details, or explicitly “not tested on hardware.”
4. **Not implemented:** remaining requirements, without hiding them.
5. **Known limitations:** exact behavior and cause.
6. **Next steps:** the next concrete tasks.
7. **Build status:** success/failure and relevant error details.

Maintain a checklist in `IMPLEMENTATION_PLAN.md` using these states:
- `[ ]` Not started.
- `[-]` In progress.
- `[x]` Implemented and verified.
- `[!]` Blocked, with explanation and evidence.

Never use `[x]` for code that merely exists but has not been verified.

---

## 16. Definition of V1

DEX-X V1 is a reliable USB-connected Android gaming desktop application with:

- Real ADB device detection and authorization handling.
- Real phone screen streaming.
- Resizable and fullscreen desktop display.
- Actual keyboard/mouse input forwarding.
- A functional visual mapping editor.
- Persistent per-game control profiles.
- Low-resource streaming configuration.
- Safe connection recovery and process cleanup.
- Real diagnostics and logs.
- A reproducible Windows build and installer.
- Documentation and verified acceptance tests.

Audio, recording, file transfer, clipboard, and advanced device actions may be staged according to the priority labels, but must never be represented as completed if they are not implemented.

---

## 17. Final Instruction

Build DEX-X as a maintainable, testable, real Windows product. Prioritize the core loop:

**Connect physical Android phone → stream its real screen → control it with keyboard/mouse → use saved game mappings → disconnect safely.**

Do not waste development time on decorative UI before this loop works. Do not build a PC-side emulator. Do not fake capabilities. Do not hide technical limitations. Do not leave the project at a prototype if the requested task is full implementation.

When a trade-off is necessary, preserve in this order:

1. Correctness and device safety.
2. Reliable connection and cleanup.
3. Streaming stability and low latency.
4. Accurate keyboard/mouse input.
5. Mapping editor and profile persistence.
6. Low-end PC resource efficiency.
7. Secondary convenience features.
8. Visual polish.

**The final result must be a working application that can be installed, launched, connected to a real Android phone, used for a real gaming session, and safely closed.**
