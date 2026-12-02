#!/usr/bin/env bash
# Renders the README mockups (docs/*.png) from scripts/mockups/mockup.html with headless Chrome on macOS.
# Replace them with real Windows screenshots once the app has been run on a PC.
set -euo pipefail
cd "$(dirname "$0")/.."
chrome="/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"
shot() { # <view> <width> <height>
  "$chrome" --headless=new --disable-gpu --hide-scrollbars --force-device-scale-factor=2 \
    --default-background-color=00000000 --window-size="$2,$3" \
    --screenshot="docs/$1.png" "file://$PWD/scripts/mockups/mockup.html?view=$1" >/dev/null 2>&1
}
shot panel 380 848
# docs/windows/tray.png and pill.png are real Windows 11 screenshots now; don't overwrite them.
shot gauge 220 92
ls -la docs
