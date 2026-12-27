#!/usr/bin/env bash
set -euo pipefail

# Installs a user-local .desktop launcher pointing directly to this extracted DEX-X folder.
APP_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
BIN="$APP_DIR/DexX.Desktop"
TARGET_DIR="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
DESKTOP_FILE="$TARGET_DIR/dex-x.desktop"

if [[ ! -x "$BIN" ]]; then
  echo "ERROR: Executable not found or not executable: $BIN" >&2
  exit 1
fi

mkdir -p "$TARGET_DIR"
cat > "$DESKTOP_FILE" <<EOF
[Desktop Entry]
Name=DEX-X
Comment=USB Android Gaming Desktop (No Emulator)
Exec="$BIN"
Path=$APP_DIR
Terminal=false
Type=Application
Categories=Game;Utility;
Keywords=android;adb;scrcpy;gaming;mirror;
StartupWMClass=DexX.Desktop
EOF

chmod 644 "$DESKTOP_FILE"
echo "Installed desktop launcher: $DESKTOP_FILE"
if command -v update-desktop-database >/dev/null 2>&1; then
  update-desktop-database "$TARGET_DIR" >/dev/null 2>&1 || true
fi
