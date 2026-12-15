#!/bin/bash
# Package an already signed release, keeping staging apps out of Spotlight.
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
source_app="$(cd "$1" && pwd)"
destination="$(cd "$2" && pwd)"
version=$(plutil -extract CFBundleShortVersionString raw "$source_app/Contents/Info.plist")
[[ $version =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]
stage=$(mktemp -d "${TMPDIR:-/tmp}/livepa-dmg.XXXXXX")
trap 'rm -rf "$stage"' EXIT
cd "$stage"
mkdir image
ditto "$source_app" image/LivePhotoArchive.app
dmg="$destination/LivePhotoArchive-$version-macOS-arm64.dmg"
xcrun swift "$root/scripts/dmg/Background.swift" "$version"
python3 -m dmgbuild -s "$root/scripts/dmg/settings.py" "LivePhotoArchive $version" "$stage/package.dmg"
hdiutil verify "$stage/package.dmg"
mkdir mounted
hdiutil attach -readonly -nobrowse -mountpoint "$stage/mounted" "$stage/package.dmg"
trap 'hdiutil detach "$stage/mounted" && rm -rf "$stage"' EXIT
codesign --verify --deep --strict mounted/LivePhotoArchive.app
python3 "$root/scripts/dmg/verify.py" mounted
hdiutil detach "$stage/mounted"
trap 'rm -rf "$stage"' EXIT
mv package.dmg "$dmg"
shasum -a 256 "$dmg"
