#!/usr/bin/env bash
set -euo pipefail

# Fetches or verifies runtime tools (adb, scrcpy-server v5.2, ffmpeg) on Linux without committing binaries.
# Supports running either from repo scripts/ (writes to ../tools) or flat inside a published package (writes to ./tools).
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
if [[ -x "$SCRIPT_DIR/DexX.Desktop" || -f "$SCRIPT_DIR/DexX.Desktop.dll" ]]; then
  TOOLS_DIR="$SCRIPT_DIR/tools"
else
  TOOLS_DIR="$(cd "$SCRIPT_DIR/.." && pwd)/tools"
fi
SCRCPY_VERSION="v5.2"
mkdir -p "$TOOLS_DIR"

echo "=== DEX-X Linux Runtime Tool Setup ==="
echo "Target directory: $TOOLS_DIR"
echo ""

if command -v adb >/dev/null 2>&1; then
  echo "[OK] adb found: $(command -v adb) ($(adb version | head -n1))"
else
  echo "[MISSING] adb not found. Install via your package manager:"
  echo "  Ubuntu/Debian: sudo apt install adb"
  echo "  Fedora:        sudo dnf install android-tools"
  echo "  Arch Linux:    sudo pacman -S android-tools"
fi

if command -v ffmpeg >/dev/null 2>&1; then
  echo "[OK] ffmpeg found: $(command -v ffmpeg) ($(ffmpeg -version | head -n1))"
else
  echo "[MISSING] ffmpeg not found. Install via your package manager:"
  echo "  Ubuntu/Debian: sudo apt install ffmpeg"
  echo "  Fedora:        sudo dnf install ffmpeg"
  echo "  Arch Linux:    sudo pacman -S ffmpeg"
fi

if command -v pw-play >/dev/null 2>&1; then
  echo "[OK] Audio backend: PipeWire (pw-play)"
elif command -v paplay >/dev/null 2>&1; then
  echo "[OK] Audio backend: PulseAudio (paplay)"
elif command -v aplay >/dev/null 2>&1; then
  echo "[OK] Audio backend: ALSA (aplay)"
else
  echo "[WARN] No audio backend found (pw-play/paplay/aplay). Video will still work."
fi

if [[ -f "$TOOLS_DIR/scrcpy-server" ]]; then
  echo "[OK] scrcpy-server already present at $TOOLS_DIR/scrcpy-server"
  echo "     (Delete it and re-run this script if upgrading from v3.1 to v5.2 for Android 17 & Virtual Display desktop mode.)"
else
  SCRCPY_URL="https://github.com/Genymobile/scrcpy/releases/download/${SCRCPY_VERSION}/scrcpy-server-${SCRCPY_VERSION}"
  echo "Downloading scrcpy-server ${SCRCPY_VERSION} from $SCRCPY_URL ..."
  if command -v curl >/dev/null 2>&1; then
    curl -fsSL "$SCRCPY_URL" -o "$TOOLS_DIR/scrcpy-server"
    echo "[OK] Saved to $TOOLS_DIR/scrcpy-server"
  else
    echo "[WARN] curl not available; download $SCRCPY_URL manually to $TOOLS_DIR/scrcpy-server"
  fi
fi

echo ""
echo "Linux USB udev check:"
if [[ -f /etc/udev/rules.d/51-android.rules || -f /usr/lib/udev/rules.d/51-android.rules ]]; then
  echo "[OK] 51-android.rules detected."
else
  echo "[NOTE] If 'adb devices' shows 'no permissions', install android-udev-rules or add /etc/udev/rules.d/51-android.rules."
fi
