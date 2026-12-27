# Device Compatibility Matrix

> Only record devices that have actually passed connection, live streaming, input, and disconnect tests. Do **not** label a device "Fully Supported" based on ADB detection alone.

| Manufacturer / Model | Android / API | Host OS & Session | USB Cable / Mode | Video Codec & Decoder | Audio Support | Input Behavior | Result | Test Date | Notes |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| *Pending hardware testing* | — | Windows 10/11 64-bit | — | `scrcpy-server` v3.1 (H.264/H.265; `d3d11va`/`dxva2`/SW) | Android 11+ via `NAudio` | Touch/key/D-pad/MMB/X1/X2 | **Untested** | — | Strict review complete (46/46 automated tests, 0 warnings); physical hardware required for AT-01..AT-09. |
| *Pending migration & testing* | — | Linux 64-bit (X11) | Requires `udev` rule / `plugdev` | `scrcpy-server` v3.1 (H.264/H.265; `vaapi`/`cuda`/SW) | Android 11+ via PipeWire/PulseAudio/ALSA | Touch/key/D-pad/MMB/X1/X2 | **Untested** | — | Avalonia migration pending ADR-008 approval; requires physical hardware for AT-L01..AT-L08. |
| *Pending migration & testing* | — | Linux 64-bit (Wayland) | Requires `udev` rule / `plugdev` | `scrcpy-server` v3.1 (H.264/H.265; `vaapi`/`cuda`/SW) | Android 11+ via PipeWire/PulseAudio/ALSA | Compositor may limit relative mouse lock; XWayland fallback documented | **Untested** | — | Avalonia migration pending ADR-008 approval; requires physical hardware for AT-L01..AT-L08. |

## Recommended Test Targets
1. Windows 10 64-bit, 4 GB RAM, integrated GPU (low-end baseline — Low-Resource preset).
2. Windows 11 64-bit, 8+ GB RAM (recommended Windows baseline).
3. Linux 64-bit desktop (Ubuntu 24.04 / Debian 13 / Fedora) tested under **both X11 and Wayland**, including PipeWire audio and non-root `udev` USB setup.
4. At least one Android 11+ device (video + audio + controls) and one older Android 9/10 device (verify honest audio-unsupported fallback).
