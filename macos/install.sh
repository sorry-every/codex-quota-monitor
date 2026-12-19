#!/bin/zsh
set -euo pipefail
ROOT="$(cd "$(dirname "$0")" && pwd)"
BUILD="$ROOT/build/CodexQuotaMonitor.app"
DEST="$HOME/Applications/CodexQuotaMonitor.app"
mkdir -p "$BUILD/Contents/MacOS" "$BUILD/Contents/Resources" "$HOME/Applications"
clang -arch x86_64 -arch arm64 -fobjc-arc -framework Cocoa "$ROOT/Monitor.m" -o "$BUILD/Contents/MacOS/CodexQuotaMonitor"
cp "$ROOT/codex_quota_monitor.py" "$BUILD/Contents/Resources/"
cp "$ROOT/Info.plist" "$BUILD/Contents/Info.plist"
codesign --force --deep --sign - "$BUILD"
if pgrep -x CodexQuotaMonitor >/dev/null; then
    echo "请先从菜单栏退出正在运行的 Codex Quota Monitor，再重新运行安装脚本。"
    exit 1
fi
ditto "$BUILD" "$DEST"
/usr/bin/python3 "$DEST/Contents/Resources/codex_quota_monitor.py" --update-hook
open "$DEST"
echo "已安装并启动：$DEST"
