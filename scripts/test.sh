#!/bin/zsh
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
RUN="$(mktemp -d "${TMPDIR:-/tmp}/livephoto-tests.XXXXXX")"
xcrun swiftc -target "$(uname -m)-apple-macosx14.0" -parse-as-library "$ROOT/LivePhotoArchive/Archive.swift" \
  "$ROOT/LivePhotoArchive/MediaEngine.swift" "$ROOT/LivePhotoArchive/ReleaseFeed.swift" \
  "$ROOT/Tests/ReleaseFeedTests.swift" "$ROOT/Tests/SyntheticPair.swift" "$ROOT/Tests/LIVPTests.swift" "$ROOT/Tests/SmokeTests.swift" -o "$RUN/tests"
mkdir "$RUN/results"
"$RUN/tests" "$RUN/results"
printf '\n测试数据保留在 %s\n' "$RUN/results"
