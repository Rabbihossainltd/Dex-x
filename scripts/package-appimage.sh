#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
VERSION="${1:-1.0.0-rc1}"
OUT_DIR="${2:-$ROOT/releases}"
APPIMAGE_TOOL="${APPIMAGE_TOOL:-/tmp/appimagetool.AppImage}"
STAGE="$(mktemp -d)"
APPDIR="$STAGE/DEX-X.AppDir"
OUT_FILE="$OUT_DIR/DEX-X-${VERSION}-x86_64.AppImage"

trap 'rm -rf "$STAGE"' EXIT
mkdir -p "$OUT_DIR" "$APPDIR/usr/bin" "$APPDIR/usr/share/applications" "$APPDIR/usr/share/icons/hicolor/256x256/apps"

if [[ ! -x "$APPIMAGE_TOOL" ]]; then
  echo "Downloading appimagetool-x86_64.AppImage..."
  curl -fsSL "https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage" -o "$APPIMAGE_TOOL"
  chmod +x "$APPIMAGE_TOOL"
fi

echo "=== Publishing self-contained linux-x64 DexX.Desktop ==="
dotnet publish "$ROOT/src/DexX.Desktop/DexX.Desktop.csproj" \
  -c Release \
  -r linux-x64 \
  --self-contained true \
  -p:PublishSingleFile=false \
  -o "$APPDIR/usr/bin" \
  -v minimal

cp "$ROOT/scripts/fetch-runtime-tools.sh" "$APPDIR/usr/bin/fetch-runtime-tools.sh"
chmod -R a+rX "$APPDIR/usr/bin"
chmod 755 "$APPDIR/usr/bin/DexX.Desktop" "$APPDIR/usr/bin/fetch-runtime-tools.sh"

cat > "$APPDIR/AppRun" <<'EOF'
#!/usr/bin/env bash
HERE="$(dirname "$(readlink -f "${0}")")"
exec "$HERE/usr/bin/DexX.Desktop" "$@"
EOF
chmod 755 "$APPDIR/AppRun"

cat > "$APPDIR/dex-x.desktop" <<'EOF'
[Desktop Entry]
Name=DEX-X
Comment=USB Android Gaming Desktop (No Emulator)
Exec=DexX.Desktop
Icon=dex-x
Terminal=false
Type=Application
Categories=Utility;
Keywords=android;adb;scrcpy;gaming;mirror;
StartupWMClass=DexX.Desktop
StartupNotify=true
EOF
cp "$APPDIR/dex-x.desktop" "$APPDIR/usr/share/applications/dex-x.desktop"

cp "$ROOT/packaging/linux/dex-x.png" "$APPDIR/dex-x.png"
cp "$ROOT/packaging/linux/dex-x.png" "$APPDIR/usr/share/icons/hicolor/256x256/apps/dex-x.png"
ln -sf dex-x.png "$APPDIR/.DirIcon"

rm -f "$OUT_FILE"
ARCH=x86_64 "$APPIMAGE_TOOL" --appimage-extract-and-run "$APPDIR" "$OUT_FILE"
chmod 755 "$OUT_FILE"
echo "=== Built AppImage: $OUT_FILE ==="
ls -lh "$OUT_FILE"
