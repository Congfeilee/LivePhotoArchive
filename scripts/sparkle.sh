#!/bin/bash
# Install the pinned upstream framework and signing tools outside tracked sources.
set -euo pipefail
cd "$(dirname "$0")/.."
version=2.11.0
hash=34940e60a4f8a0b1c3bcbb8a6ecc15a0708b55d0b667e9a3bfc732df354bb89e
mkdir -p build
archive="build/Sparkle-$version.tar.xz"
if [[ ! -f $archive ]]; then
  curl -fLSs --retry 3 "https://github.com/sparkle-project/Sparkle/releases/download/$version/Sparkle-$version.tar.xz" -o "$archive.tmp"
  mv "$archive.tmp" "$archive"
fi
echo "$hash  $archive" | shasum -a 256 -c -
stage=$(mktemp -d build/sparkle.XXXXXX)
trap 'rm -rf "$stage"' EXIT
tar -xf "$archive" -C "$stage" Sparkle.framework bin LICENSE
codesign --verify --strict --deep "$stage/Sparkle.framework"
rm -rf build/Sparkle
mv "$stage" build/Sparkle
