#!/bin/zsh
set -euo pipefail
ROOT="$(cd "$(dirname "$0")" && pwd)"
BUILD="$ROOT/build/CodexQuotaMonitor.app"
DEST="$HOME/Applications/CodexQuotaMonitor.app"
mkdir -p "$BUILD/Contents/MacOS" "$BUILD/Contents/Resources" "$HOME/Applications"
clang -arch x86_64 -arch arm64 -fobjc-arc -framework Cocoa "$ROOT/Monitor.m" -o "$BUILD/Contents/MacOS/CodexQuotaMonitor"
cp "$ROOT/codex_quota_monitor.py" "$BUILD/Contents/Resources/"
cp "$ROOT/Info.plist" "$BUILD/Contents/Info.plist"
(
  cd "$ROOT/../bridge"
  for arch in amd64 arm64; do
    CGO_ENABLED=0 GOOS=darwin GOARCH="$arch" go build -mod=readonly -trimpath -ldflags="-s -w" -o "$ROOT/build/bridge-$arch" .
  done
  lipo -create "$ROOT/build/bridge-amd64" "$ROOT/build/bridge-arm64" -output "$BUILD/Contents/MacOS/FeishuBridge"
)
codesign --force --deep --sign - "$BUILD"
if [[ "${1:-}" == "--dmg" ]]; then
    VERSION=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$BUILD/Contents/Info.plist")
    STAGE=$(mktemp -d)
    trap 'rm -rf "$STAGE"' EXIT
    ditto "$BUILD" "$STAGE/CodexQuotaMonitor.app"
    ln -s /Applications "$STAGE/Applications"
    hdiutil create -size 48m -ov -fs HFS+ -format UDZO -volname "Codex Quota Monitor $VERSION" \
        -srcfolder "$STAGE" "$ROOT/build/CodexQuotaMonitor-$VERSION-universal.dmg"
    hdiutil verify "$ROOT/build/CodexQuotaMonitor-$VERSION-universal.dmg" >/dev/null
    exit 0
fi
if pgrep -x CodexQuotaMonitor >/dev/null; then
    echo "请先从菜单栏退出正在运行的 Codex Quota Monitor，再重新运行安装脚本。"
    exit 1
fi
ditto "$BUILD" "$DEST"
/usr/bin/python3 "$DEST/Contents/Resources/codex_quota_monitor.py" --update-hook
open "$DEST"
echo "已安装并启动：$DEST"
