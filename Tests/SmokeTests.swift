import Foundation

@main struct SmokeTests {
  static func require(_ condition: Bool, _ message: String) throws {
    if !condition { throw ArchiveFailure("TEST FAILED — " + message) }
  }
  static func main() async throws {
    try testUpdates()
    let base = URL(fileURLWithPath: CommandLine.arguments[1]).standardizedFileURL
      .resolvingSymlinksInPath()
    let input = base.appendingPathComponent("Input")
    let fm = FileManager.default
    try fm.createDirectory(
      at: input.appendingPathComponent("AirDrop"), withIntermediateDirectories: true)
    // Simulate an AirDrop subfolder and an unmodified export at the root.
    for (folder, stem) in [
      (input.appendingPathComponent("AirDrop"), "TEST_001"), (input, "TEST_002"),
    ] {
      try await SyntheticPair.write(
        photo: folder.appendingPathComponent(stem + ".HEIC"),
        movie: folder.appendingPathComponent(stem + ".MOV"))
    }
    // An image without a Live Photo ID, a sidecar and an unknown file.
    try MediaEngine.poster(
      input.appendingPathComponent("AirDrop/TEST_001.HEIC"),
      destination: input.appendingPathComponent("standalone.jpg"))
    try Data("sidecar retained".utf8).write(to: input.appendingPathComponent("TEST_001.AAE"))
    try Data("unknown retained".utf8).write(to: input.appendingPathComponent("notes.bin"))
    let shallow = try await MediaEngine.scan(input)
    try require(shallow.fileCount == 5, "default scan stays in the selected directory")
    let nested = input.appendingPathComponent("AirDrop/Nested")
    try fm.createDirectory(at: nested, withIntermediateDirectories: true)
    try Data().write(to: nested.appendingPathComponent("ignored.txt"))
    let scan = try await MediaEngine.scan(input, includeChildren: true)
    try require(scan.fileCount == 7, "seven input files")
    try require(scan.items.filter { $0.kind == "实况照片" }.count == 2, "two sample pairs")
    try require(scan.items.count == 5, "standalone and unknown retained")
    let packedResult = try await MediaEngine.run(
      scan, parent: base.appendingPathComponent("Packed"), reverse: false, layout: .flat)
    let packed = packedResult.outputURL
    try require(
      packed.path == base.appendingPathComponent("Packed").path, "direct packed destination")
    try require(
      packedResult.reportURL != nil
        && !fm.fileExists(atPath: packed.appendingPathComponent("LivePhoto-Report.json").path),
      "report outside media")
    let packedScan = try await MediaEngine.scan(packed)
    try require(packedScan.items.filter { $0.kind == "存档" }.count == 2, "two single-file archives")
    let restored = try await MediaEngine.run(
      packedScan, parent: base.appendingPathComponent("Restored"), reverse: true, layout: .flat
    ).outputURL
    let restoredScan = try await MediaEngine.scan(restored)
    try require(restoredScan.items.filter { $0.kind == "实况照片" }.count == 2, "two pairs restored")
    let originalHashes = try scan.items.flatMap(\.files).map { try ArchiveIO.digest($0).2 }
    let restoredHashes = try restoredScan.items.flatMap(\.files).map { try ArchiveIO.digest($0).2 }
    try require(
      originalHashes.allSatisfy { restoredHashes.contains($0) },
      "every original byte-for-byte retained")
    let camera = try await MediaEngine.run(
      packedScan, parent: base.appendingPathComponent("Camera"), reverse: true, layout: .camera
    ).outputURL
    let cameraFiles = try fm.contentsOfDirectory(
      at: camera.appendingPathComponent("DCIM/100CANON"), includingPropertiesForKeys: nil)
    try require(cameraFiles.count == 5, "camera folder has paired originals and standalone photo")
    try require(
      cameraFiles.allSatisfy { $0.deletingPathExtension().lastPathComponent.count == 8 },
      "eight-character camera names")
    // ID matching across different basenames. Never infer a pair from a filename alone.
    let renamed = base.appendingPathComponent("Renamed")
    try fm.createDirectory(at: renamed, withIntermediateDirectories: true)
    try fm.copyItem(
      at: input.appendingPathComponent("AirDrop/TEST_001.HEIC"),
      to: renamed.appendingPathComponent("photo-A.HEIC"))
    try fm.copyItem(
      at: input.appendingPathComponent("AirDrop/TEST_001.MOV"),
      to: renamed.appendingPathComponent("video-B.MOV"))
    let renamedScan = try await MediaEngine.scan(renamed)
    try require(
      renamedScan.items.count == 1 && renamedScan.items[0].kind == "实况照片",
      "ID based pairing with differing names")
    try fm.copyItem(
      at: renamed.appendingPathComponent("photo-A.HEIC"),
      to: renamed.appendingPathComponent("duplicate.HEIC"))
    let ambiguous = try await MediaEngine.scan(renamed)
    try require(
      ambiguous.items.count == 3 && ambiguous.items.allSatisfy { $0.kind != "实况照片" },
      "ambiguous ID keeps all files")
    let orphan = base.appendingPathComponent("Orphan")
    try fm.createDirectory(at: orphan, withIntermediateDirectories: true)
    try fm.copyItem(
      at: input.appendingPathComponent("AirDrop/TEST_001.MOV"),
      to: orphan.appendingPathComponent("alone.MOV"))
    try fm.copyItem(
      at: input.appendingPathComponent("standalone.jpg"),
      to: orphan.appendingPathComponent("alone.jpg"))
    let orphanScan = try await MediaEngine.scan(orphan)
    try require(
      orphanScan.items.count == 2 && orphanScan.items.allSatisfy { $0.kind != "实况照片" },
      "same basename cannot force pairing")
    let orphanOutput = try await MediaEngine.run(
      orphanScan, parent: base.appendingPathComponent("OrphanPacked"), reverse: false, layout: .flat
    ).outputURL
    try require(
      fm.fileExists(atPath: orphanOutput.appendingPathComponent("alone.MOV").path),
      "unmatched movie copied")
    try require(
      packedScan.items.filter { $0.kind == "存档" }.allSatisfy {
        $0.files[0].pathExtension == "livepa"
      }, "new suffix written")
    let legacyRoot = base.appendingPathComponent("Legacy")
    try fm.createDirectory(at: legacyRoot, withIntermediateDirectories: true)
    let sample = packedScan.items.first { $0.kind == "存档" }!.files[0]
    for ext in ["lpa", "livephotoarchive", "LIVEPA"] {
      try fm.copyItem(at: sample, to: legacyRoot.appendingPathComponent("sample." + ext))
    }
    let legacyScan = try await MediaEngine.scan(legacyRoot)
    let legacyResult = try await MediaEngine.run(
      legacyScan, parent: base.appendingPathComponent("LegacyRestored"), reverse: true,
      layout: .flat)
    try require(
      legacyScan.items.count == 3 && legacyScan.items.filter { $0.kind == "存档" }.count == 1
        && legacyResult.report.entries.count == 3
        && legacyResult.report.entries.allSatisfy { $0.error == nil },
      "only uppercase LIVEPA recognized")
    for ext in ["lpa", "livephotoarchive"] {
      let old = legacyRoot.appendingPathComponent("sample." + ext)
      try require((try? ArchiveIO.manifest(old)) == nil, "reject renamed archive")
      let copy = legacyResult.outputURL.appendingPathComponent(old.lastPathComponent)
      try require(fm.contentsEqual(atPath: old.path, andPath: copy.path), "keep old files intact")
    }
    // System artifacts are skipped without deleting sources. Genuine hidden inputs stay.
    let metadataRoot = base.appendingPathComponent("Metadata")
    try fm.createDirectory(at: metadataRoot, withIntermediateDirectories: true)
    for name in [
      ".DS_Store", "Thumbs.db", "desktop.ini", "ehthumbs.db", "ehthumbs_vista.db", ".keep",
      "._ordinary", "notes.json", "sidecar.AAE", "foreign.livephoto", "foreign.lpa",
      "foreign.livepa",
    ] {
      try Data("user data".utf8).write(to: metadataRoot.appendingPathComponent(name))
    }
    try Data([0, 5, 22, 7, 1, 2, 3]).write(to: metadataRoot.appendingPathComponent("._appledouble"))
    for name in [
      ".Spotlight-V100", ".Trashes", ".fseventsd", "$RECYCLE.BIN", "System Volume Information",
      "__MACOSX",
    ] {
      try fm.createDirectory(
        at: metadataRoot.appendingPathComponent(name), withIntermediateDirectories: true)
      try Data("ignored".utf8).write(to: metadataRoot.appendingPathComponent(name + "/data"))
    }
    let metaScan = try await MediaEngine.scan(metadataRoot)
    try require(
      metaScan.ignoredCount == 12 && metaScan.fileCount == 7,
      "precise system artifact filtering \(metaScan.ignoredCount) \(metaScan.fileCount) \(metaScan.items.map(\.name))"
    )
    try require(
      metaScan.items.allSatisfy { $0.kind == "其他文件" }, "foreign same-extension files preserved")
    let metaOut = try await MediaEngine.run(
      metaScan, parent: base.appendingPathComponent("MetadataOut"), reverse: true, layout: .flat)
    try require(
      metaOut.report.entries.allSatisfy { $0.error == nil } && metaOut.report.entries.count == 7,
      "unknown files and hidden data copied")
    try require(
      fm.fileExists(atPath: metadataRoot.appendingPathComponent(".DS_Store").path),
      "no source deletion")
    // Camera root, DCIM and existing camera folder all resolve without extra wrapping.
    let cameraRoot = base.appendingPathComponent("ExistingCamera")
    let cameraDir = cameraRoot.appendingPathComponent("DCIM/100CANON")
    try fm.createDirectory(at: cameraDir, withIntermediateDirectories: true)
    let existing = cameraDir.appendingPathComponent("img_0001.mov")
    try Data("must survive".utf8).write(to: existing)
    let stemGuard = cameraDir.appendingPathComponent("IMG_0002.AAE")
    try Data("reserved stem".utf8).write(to: stemGuard)
    let existingHash = try ArchiveIO.digest(existing).2
    try require(
      MediaEngine.cameraDirectory(cameraRoot).standardizedFileURL.path
        == cameraDir.standardizedFileURL.path,
      "root resolves camera directory \(MediaEngine.cameraDirectory(cameraRoot).path) expected \(cameraDir.path)"
    )
    try require(
      MediaEngine.cameraDirectory(cameraRoot.appendingPathComponent("DCIM")).standardizedFileURL
        .path == cameraDir.standardizedFileURL.path, "DCIM resolves camera directory")
    try require(
      MediaEngine.cameraDirectory(cameraDir).resolvingSymlinksInPath().path
        == cameraDir.resolvingSymlinksInPath().path, "100CANON used directly")
    for selected in [cameraDir, cameraRoot.appendingPathComponent("DCIM"), cameraRoot] {
      let result = try await MediaEngine.run(
        packedScan, parent: selected, reverse: true, layout: .camera)
      try require(
        result.report.entries.allSatisfy { $0.error == nil },
        "existing camera directory accepts media")
      try require(
        !fm.fileExists(atPath: cameraDir.appendingPathComponent("DCIM").path), "no nested DCIM")
    }
    let afterHash = try ArchiveIO.digest(existing).2
    try require(afterHash == existingHash, "existing camera file preserved")
    let cameraPairs = try await MediaEngine.scan(cameraDir)
    // Three exports intentionally repeat IDs, so validate output pairs individually instead.
    let photoFiles = try fm.contentsOfDirectory(at: cameraDir, includingPropertiesForKeys: nil)
      .filter { $0.pathExtension.uppercased() == "HEIC" }
    try require(photoFiles.count == 6, "three camera exports kept all six originals")
    for photo in photoFiles {
      try require(
        await MediaEngine.isNativeLivePhoto(
          photo: photo, video: photo.deletingPathExtension().appendingPathExtension("MOV")),
        "camera pair remains native")
    }
    _ = cameraPairs
    let repeated = try await MediaEngine.run(
      packedScan, parent: restored, reverse: true, layout: .flat)
    try require(
      repeated.report.entries.allSatisfy { $0.error == nil }, "flat repeat uses new names")
    let flatPhotos = try fm.contentsOfDirectory(at: restored, includingPropertiesForKeys: nil)
      .filter { $0.pathExtension.uppercased() == "HEIC" }
    try require(flatPhotos.count == 4, "flat repeat preserves previous results")
    for destination in [input, input.appendingPathComponent("Nested"), base] {
      do {
        _ = try await MediaEngine.run(scan, parent: destination, reverse: false, layout: .flat)
        throw ArchiveFailure("TEST FAILED — overlapping output accepted")
      } catch { if error.localizedDescription.contains("TEST FAILED") { throw error } }
    }
    // Invalid report storage must not turn a successful export into a failure.
    let logBlock = base.appendingPathComponent("LogBlock")
    try Data("file".utf8).write(to: logBlock)
    let noLog = try await MediaEngine.run(
      orphanScan, parent: base.appendingPathComponent("NoLog"), reverse: false, layout: .flat,
      reportsDirectory: logBlock)
    try require(
      noLog.reportURL == nil && noLog.report.entries.allSatisfy { $0.error == nil },
      "report failure leaves completed media")
    let cancelledTask = Task {
      withUnsafeCurrentTask { $0?.cancel() }
      return try await MediaEngine.run(
        scan, parent: base.appendingPathComponent("Cancelled"), reverse: false, layout: .flat)
    }
    let cancelled = try await cancelledTask.value
    try require(
      cancelled.report.cancelled && cancelled.report.entries.isEmpty,
      "cancelled batch leaves no partial output")
    // Reject truncation, corruption and a traversal entry.
    let archives = packedScan.items.filter { $0.kind == "存档" }.map { $0.files[0] }
    var bytes = try Data(contentsOf: archives[0])
    bytes[70] ^= 0xff
    let corrupt = base.appendingPathComponent("corrupt.livepa")
    try bytes.write(to: corrupt)
    do {
      _ = try ArchiveIO.unpack(corrupt, into: base.appendingPathComponent("bad-unpack"))
      throw ArchiveFailure("TEST FAILED — corruption accepted")
    } catch { if error.localizedDescription.contains("TEST FAILED") { throw error } }
    let truncated = base.appendingPathComponent("truncated.livepa")
    try bytes.prefix(100).write(to: truncated)
    do {
      _ = try ArchiveIO.manifest(truncated)
      throw ArchiveFailure("TEST FAILED — truncation accepted")
    } catch { if error.localizedDescription.contains("TEST FAILED") { throw error } }
    try require(
      !ArchiveIO.safeEntry("../escape") && !ArchiveIO.safeEntry("/absolute")
        && !ArchiveIO.safeEntry("a/../../b"), "unsafe archive paths rejected")
    try await testLIVP(base: base, input: input)
    let summary =
      "PASS — 2 synthetic PhotoKit pairs, original SHA-256 round trip, standalone image/movie, sidecar/unknown, mixed names, ambiguous IDs, camera layout, CRC/truncation/path rejection.\nPACKED \(packed.path)\nRESTORED \(restored.path)\nCAMERA \(camera.path)\n"
    try summary.write(
      to: base.appendingPathComponent("TestResults.txt"), atomically: true, encoding: .utf8)
    print(summary)
  }
}
