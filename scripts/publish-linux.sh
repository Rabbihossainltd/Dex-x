#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT_DIR="${1:-$ROOT/artifacts/dex-x-linux-x64}"
ARCHIVE="${OUT_DIR}.tar.gz"

cd "$ROOT"
rm -rf "$OUT_DIR" "$ARCHIVE"

echo "=== Publishing DexX.Desktop (linux-x64, self-contained) ==="
dotnet publish src/DexX.Desktop/DexX.Desktop.csproj \
  -c Release \
  -r linux-x64 \
  --self-contained true \
  -p:PublishSingleFile=false \
  -o "$OUT_DIR"

cp "$ROOT/packaging/linux/dex-x.desktop" "$OUT_DIR/dex-x.desktop"
cp "$ROOT/THIRD_PARTY_NOTICES.md" "$OUT_DIR/THIRD_PARTY_NOTICES.md"
cp "$ROOT/README.md" "$OUT_DIR/README.md"
chmod +x "$OUT_DIR/DexX.Desktop"

tar -czf "$ARCHIVE" -C "$(dirname "$OUT_DIR")" "$(basename "$OUT_DIR")"
echo "=== Packaged: $ARCHIVE ==="
