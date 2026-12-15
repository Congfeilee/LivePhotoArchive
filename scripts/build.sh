#!/bin/zsh
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DESTINATION="${1:-$ROOT/build}"
mkdir -p "$DESTINATION"
DESTINATION="$(cd "$DESTINATION" && pwd)"
for TARGET in LivePhotoPreview LivePhotoThumbnail; do
  cmp "$ROOT/LivePhotoArchive/Archive.swift" "$ROOT/$TARGET/Archive.swift"
done
cmp "$ROOT/LivePhotoArchive/PlaybackCanvas.swift" "$ROOT/LivePhotoPreview/PlaybackCanvas.swift"
"$ROOT/scripts/sparkle.sh"
xcrun xcodebuild -project "$ROOT/LivePhotoArchive.xcodeproj" \
  -scheme LivePhotoArchive -configuration Release \
  -destination 'platform=macOS,arch=arm64' \
  -derivedDataPath "$DESTINATION/DerivedData" build
/usr/bin/ditto "$DESTINATION/DerivedData/Build/Products/Release/LivePhotoArchive.app" "$DESTINATION/LivePhotoArchive.app"
/usr/bin/codesign --verify --deep --strict "$DESTINATION/LivePhotoArchive.app"
printf '\n应用已生成 %s\n' "$DESTINATION/LivePhotoArchive.app"
