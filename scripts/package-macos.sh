#!/bin/bash
# Build with XcodeGen so that Xcode versions predating the .xcproj format work too.
set -euo pipefail
cd "$(dirname "$0")/.."
root="$PWD"
version=$(awk -F"'" '/MARKETING_VERSION:/ {print $2}' scripts/macos.yml)
[[ $version =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]
python3 -c 'import dmgbuild, ds_store'
./scripts/sparkle.sh
stage=$(mktemp -d "$root/build/mac.XXXXXX")
trap 'rm -rf "$stage"' EXIT
for target in LivePhotoPreview LivePhotoThumbnail; do
  cmp LivePhotoArchive/Archive.swift "$target/Archive.swift"
done
cmp LivePhotoArchive/PlaybackCanvas.swift LivePhotoPreview/PlaybackCanvas.swift
cp -R LivePhotoArchive LivePhotoPreview LivePhotoThumbnail "$stage/"
ditto build/Sparkle/Sparkle.framework "$stage/Sparkle.framework"
cp scripts/macos.yml "$stage/project.yml"
cd "$stage"
xcodegen generate
xcodebuild -quiet -project LivePhotoArchive.xcodeproj -scheme LivePhotoArchive \
  -configuration Release -destination 'platform=macOS,arch=arm64' -derivedDataPath DerivedData \
  ARCHS=arm64 CODE_SIGN_IDENTITY=- CODE_SIGN_STYLE=Manual build
mkdir image
app=image/LivePhotoArchive.app
ditto DerivedData/Build/Products/Release/LivePhotoArchive.app "$app"
cp "$root/build/Sparkle/LICENSE" "$app/Contents/Resources/Sparkle-LICENSE.txt"
cp "$root/LICENSE" "$app/Contents/Resources/LICENSE.txt"
# Finish changes before signing. Preserve the sandbox entitlements on the extensions.
for bundle in "$app"/Contents/PlugIns/*.appex "$app"; do
  plist="$bundle/Contents/Info.plist"
  test "$(plutil -extract CFBundleShortVersionString raw "$plist")" = "$version"
  exe=$(plutil -extract CFBundleExecutable raw "$plist")
  lipo "$bundle/Contents/MacOS/$exe" -verify_arch arm64
  # Reuse Xcode's signed capabilities, excluding the local debugger permission.
  codesign -d --entitlements - --xml "$bundle" > signed.plist
  signing=()
  if [[ -s signed.plist ]]; then
    python3 -c 'import plistlib, sys
caps = plistlib.load(sys.stdin.buffer)
caps.pop("com.apple.security.get-task-allow", None)
if caps: plistlib.dump(caps, sys.stdout.buffer)' < signed.plist > distribution.plist
    if [[ -s distribution.plist ]]; then signing=(--entitlements distribution.plist); fi
  fi
  xcrun strip -S "$bundle/Contents/MacOS/$exe"
  codesign --force --sign - --preserve-metadata=identifier,flags "${signing[@]+"${signing[@]}"}" "$bundle"
  codesign --verify --strict "$bundle"
  if codesign -d --entitlements - "$bundle" | grep -q 'com.apple.security.get-task-allow'; then
    echo "Debug entitlement in $bundle" >&2
    exit 1
  fi
  if [[ $bundle == *.appex ]]; then
    [[ $(plutil -extract NSExtension.NSExtensionPrincipalClass raw "$plist") == "$exe."* ]]
    codesign -d --entitlements - "$bundle" | grep -q 'com.apple.security.app-sandbox'
  fi
done
codesign --verify --deep --strict "$app"
"$root/scripts/dmg/create.sh" "$app" "$root/build"
