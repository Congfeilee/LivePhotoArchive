#!/bin/bash
# Run on the release Mac with the project keychain, AFTER the final DMG is built.
# Usage: ./scripts/sign-macos-update.sh path/to/LivePhotoArchive-X.Y.Z-macOS-arm64.dmg
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
bin="$root/build/Sparkle/bin"
[[ -x $bin/sign_update ]] || "$root/scripts/sparkle.sh"
account=cn.local.livephotoarchive.LivePhotoArchive
dmg="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
folder="$(dirname "$dmg")"
stage=$(mktemp -d "$folder/.appcast.XXXXXX")
trap 'rm -rf "$stage"' EXIT
mkdir "$stage/volume"
hdiutil verify "$dmg" >/dev/null
hdiutil attach -readonly -nobrowse -mountpoint "$stage/volume" "$dmg" >/dev/null
trap 'hdiutil detach "$stage/volume" && rm -rf "$stage"' EXIT
app="$stage/volume/LivePhotoArchive.app"
codesign --verify --strict --deep "$app"
field() { plutil -extract "$1" raw "$app/Contents/Info.plist"; }
version=$(field CFBundleShortVersionString)
build=$(field CFBundleVersion)
[[ $version =~ ^[0-9]+\.[0-9]+\.[0-9]+$ && $build =~ ^[0-9]+$ ]]
[[ $(basename "$dmg") == "LivePhotoArchive-$version-macOS-arm64.dmg" ]]
[[ $(field CFBundleIdentifier) == "$account" ]]
publicKey=$(field SUPublicEDKey)
[[ $publicKey == "$("$bin/generate_keys" --account "$account" -p)" ]] || { echo 'Missing or mismatched Sparkle signing key' >&2; exit 1; }
hdiutil detach "$stage/volume" >/dev/null
trap 'rm -rf "$stage"' EXIT
sign() { "$bin/sign_update" --account "$account" "$@"; }
signature=$(sign -p "$dmg")
feed="$stage/macOS-arm64.xml"
cat > "$feed" <<XML
<?xml version="1.0" encoding="utf-8"?>
<rss version="2.0" xmlns:sparkle="http://www.andymatuschak.org/xml-namespaces/sparkle">
  <channel>
    <title>LivePhotoArchive</title>
    <sparkle:bundleIdentifier>$account</sparkle:bundleIdentifier>
    <item>
      <title>实况照片归档 $version</title>
      <sparkle:version>$build</sparkle:version>
      <sparkle:shortVersionString>$version</sparkle:shortVersionString>
      <sparkle:minimumSystemVersion>14.0</sparkle:minimumSystemVersion>
      <link>https://github.com/Congfeilee/LivePhotoArchive/releases/tag/v$version</link>
      <enclosure url="https://github.com/Congfeilee/LivePhotoArchive/releases/download/v$version/$(basename "$dmg")" length="$(stat -f %z "$dmg")" type="application/octet-stream" sparkle:edSignature="$signature" />
    </item>
  </channel>
</rss>
XML
sign "$feed"
xcrun swift "$root/scripts/verify-macos-update.swift" "$publicKey" "$version" "$build" "$dmg" "$feed"
mv "$feed" "$folder/macOS-arm64.xml"
cd "$folder"
shasum -a 256 "$(basename "$dmg")" macOS-arm64.xml > SHA256SUMS.txt
cat SHA256SUMS.txt
