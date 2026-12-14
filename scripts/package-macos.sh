#!/bin/bash
# Build with XcodeGen so that Xcode versions predating the .xcproj format work too.
set -euo pipefail
cd "$(dirname "$0")/.."
root="$PWD"
version=0.5.0
mkdir -p build
stage=$(mktemp -d "$root/build/mac.XXXXXX")
for target in LivePhotoPreview LivePhotoThumbnail; do
  cmp LivePhotoArchive/Archive.swift "$target/Archive.swift"
done
cmp LivePhotoArchive/PlaybackCanvas.swift LivePhotoPreview/PlaybackCanvas.swift
cp -R LivePhotoArchive LivePhotoPreview LivePhotoThumbnail "$stage/"
cp scripts/macos.yml "$stage/project.yml"
cd "$stage"
xcodegen generate
xcodebuild -quiet -project LivePhotoArchive.xcodeproj -scheme LivePhotoArchive \
  -configuration Release -destination 'platform=macOS,arch=arm64' -derivedDataPath DerivedData \
  ARCHS=arm64 CODE_SIGN_IDENTITY=- CODE_SIGN_STYLE=Manual build
mkdir image
app=image/LivePhotoArchive.app
ditto DerivedData/Build/Products/Release/LivePhotoArchive.app "$app"
for bundle in "$app" "$app/Contents/PlugIns/LivePhotoPreview.appex" "$app/Contents/PlugIns/LivePhotoThumbnail.appex"; do
  plist="$bundle/Contents/Info.plist"
  test "$(plutil -extract CFBundleShortVersionString raw "$plist")" = "$version"
  exe=$(plutil -extract CFBundleExecutable raw "$plist")
  lipo "$bundle/Contents/MacOS/$exe" -verify_arch arm64
  codesign --verify --strict "$bundle"
  if [[ $bundle == *.appex ]]; then
    [[ $(plutil -extract NSExtension.NSExtensionPrincipalClass raw "$plist") == "$exe."* ]]
    codesign -d --entitlements - "$bundle" | grep -q 'com.apple.security.app-sandbox'
  fi
done
codesign --verify --deep --strict "$app"
ln -s /Applications image/Applications
cp "$root/LICENSE" image/
dmg="$root/build/LivePhotoArchive-$version-macOS-arm64.dmg"
hdiutil create -ov -volname LivePhotoArchive -srcfolder image -format UDZO "$dmg"
hdiutil verify "$dmg"
