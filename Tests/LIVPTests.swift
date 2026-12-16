import Foundation

extension SmokeTests {
  static func testLIVP(base: URL, input: URL) async throws {
    let fm = FileManager.default
    let root = base.appendingPathComponent("LIVP")
    let log = base.appendingPathComponent("LIVPLogs")
    try fm.createDirectory(at: root, withIntermediateDirectories: true)
    let photo = input.appendingPathComponent("TEST_002.HEIC")
    let video = input.appendingPathComponent("TEST_002.MOV")
    let originals = try [photo, video].map { try ArchiveIO.digest($0).2 }.sorted()
    let entries = [("IMG_1100.HEIC.heic", photo), ("IMG_1100.HEIC.mov", video)]
    let valid = root.appendingPathComponent("Cloud 001.LIVP")
    try ArchiveIO.create(files: entries, destination: valid)
    // An optional comment resembling an external index must never direct extraction.
    var data = try Data(contentsOf: valid).dropLast(2)
    let comment = Data((String(repeating: "0", count: 40) + "313030304C495650").utf8)
    data.le16(UInt16(comment.count))
    data.append(comment)
    try data.write(to: valid)
    try require(try ArchiveIO.poster(valid) == Data(contentsOf: photo), "LIVP still as poster")
    try require((try? ArchiveIO.manifest(valid)) == nil, "no invented LivePA manifest")

    // Use macOS zip only to generate an independent, comment-free DEFLATE fixture.
    let compressed = base.appendingPathComponent("compressed.livp")
    let zip = Process()
    zip.executableURL = URL(fileURLWithPath: "/usr/bin/zip")
    zip.arguments = ["-q", "-X", "-9", "-j", compressed.path, video.path, photo.path]
    try zip.run()
    zip.waitUntilExit()
    try require(
      zip.terminationStatus == 0 && (try Data(contentsOf: compressed)).u16(8) == 8,
      "deflated fixture, reversed member order")
    let decoded = try ArchiveIO.extractPair(
      compressed, into: base.appendingPathComponent("Inflated"))
    try require(
      try [decoded.photo, decoded.video].map { try ArchiveIO.digest($0).2 }.sorted() == originals,
      "DEFLATE originals")
    var damaged = try Data(contentsOf: compressed)
    damaged[60] ^= 0x80
    let broken = root.appendingPathComponent("broken.livp")
    try damaged.write(to: broken)
    try require(
      (try? ArchiveIO.extractPair(broken, into: base.appendingPathComponent("BadDeflate"))) == nil,
      "reject damaged DEFLATE")
    let mismatch = root.appendingPathComponent("mismatch.livp")
    try ArchiveIO.create(
      files: [entries[0], (entries[1].0, input.appendingPathComponent("AirDrop/TEST_001.MOV"))],
      destination: mismatch)
    try ArchiveIO.create(
      files: entries + [("extra.heic", photo)],
      destination: root.appendingPathComponent("ambiguous.livp"))
    try ArchiveIO.create(
      files: [entries[0]], destination: root.appendingPathComponent("missing.livp"))
    try ArchiveIO.create(
      files: [("path/IMG.heic", photo), entries[1]],
      destination: root.appendingPathComponent("nested.livp"))
    try ArchiveIO.create(
      files: [("still.jpg", input.appendingPathComponent("standalone.jpg")), entries[1]],
      destination: root.appendingPathComponent("no-id.livp"))
    try fm.copyItem(at: valid, to: root.appendingPathComponent("not-livepa.livepa"))
    try fm.copyItem(at: valid, to: root.appendingPathComponent("regular.zip"))
    let scan = try await MediaEngine.scan(root)
    let rejected = scan.items.filter { $0.kind == "其他文件" }
    try require(
      scan.items.count == 9 && rejected.count == 8
        && scan.items.first(where: { $0.kind == "LIVP" })?.name == valid.lastPathComponent,
      "LIVP validation requires exactly one native pair; never reinterpret ZIP or LivePA")
    let output = base.appendingPathComponent("LIVPPacked")
    let packed = try await MediaEngine.run(
      scan, parent: output, reverse: false, layout: .flat,
      reportsDirectory: log)
    try require(packed.report.entries.filter { $0.action == "packed" }.count == 1, "one conversion")
    let manifest = try ArchiveIO.manifest(output.appendingPathComponent("Cloud 001.livepa"))
    try require(
      manifest.resources.map(\.sha256).sorted() == originals
        && manifest.resources.allSatisfy { $0.originalName == $0.originalRelativePath },
      "LIVP to LivePA without transcoding or leaking temporary paths")
    let camera = base.appendingPathComponent("LIVPCamera")
    _ = try await MediaEngine.run(
      scan, parent: camera, reverse: true, layout: .camera,
      reportsDirectory: log)
    for item in rejected {
      for parent in [output, camera.appendingPathComponent("Preserved")] {
        try require(
          fm.contentsEqual(
            atPath: item.files[0].path,
            andPath: parent.appendingPathComponent(item.name).path),
          "preserve unsupported files intact")
      }
    }
    let flat = base.appendingPathComponent("LIVPFlat")
    _ = try await MediaEngine.run(
      MediaEngine.scan(output), parent: flat, reverse: true, layout: .flat,
      reportsDirectory: log)
    for (folder, names) in [
      (MediaEngine.cameraDirectory(camera), ["IMG_0001.HEIC", "IMG_0001.MOV"]),
      (flat, ["IMG_1100.heic", "IMG_1100.mov"]),
    ] {
      let hashes = try names.map { try ArchiveIO.digest(folder.appendingPathComponent($0)).2 }
      try require(hashes.sorted() == originals, "originals after direct or LivePA restore")
    }
    try fm.removeItem(at: valid)
    try fm.copyItem(at: mismatch, to: valid)
    let stale = try await MediaEngine.run(
      scan, parent: base.appendingPathComponent("ChangedLIVP"),
      reverse: false, layout: .flat, reportsDirectory: log)
    try require(
      stale.report.entries.filter { $0.error != nil }.count == 1
        && !fm.fileExists(atPath: stale.outputURL.appendingPathComponent("Cloud 001.livepa").path),
      "validate again after scan")
    print(
      "PASS — LIVP STORE/DEFLATE, optional comment, native validation, preservation, direct and LivePA restore"
    )
  }
}
