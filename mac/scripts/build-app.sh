#!/bin/bash
# Builds Mac Vitals.app (universal: Apple silicon + Intel), ad-hoc signs it, and packages a DMG and a zip in dist/.
set -euo pipefail
cd "$(dirname "$0")/.."

VERSION="${VERSION:-$(tr -d "[:space:]" < ../VERSION)}"   # one version for the Mac and Windows apps
APP="build/Mac Vitals.app"
BUNDLE_ID="io.github.martinmrm34.macvitals"

echo "› Building $VERSION"
swift build -c release --arch arm64 --arch x86_64
BIN="$(swift build -c release --arch arm64 --arch x86_64 --show-bin-path)/MacVitals"

echo "› Drawing icon"
rm -rf build/AppIcon.iconset
swift scripts/make-icon.swift build/AppIcon.iconset
iconutil -c icns build/AppIcon.iconset -o build/AppIcon.icns

echo "› Assembling bundle"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN" "$APP/Contents/MacOS/MacVitals"
cp build/AppIcon.icns "$APP/Contents/Resources/AppIcon.icns"
cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>Mac Vitals</string>
  <key>CFBundleDisplayName</key><string>Mac Vitals</string>
  <key>CFBundleIdentifier</key><string>$BUNDLE_ID</string>
  <key>CFBundleExecutable</key><string>MacVitals</string>
  <key>CFBundleIconFile</key><string>AppIcon</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleVersion</key><string>$VERSION</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>LSUIElement</key><true/>
  <key>LSApplicationCategoryType</key><string>public.app-category.utilities</string>
  <key>NSHumanReadableCopyright</key><string>MIT License</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST

echo "› Signing (ad-hoc, no Apple Developer account)"
codesign --force --sign - --options runtime "$APP"
codesign --verify --strict "$APP"

echo "› Packaging"
mkdir -p dist
rm -f "dist/MacVitals-$VERSION.zip" "dist/MacVitals-$VERSION.dmg"
ditto -c -k --keepParent "$APP" "dist/MacVitals-$VERSION.zip"
STAGE="build/dmg"; rm -rf "$STAGE"; mkdir -p "$STAGE"
cp -R "$APP" "$STAGE/"
ln -s /Applications "$STAGE/Applications"
hdiutil create -quiet -volname "Mac Vitals" -srcfolder "$STAGE" -ov -format UDZO "dist/MacVitals-$VERSION.dmg"

echo "✓ dist/MacVitals-$VERSION.dmg"
echo "✓ dist/MacVitals-$VERSION.zip"
