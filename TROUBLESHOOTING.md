# Troubleshooting Guide — DEX-X

## 1. "ADB Executable Not Found"
- Run `.\scripts\fetch-runtime-tools.ps1` to download official Google Platform-Tools into `.\tools\platform-tools\adb.exe`.
- Or browse manually to your existing `adb.exe` in **Settings → Tool Paths**.

## 2. "scrcpy-server Missing" or "Version Mismatch"
- DEX-X implements the exact **scrcpy v3.1** binary protocol.
- Mixing another version (e.g. v2.x or v4.x) is intentionally rejected to prevent corrupt packets or silent input bugs.
- Run `.\scripts\fetch-runtime-tools.ps1` or place official `scrcpy-server-v3.1` in `.\tools\scrcpy-server`.

## 3. "FFmpeg Executable Not Found"
- Place `ffmpeg.exe` in `.\tools\ffmpeg\bin\ffmpeg.exe`, install FFmpeg via WinGet (`winget install Gyan.FFmpeg`), or browse to it in **Settings → Tool Paths**.

## 4. "No Android Device Detected"
- **Charge-only cable:** Swap to a known-good USB data cable.
- **USB mode:** Swipe down Android notifications → USB options → select **File Transfer (MTP)**.
- **Developer Options:** Ensure *Settings → Developer Options → USB debugging* is ON.
- **USB hub/power:** Connect directly to a rear motherboard USB port (avoid unpowered hubs).
- **Windows driver:** Open Device Manager and check for yellow warning icons on Android / ADB Interface. Install your OEM USB driver or Google USB Driver.

## 5. "Device Unauthorized"
- Unlock the phone screen.
- Tap **Allow** on the *"Allow USB debugging?"* RSA prompt (check *Always allow from this computer* only on your trusted personal PC).
- If no prompt appears: tap *Revoke USB debugging authorizations* in Developer Options, unplug, wait 3 seconds, and replug.

## 6. "Device Offline" or "Multiple / Conflicting ADB Versions"
- Close Android Studio, emulators, or other phone tools that bundle an older `adb.exe`.
- Open **Diagnostics** and click **Restart ADB Server** (this temporarily disconnects all ADB clients on port 5037).

## 7. Low FPS, Stuttering, or High CPU Usage
- Switch **Settings → Quality Preset** to **Low-Resource** (`720px`, `2 Mbps`, `30 FPS`).
- Verify in **Diagnostics** whether **Effective Decoder** is hardware (`d3d11va`/`dxva2`/`qsv`/`cuda`) or `software CPU`. If your GPU driver rejects HW accel, DEX-X safely falls back to software CPU decoding.
- Close screen recording while playing on low-end PCs.

## 8. "Audio Capture Unsupported on This Device"
- `scrcpy` internal audio forwarding requires **Android 11 (API 30) or higher**.
- Some OEMs or individual games explicitly block Android `AudioPlaybackCapture`. Video streaming and controls stay active automatically.

## 9. Keys/Buttons Feel Stuck or Unresponsive in a Game
- Press **`Ctrl + Alt + R`** anytime to immediately release all held keys, touches, and repeaters.
- Confirm Stream view is in **`Mode: PLAY`** (not `EDIT`).
- Confirm the target Android game accepts injected touch input (some competitive games block or restrict synthetic input).

## 10. File Transfer Fails ("Permission Denied" / "Insufficient Storage")
- Android scoped storage blocks direct ADB writes to `/Android/data` or system folders. Use `/sdcard/Download/`.
- Free space on the target drive or phone storage and retry.

## 11. Linux: ADB Shows `no permissions` / `????????????` (udev Rules)
Do **not** run DEX-X as `root`. Install official Android udev rules so your standard user can talk to the USB device:
```bash
# Ubuntu / Debian / Arch option 1: install distro package if available
sudo apt install android-sdk-platform-tools-common   # or: sudo pacman -S android-udev

# Option 2: manual rule in /etc/udev/rules.d/51-android.rules
echo 'SUBSYSTEM=="usb", ATTR{idVendor}=="18d1", MODE="0666", GROUP="plugdev"' | sudo tee -a /etc/udev/rules.d/51-android.rules
sudo usermod -aG plugdev "$USER"
sudo udevadm control --reload-rules && sudo udevadm trigger
```
Replace `18d1` with your phone vendor's USB ID from `lsusb` if needed, then log out/in (or reboot) and replug the USB cable.

## 12. Linux: Wayland Input / Relative Mouse-Look Limitations
- On **Wayland**, some compositors restrict pointer locking/warping for relative mouse-look. Normal tap, click, drag, scroll, keyboard, and D-pad controls work directly.
- If a specific compositor interferes with input capture or fullscreen, run DEX-X through XWayland:
  ```bash
  AVALONIA_USE_X11=1 ./DexX.Desktop
  ```

## 13. Linux: Audio Backend Missing or Silent
- DEX-X probes **PipeWire (`pw-play`) → PulseAudio (`paplay`) → ALSA (`aplay`)** in order.
- Install PipeWire/PulseAudio client utilities if absent (e.g. `sudo apt install pipewire-audio-client-libraries pulseaudio-utils`).
- Video streaming continues normally even when no Linux audio daemon is running.

## 14. Linux: VAAPI Hardware Video Decoding Unavailable
- Ensure `/dev/dri/renderD128` exists and your user belongs to the `render` or `video` group, and install VA drivers (e.g. `intel-media-va-driver` or `mesa-va-drivers`).
- DEX-X automatically falls back to CPU software decoding and displays the effective decoder in **Diagnostics**.
