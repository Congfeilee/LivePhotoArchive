import Foundation

extension SmokeTests {
  static func testUpdates() throws {
    func release(
      _ version: String, draft: Bool = false, preview: Bool = false,
      arch: String = "arm64", state: String = "uploaded", size: Int = 1
    ) -> [String: Any] {
      [
        "tag_name": "v" + version, "draft": draft, "prerelease": preview,
        "assets": [
          ["name": "LivePhotoArchive-\(version)-macOS-\(arch).dmg", "state": state, "size": size]
        ],
      ]
    }
    let data = try JSONSerialization.data(withJSONObject: [
      release("0.10.0", preview: true), release("0.9.9"), release("2.0.0", draft: true),
      release("1.0.0", arch: "x86_64"), release("1.7.0", state: "new"), release("1.9.1", size: 0),
      release("1.0.0-rc1"), release("2.0.0/other"), release("01.2.3"), release("2.0"),
    ])
    let next = try ReleaseFeed.latest(data, current: "0.4.1")
    try require(
      next == .init(version: "0.10.0", preview: true), "select highest compatible uploaded DMG")
    try require(
      next?.download.absoluteString
        == "https://github.com/Congfeilee/LivePhotoArchive/releases/download/v0.10.0/LivePhotoArchive-0.10.0-macOS-arm64.dmg",
      "GitHub download URL")
    try require(
      next?.notes.absoluteString
        == "https://github.com/Congfeilee/LivePhotoArchive/releases/tag/v0.10.0",
      "release notes URL")
    try require(try ReleaseFeed.latest(data, current: "0.10.0") == nil, "no same-version update")
    try require(try ReleaseFeed.latest(data, current: "1.0.0") == nil, "no downgrade")
    try require(
      try ReleaseFeed.latest(Data("[]".utf8), current: "0.4.1") == nil, "empty repository")
    let stable = try ReleaseFeed.latest(
      JSONSerialization.data(withJSONObject: [release("1.0.0")]), current: "0.4.1")
    try require(stable == .init(version: "1.0.0", preview: false), "stable release")
    print(
      "PASS — update feed, version ordering, prerelease, draft and platform filtering, release URLs"
    )
  }
}
