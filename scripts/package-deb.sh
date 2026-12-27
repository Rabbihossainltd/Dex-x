#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
VERSION="${1:-1.0.0~rc1-1}"
OUT_DIR="${2:-$ROOT/releases}"
STAGE="$(mktemp -d)"
PUBLISH_DIR="$STAGE/publish"
DEB_ROOT="$STAGE/dex-x_${VERSION}_amd64"
DEB_FILE="$OUT_DIR/dex-x_${VERSION}_amd64.deb"

trap 'rm -rf "$STAGE"' EXIT
mkdir -p "$OUT_DIR" "$PUBLISH_DIR" "$DEB_ROOT/DEBIAN" \
  "$DEB_ROOT/opt/dex-x" \
  "$DEB_ROOT/usr/bin" \
  "$DEB_ROOT/usr/share/applications" \
  "$DEB_ROOT/usr/share/icons/hicolor/256x256/apps" \
  "$DEB_ROOT/usr/share/icons/hicolor/scalable/apps" \
  "$DEB_ROOT/usr/share/doc/dex-x"

echo "=== Publishing self-contained linux-x64 DexX.Desktop ==="
dotnet publish "$ROOT/src/DexX.Desktop/DexX.Desktop.csproj" \
  -c Release \
  -r linux-x64 \
  --self-contained true \
  -p:PublishSingleFile=false \
  -o "$PUBLISH_DIR" \
  -v minimal

cp -a "$PUBLISH_DIR/." "$DEB_ROOT/opt/dex-x/"
cp "$ROOT/scripts/fetch-runtime-tools.sh" "$DEB_ROOT/opt/dex-x/fetch-runtime-tools.sh"
chmod -R a+rX "$DEB_ROOT/opt/dex-x"
chmod 755 "$DEB_ROOT/opt/dex-x/DexX.Desktop" "$DEB_ROOT/opt/dex-x/fetch-runtime-tools.sh"

# Wrapper in /usr/bin so `dex-x` works from any working directory
cat > "$DEB_ROOT/usr/bin/dex-x" <<'EOF'
#!/usr/bin/env bash
exec /opt/dex-x/DexX.Desktop "$@"
EOF
chmod 755 "$DEB_ROOT/usr/bin/dex-x"

# Desktop launcher & icons
cat > "$DEB_ROOT/usr/share/applications/dex-x.desktop" <<'EOF'
[Desktop Entry]
Name=DEX-X
Comment=USB Android Gaming Desktop (No Emulator)
Exec=/usr/bin/dex-x %U
Icon=dex-x
Terminal=false
Type=Application
Categories=Utility;
Keywords=android;adb;scrcpy;gaming;mirror;
StartupWMClass=DexX.Desktop
StartupNotify=true
EOF
chmod 644 "$DEB_ROOT/usr/share/applications/dex-x.desktop"

cp "$ROOT/packaging/linux/dex-x.png" "$DEB_ROOT/usr/share/icons/hicolor/256x256/apps/dex-x.png"
cp "$ROOT/packaging/linux/dex-x.svg" "$DEB_ROOT/usr/share/icons/hicolor/scalable/apps/dex-x.svg"
chmod 644 "$DEB_ROOT/usr/share/icons/hicolor/256x256/apps/dex-x.png" "$DEB_ROOT/usr/share/icons/hicolor/scalable/apps/dex-x.svg"

cp "$ROOT/README.md" "$ROOT/THIRD_PARTY_NOTICES.md" "$ROOT/HARDWARE_VALIDATION_CHECKLIST.md" "$DEB_ROOT/usr/share/doc/dex-x/"

INSTALLED_SIZE="$(du -sk "$DEB_ROOT/opt" "$DEB_ROOT/usr" | awk '{s+=$1} END {print s}')"

cat > "$DEB_ROOT/DEBIAN/control" <<EOF
Package: dex-x
Version: ${VERSION}
Section: utils
Priority: optional
Architecture: amd64
Installed-Size: ${INSTALLED_SIZE}
Maintainer: DEX-X Project <noreply@example.invalid>
Depends: libc6, libstdc++6, libx11-6, libfontconfig1, libice6, libsm6, libgl1
Recommends: adb, ffmpeg, curl, android-sdk-platform-tools-common
Suggests: pipewire-bin | pulseaudio-utils | alsa-utils
Description: Cross-platform USB Android gaming desktop (no emulator)
 DEX-X streams and controls a physically connected Android phone over USB
 using ADB, scrcpy-server v3.1, and FFmpeg without running an emulator.
 Includes visual key-mapping editor, portable JSON profiles, file transfer,
 recording, audio forwarding, and diagnostics. Self-contained (.NET 8 bundled).
 Pre-hardware release candidate (NOT V1 GA).
EOF

cat > "$DEB_ROOT/DEBIAN/postinst" <<'EOF'
#!/usr/bin/env bash
set -e
if command -v update-desktop-database >/dev/null 2>&1; then
  update-desktop-database /usr/share/applications >/dev/null 2>&1 || true
fi
if command -v gtk-update-icon-cache >/dev/null 2>&1; then
  gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor >/dev/null 2>&1 || true
fi
EOF
chmod 755 "$DEB_ROOT/DEBIAN/postinst"

cat > "$DEB_ROOT/DEBIAN/postrm" <<'EOF'
#!/usr/bin/env bash
set -e
if command -v update-desktop-database >/dev/null 2>&1; then
  update-desktop-database /usr/share/applications >/dev/null 2>&1 || true
fi
if command -v gtk-update-icon-cache >/dev/null 2>&1; then
  gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor >/dev/null 2>&1 || true
fi
EOF
chmod 755 "$DEB_ROOT/DEBIAN/postrm"

rm -f "$DEB_FILE"
dpkg-deb --build --root-owner-group "$DEB_ROOT" "$DEB_FILE"
echo "=== Built DEB: $DEB_FILE ==="
ls -lh "$DEB_FILE"
