#!/usr/bin/env bash
set -euo pipefail

# Usage: ./packaging/macos/build_macos_dmg.sh [v1.2.0] [arm64|x64]
VER_TAG="${1:-v1.2.0}"
ARCH="${2:-arm64}"
CLEAN_VER="${VER_TAG#v}"
CLEAN_VER="${CLEAN_VER#V}"
CLEAN_VER="${CLEAN_VER%%-*}"

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../.." && pwd)"

if [[ "$ARCH" == "arm64" ]]; then
  RID="osx-arm64"
  SWIFT_TARGET="arm64-apple-macos11.0"
elif [[ "$ARCH" == "x64" ]]; then
  RID="osx-x64"
  SWIFT_TARGET="x86_64-apple-macos11.0"
else
  echo "Unsupported arch: $ARCH (use arm64 or x64)" >&2
  exit 1
fi

WORK_DIR="$REPO_ROOT/publish/macos-$ARCH"
STAGE_DIR="$WORK_DIR/dmg-stage"
APP_BUNDLE="$STAGE_DIR/CineOPS BAKSI.app"
ENGINE_OUT="$WORK_DIR/engine"
ARTIFACTS_DIR="$REPO_ROOT/artifacts"
OUT_DMG="$ARTIFACTS_DIR/CINEOPS-BAKSI-${VER_TAG}-macos-${ARCH}.dmg"

rm -rf "$WORK_DIR"
mkdir -p "$APP_BUNDLE/Contents/MacOS" "$APP_BUNDLE/Contents/Resources/UI" "$ARTIFACTS_DIR"

echo "============================================================"
echo "  Building CineOPS BAKSI macOS ($ARCH / $RID) — $VER_TAG"
echo "============================================================"

# 1. Build Retina Baksi.icns from 1024x1024 RGBA Master PNG
ICONSET_DIR="$WORK_DIR/Baksi.iconset"
mkdir -p "$ICONSET_DIR"
MASTER_PNG="$SCRIPT_DIR/icon_1024.png"

for sz in 16 32 128 256 512; do
  sz2=$((sz * 2))
  sips -z "$sz" "$sz" "$MASTER_PNG" --out "$ICONSET_DIR/icon_${sz}x${sz}.png" >/dev/null
  sips -z "$sz2" "$sz2" "$MASTER_PNG" --out "$ICONSET_DIR/icon_${sz}x${sz}@2x.png" >/dev/null
done
iconutil -c icns "$ICONSET_DIR" -o "$APP_BUNDLE/Contents/Resources/Baksi.icns"

# 2. Compile Native Swift AppKit + WKWebView Host Executable
swiftc -O \
  -target "$SWIFT_TARGET" \
  -framework Cocoa \
  -framework WebKit \
  "$SCRIPT_DIR/BaksiMacApp.swift" \
  -o "$APP_BUNDLE/Contents/MacOS/BaksiMac"
chmod +x "$APP_BUNDLE/Contents/MacOS/BaksiMac"

# 3. Publish Self-Contained .NET 8 Core Engine (Single-File Compressed)
dotnet publish "$REPO_ROOT/src/CineOPS.Baksi.Mac/CineOPS.Baksi.Mac.csproj" \
  -c Release \
  -r "$RID" \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:EnableCompressionInSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:DebugType=None \
  -p:DebugSymbols=false \
  -o "$ENGINE_OUT"

cp "$ENGINE_OUT/baksi-engine" "$APP_BUNDLE/Contents/MacOS/baksi-engine"
# Copy any companion native dylibs (e.g. libSystem.Security.Cryptography.Native.Apple.dylib if not bundled)
find "$ENGINE_OUT" -maxdepth 1 -name "*.dylib" -exec cp {} "$APP_BUNDLE/Contents/MacOS/" \;
chmod +x "$APP_BUNDLE/Contents/MacOS/baksi-engine"

# 4. Copy Shared UI & Notices into Bundle Resources
cp -R "$REPO_ROOT/src/CineOPS.Baksi/UI/"* "$APP_BUNDLE/Contents/Resources/UI/"
cp "$REPO_ROOT/LICENSE" "$APP_BUNDLE/Contents/Resources/LICENSE.txt"
cp "$REPO_ROOT/THIRD-PARTY-NOTICES.md" "$APP_BUNDLE/Contents/Resources/THIRD-PARTY-NOTICES.md"

sed "s/__APP_VERSION__/${CLEAN_VER}/g" "$SCRIPT_DIR/Info.plist.template" > "$APP_BUNDLE/Contents/Info.plist"

# 5. Ad-Hoc Code Sign (required by macOS arm64 Apple Silicon kernel even for unsigned distribution)
codesign --force --deep --sign - "$APP_BUNDLE"

# 6. Create Drag-to-Applications .DMG Installer
ln -s /Applications "$STAGE_DIR/Applications"
rm -f "$OUT_DMG"
hdiutil create \
  -volname "CineOPS BAKSI ${VER_TAG}" \
  -srcfolder "$STAGE_DIR" \
  -ov \
  -format UDZO \
  "$OUT_DMG"

ls -lh "$OUT_DMG"
echo "[OK] Created macOS DMG: $OUT_DMG"
