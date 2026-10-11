#!/bin/bash
# 生成菜单栏应用：dist/信息系统客户端.app
set -euo pipefail
cd "$(dirname "$0")"

swift build -c release
BIN=".build/release/StupiditAgent"
APP="dist/信息系统客户端.app"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN" "$APP/Contents/MacOS/StupiditAgent"
cp Resources/Info.plist "$APP/Contents/Info.plist"
chmod +x "$APP/Contents/MacOS/StupiditAgent"

SRC="../Stupidit.Agent/apple-touch-icon.png"
if [[ -f "$SRC" ]]; then
  ICONSET="dist/AppIcon.iconset"
  rm -rf "$ICONSET"
  mkdir -p "$ICONSET"
  for size in 16 32 128 256 512; do
    sips -z "$size" "$size" "$SRC" --out "$ICONSET/icon_${size}x${size}.png" >/dev/null
    double=$((size * 2))
    sips -z "$double" "$double" "$SRC" --out "$ICONSET/icon_${size}x${size}@2x.png" >/dev/null
  done
  iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/AppIcon.icns"
  rm -rf "$ICONSET"
fi

codesign --force --sign - "$APP"
echo "已生成 $(pwd)/$APP"
