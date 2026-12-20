#!/bin/bash
# From the repository root: bash macos/build.sh 2.46.0-beta001
set -euo pipefail
cd "$(dirname "$0")/.."
version="${1:?Specify the release version}"
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-beta[0-9]{3})?$ ]] || { echo 'Invalid version' >&2; exit 1; }
work="$(mktemp -d "${TMPDIR:-/tmp}/remindly.XXXXXXXX")"
trap 'rm -rf "$work"' EXIT
app="$work/image/Remindly.app"
contents="$app/Contents"
resources="$contents/Resources"
exe="$contents/MacOS/Remindly"
iconset="$work/Remindly.iconset"
dmg="dist/macOS/Remindly_$version.dmg"
mkdir -p "$contents/MacOS" "$resources" "$iconset" dist/macOS
cp macos/Tasks.html "$resources/"
cp windows/src/Remindly.App/Assets/app-256.png "$resources/icon.png"
for size in 16 32 128 256 512; do
    sips -z "$size" "$size" "$resources/icon.png" --out "$iconset/icon_${size}x${size}.png" >/dev/null
    sips -z "$((2*size))" "$((2*size))" "$resources/icon.png" --out "$iconset/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil --convert icns "$iconset" -o "$resources/Remindly.icns"
cat > "$contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleIdentifier</key><string>com.krishnabhunia.Remindly</string>
    <key>CFBundleName</key><string>Remindly</string>
    <key>CFBundleExecutable</key><string>Remindly</string>
    <key>CFBundleIconFile</key><string>Remindly.icns</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleShortVersionString</key><string>${version%%-*}</string>
    <key>CFBundleVersion</key><string>${version%%-*}</string>
    <key>RemindlyVersion</key><string>$version</string>
    <key>LSMinimumSystemVersion</key><string>13.0</string>
    <key>LSMultipleInstancesProhibited</key><true/>
    <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST
plutil -lint "$contents/Info.plist"
for arch in arm64 x86_64; do
    xcrun --sdk macosx swiftc -parse-as-library -swift-version 5 -O -target "${arch}-apple-macosx13.0" \
        -framework AppKit -framework WebKit macos/*.swift -o "$work/$arch"
done
xcrun lipo -create "$work/arm64" "$work/x86_64" -output "$exe"
xcrun lipo -verify_arch arm64 x86_64 "$exe"
codesign --force --sign - --timestamp=none "$app"
codesign --verify --strict "$app"
"$exe" --smoke
ln -s /Applications "$work/image/Applications"
hdiutil create -ov -volname "Remindly $version" -srcfolder "$work/image" -format UDZO "$dmg"
codesign --sign - --timestamp=none "$dmg"
codesign --verify "$dmg"
hdiutil verify "$dmg"
