# DEX-X Consolidated Hardware & Release Validation Checklist

> **Status:** Pre-hardware release candidate (**see `TESTING_REPORT.md` for executed automated, mock/loopback/soak, and Linux X11 `Xvfb` results**). **Do NOT mark any hardware item `[x]` or declare V1 released** without executing the test on the stated real environment and attaching the required evidence (logs, screenshots, metrics, or Task Manager / `pgrep` output).

---

## 0. Already Verified in Linux Headless X11 Sandbox (`1.0.0-rc1` — Not Substitutes for Hardware)

- [x] **Debug & Release Builds (`DEX-X.sln`, 13 projects):** `0 Warning(s), 0 Error(s)`.
- [x] **Automated Tests (`dotnet test` Debug & Release):** **64/64 passed** (`Core` 13, `Device` 14, `Input` 16, `Integration` 21 incl. `DeepValidationTests` + 50-round concurrent disconnect/dispose race fix).
- [x] **Linux Package Suite (`PKG-01..PKG-09`):** Archive SHA-256 & extraction, executable perms, missing `.NET 8` error (`exit 131`), launch from `cwd=/tmp`, `install-desktop-entry.sh` + `dex-x.desktop`, `fetch-runtime-tools.sh` `./tools/` fix (downloaded `scrcpy-server` v3.1), missing `adb`/`ffmpeg` states, clean `SIGTERM` exit (`0` orphans), zero `NAudio*.dll` in Linux publish.
- [x] **Real Linux X11 GUI (`Xvfb :99`, 1366×768×24):** All 7 views (Light & Dark), `1280×720`, minimum **`920×600`**, edge-to-edge **`F11`/`Esc`** fullscreen fix, modal dialog, mapping badges + conflict banner, XDG paths, `185.7 MB` startup → `217.5 MB` idle RSS, constant `144` open FDs (no FD leak), `0` stdout/stderr bytes.
- [x] **Mock Subprocess / Loopback / Soak (`DeepValidationTests.cs`):** Mock Linux `adb` lifecycle & `udev` error, spaces/Unicode atomic transfer, failing `FfmpegStreamRecorder` error event, loopback 500-MOVE flood preserving `UP` + dynamic H.264 SPS rotation (`1080×1920`→`1920×1080`), 250-cycle soak test, 50-round concurrent disconnect/dispose race test.

---

## 1. Windows 10/11 Hardware Acceptance Tests (`AT-01` .. `AT-09`)

Test both **`DexX.Desktop.exe` (Avalonia)** and **`DexX.App.exe` (WPF)** until Avalonia reaches verified parity.

- [ ] **AT-01 — First Connection & Live Stream**
  - Launch with no phone → confirm **No Device**.
  - Connect authorized Android phone via USB data cable → confirm model, Android version, API level, resolution, battery.
  - Click **Connect & Stream** → confirm `Connecting...` → `Streaming Live` and real FPS/bitrate update.
  - *Evidence:* Screenshot + exported sanitized diagnostics bundle `.zip`.
- [ ] **AT-02 — Unauthorized Device RSA Flow**
  - Revoke USB debugging authorizations on phone → replug → confirm **Unauthorized** + RSA guidance.
  - Tap **Allow** on phone → confirm automatic transition to **Device Ready**.
  - *Evidence:* Session log excerpt showing state transition.
- [ ] **AT-03 — Live Streaming, Rotation, Scaling & Fullscreen**
  - Rotate phone portrait ↔ landscape while streaming → verify dynamic SPS resize & decoder restart with no crash.
  - Switch `Fit`, `1:1 Native`, `Stretch`; resize window; toggle `F11` fullscreen / `Esc`.
  - *Evidence:* Video clip or before/after screenshots + measured FPS/drop count.
- [ ] **AT-04 — Keyboard / Mouse Input & Anti-Stuck Guarantee**
  - Test tap, drag, scroll, mapped keys, D-pad (`WASD`), `Mouse.Left`/`Right`/`Middle`/`X1`/`X2`.
  - Hold `W`, then trigger `Alt+Tab`, `Ctrl+Alt+R`, `Mode: EDIT`, and USB unplug → confirm zero stuck inputs.
  - *Evidence:* Pass/fail notes per trigger + game tested.
- [ ] **AT-05 — Mapping Profiles & Cross-OS Portability**
  - Create/save/duplicate/export profile, capture live preview, test conflict warning, Undo/Redo, malformed JSON rejection.
  - Copy exported JSON to Linux and reload → verify identical normalized coordinates and bindings.
  - *Evidence:* Exported sample profile JSON + confirmation screenshot.
- [ ] **AT-06 — USB Cable Removal During Active Session & Recording**
  - Unplug USB during live stream + MKV recording → confirm UI stays responsive, inputs stop, processes terminate, partial state clears, replug recovers.
  - *Evidence:* Session log + playable/cleanly finalized recording check.
- [ ] **AT-07 — Low-End Windows 10 (4 GB RAM, Integrated GPU)**
  - Run **Low-Resource** preset (`720px`, `2 Mbps`, `30 FPS`). Confirm effective decoder (`d3d11va`/`dxva2` vs software CPU).
  - Verify no Android emulator process exists in Task Manager.
  - *Evidence:* Filled profiling table (Section 4 below) + Task Manager screenshot.
- [ ] **AT-08 — Clean Exit**
  - Close DEX-X during active streaming → verify zero orphan `adb`/`ffmpeg`/`DexX.Desktop.exe`/`DexX.App.exe` processes remain.
  - *Evidence:* Task Manager / `Get-Process` output after exit.
- [ ] **AT-09 — 60-Minute Continuous Soak Test**
  - Stream continuously for 60 minutes; record RAM start/end, CPU %, dropped frames, disconnects, thermal notes.
  - *Evidence:* Diagnostics snapshots at T=0, T=30m, T=60m.

---

## 2. Linux Desktop Hardware Acceptance Tests (`AT-L01` .. `AT-L08`)

Run **`DexX.Desktop`** independently on **both X11 and Wayland** sessions.

- [ ] **AT-L01 — ADB Discovery & `udev` Permission Handling (No `root`)**
  - Confirm `adb` discovery via `PATH`, `~/Android/Sdk/platform-tools`, or `tools/`.
  - Test without `51-android.rules` → confirm honest **`Linux USB Permission Denied (udev)`** guidance.
  - Install `51-android.rules` / add user to `plugdev` → confirm authorized detection without `root`.
  - *Evidence:* `adb devices -l` output + screenshot of guidance message.
- [ ] **AT-L02 — Live Streaming (X11 & Wayland)**
  - Stream real phone on native **X11** AND native **Wayland**; rotate portrait ↔ landscape; test `Fit`/`1:1`/`Stretch` and `F11`.
  - Record effective decoder (`vaapi` via `/dev/dri/renderD128`, `cuda`, or software CPU).
  - *Evidence:* Diagnostics snapshot for X11 and for Wayland.
- [ ] **AT-L03 — Keyboard, Mouse & Anti-Stuck Input (X11 & Wayland)**
  - Test taps, drags, scroll, mapped keys, D-pad, mouse aux buttons, focus loss (`Alt+Tab`), `Ctrl+Alt+R`, `EDIT` mode.
  - Document Wayland relative mouse-look limitations and verify `AVALONIA_USE_X11=1` XWayland fallback.
  - *Evidence:* Notes per compositor (GNOME Mutter / KDE KWin / etc.).
- [ ] **AT-L04 — Mapping Profiles & Windows Portability**
  - Save/import/export JSON profile on Linux and load on Windows (and vice versa).
  - *Evidence:* Verification note + profile diff/hash.
- [ ] **AT-L05 — Audio Playback & Graceful Fallback**
  - Test Android 11+ audio via **PipeWire (`pw-play`)**, **PulseAudio (`paplay`)**, and **ALSA (`aplay`)**.
  - Test with no audio utility / older Android 9–10 phone → verify video continues uninterrupted with honest status text.
  - *Evidence:* Active backend shown in Dashboard + Diagnostics.
- [ ] **AT-L06 — XDG Paths, File Transfer & Recording**
  - Verify config under `$XDG_CONFIG_HOME/DEX-X` and data/logs/profiles under `$XDG_DATA_HOME/DEX-X`.
  - Test PC↔Phone transfer with spaces & Unicode filenames, Overwrite failure safety, cancel cleanup, and MKV recording.
  - *Evidence:* `ls` output of XDG folders + transfer log.
- [ ] **AT-L07 — Cable Removal & Recovery**
  - Unplug USB during active stream + recording → verify clean teardown & reconnect.
  - *Evidence:* Session log excerpt.
- [ ] **AT-L08 — Clean Exit (`SIGTERM` / Process Tree)**
  - Close DEX-X during active session → confirm zero leftover `DexX.Desktop`, `ffmpeg`, `pw-play`/`paplay`/`aplay`, or `app_process` processes.
  - *Evidence:* `ps aux | grep -E "DexX|ffmpeg|scrcpy|pw-play|paplay|aplay"` output after exit.

---

## 3. Interactive GUI Checks (All 3 Environments)

Check **Windows 10/11**, **Linux X11**, and **Linux Wayland** separately:
- [ ] Window usable at **1366×768**, **1280×800**, and minimum **920×600** (no clipped toolbars or hidden primary buttons).
- [ ] DPI scaling checked at **100%**, **125%**, and **150%**.
- [ ] Light (default) and Dark themes readable with proper contrast on all 7 views.
- [ ] File/folder pickers and clipboard copy/paste work cleanly on each OS.
- [ ] Numeric validation banners in Settings and `Escape` cancel during key capture in Controls work as designed.
- [ ] Audio volume slider & Mute button persist across restarts.

---

## 4. Low-End 4 GB RAM Performance Profiling Template

| Host OS / Session | CPU / GPU / RAM | Preset | Effective Decoder | Measured FPS | Drop Count | Bitrate (Mbps) | App RAM (MB) | FFmpeg RAM (MB) | Total CPU (%) | Notes |
| --- | --- | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| Windows 10 (4 GB) — WPF | *TBD* | Low-Resource | *TBD* | *TBD* | *TBD* | *TBD* | *TBD* | *TBD* | *TBD* | *Untested* |
| Windows 10 (4 GB) — Avalonia | *TBD* | Low-Resource | *TBD* | *TBD* | *TBD* | *TBD* | *TBD* | *TBD* | *TBD* | *Untested* |
| Linux X11 (4 GB) — Avalonia | *TBD* | Low-Resource | *TBD* | *TBD* | *TBD* | *TBD* | *TBD* | *TBD* | *TBD* | *Untested* |
| Linux Wayland (4 GB) — Avalonia | *TBD* | Low-Resource | *TBD* | *TBD* | *TBD* | *TBD* | *TBD* | *TBD* | *TBD* | *Untested* |

---

## 5. Known Limitations Prior to Hardware Validation

- **Android 11+ audio restriction:** `scrcpy` internal audio forwarding requires Android 11 (API 30)+; individual apps/games may block `AudioPlaybackCapture`.
- **Linux Wayland input constraints:** Relative mouse-look / pointer lock varies by compositor; `AVALONIA_USE_X11=1` (XWayland) is the documented fallback.
- **Custom D-pad keys:** Mapping editor D-pad currently binds fixed `WASD` keys.
- **WiX v4 MSI installer:** Requires a Windows host with WiX SDK to build and test clean-machine installation.
- **Linux packaging:** Portable `tar.gz` + `.desktop` launcher script (`scripts/publish-linux.sh`) implemented; `.deb` / AppImage packaging remains optional post-V1 work.
- **WPF retirement gate:** Do **not** remove `src/DexX.App` until `DexX.Desktop` passes all Windows checks above alongside `DexX.App`.
