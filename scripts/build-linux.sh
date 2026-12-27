#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

echo "=== Building DEX-X (Cross-Platform Solution) ==="
dotnet build DEX-X.sln -c Release

echo "=== Running Automated Tests ==="
dotnet test DEX-X.sln -c Release --no-build
