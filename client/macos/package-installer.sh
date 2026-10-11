#!/bin/bash
# 生成安装包：dist/信息系统安装程序-<版本>.pkg
set -euo pipefail
cd "$(dirname "$0")"

VERSION=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' Resources/Info.plist)
APP_NAME="信息系统客户端"
INSTALLER_NAME="信息系统安装程序-${VERSION}"
COMPONENT_NAME="${APP_NAME}.pkg"

./package-app.sh

WORK="$(mktemp -d)"
cleanup() { rm -rf "$WORK"; }
trap cleanup EXIT

PAYLOAD="$WORK/payload"
mkdir -p "$PAYLOAD"
ditto "dist/${APP_NAME}.app" "$PAYLOAD/${APP_NAME}.app"
xattr -cr "$PAYLOAD/${APP_NAME}.app" || true

PLIST="$WORK/components.plist"
pkgbuild --analyze --root "$PAYLOAD" "$PLIST"
/usr/libexec/PlistBuddy -c "Set :0:BundleIsRelocatable false" "$PLIST"
/usr/libexec/PlistBuddy -c "Set :0:BundleIsVersionChecked true" "$PLIST"
/usr/libexec/PlistBuddy -c "Set :0:BundleOverwriteAction upgrade" "$PLIST"

chmod +x installer/scripts/preinstall installer/scripts/postinstall
export COPYFILE_DISABLE=1
xattr -cr installer/scripts || true
dot_clean -m installer/scripts >/dev/null 2>&1 || true
find installer/scripts -name '._*' -delete
rm -f "dist/${COMPONENT_NAME}" "dist/${INSTALLER_NAME}.pkg"

pkgbuild \
    --root "$PAYLOAD" \
    --component-plist "$PLIST" \
    --identifier com.stupidit.agent \
    --version "$VERSION" \
    --install-location /Applications \
    --scripts installer/scripts \
    "dist/${COMPONENT_NAME}"

EXPAND="$WORK/component"
pkgutil --expand "dist/${COMPONENT_NAME}" "$EXPAND"
find "$EXPAND" -name '._*' -delete
pkgutil --flatten "$EXPAND" "dist/${COMPONENT_NAME}"

productbuild \
    --distribution installer/distribution.xml \
    --package-path dist \
    --resources installer/resources \
    "dist/${INSTALLER_NAME}.pkg"

rm -f "dist/${COMPONENT_NAME}"
echo "已生成 $(pwd)/dist/${INSTALLER_NAME}.pkg"
