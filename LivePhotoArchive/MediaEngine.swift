import AVFoundation
import AppKit
import Darwin
import Foundation
import ImageIO
import Photos
import UniformTypeIdentifiers

struct MediaItem: Identifiable, Sendable {
  let id: UUID
  var name: String
  var kind: String
  var files: [URL]
  var contentIdentifier: String?
  var note: String
  init(
    name: String, kind: String, files: [URL], contentIdentifier: String? = nil, note: String = ""
  ) {
    id = UUID()
    self.name = name
    self.kind = kind
    self.files = files
    self.contentIdentifier = contentIdentifier
    self.note = note
  }
}
struct ScanResult: Sendable {
  var root: URL
  var items: [MediaItem]
  var warnings: [String]
  var fileCount: Int
  var ignoredCount: Int = 0
}
struct OperationReport: Codable, Sendable {
  struct Entry: Codable, Sendable {
    var sources: [String]
    var outputs: [String]
    var action: String
    var error: String?
  }
  var version = 1
  var startedAt: String
  var mode: String
  var inputRoot: String
  var outputRoot: String
  var warnings: [String]
  var entries: [Entry]
  var cancelled: Bool
}
struct OperationResult: Sendable {
  var outputURL: URL
  var report: OperationReport
  var reportURL: URL?
}
enum ExportLayout: String, CaseIterable, Identifiable {
  case flat = "平铺原始文件"
  case camera = "相机目录 DCIM/100CANON"
  var id: String { rawValue }
}

enum MediaEngine {
  static let fm = FileManager.default
  // Only known system artifacts are ignored. Other hidden files remain ordinary inputs.
  static func isSystemArtifact(_ url: URL, isDirectory: Bool) -> Bool {
    let name = url.lastPathComponent.lowercased()
    if isDirectory {
      return [
        ".spotlight-v100", ".trashes", ".fseventsd", "__macosx", "$recycle.bin",
        "system volume information",
      ].contains(name)
    }
    if [".ds_store", "thumbs.db", "ehthumbs.db", "ehthumbs_vista.db", "desktop.ini"].contains(name)
    {
      return true
    }
    if name.hasPrefix("._"), let handle = try? FileHandle(forReadingFrom: url) {
      defer { try? handle.close() }
      return (try? handle.read(upToCount: 4)) == Data([0x00, 0x05, 0x16, 0x07])
    }
    return false
  }
  static func cameraDirectory(_ selected: URL) -> URL {
    let selected = selected.standardizedFileURL
    let name = selected.lastPathComponent.uppercased()
    if name == "100CANON"
      || (selected.deletingLastPathComponent().lastPathComponent.uppercased() == "DCIM"
        && name.range(of: "^[1-9][0-9]{2}[A-Z0-9_]{5}$", options: .regularExpression) != nil)
    {
      return selected
    }
    func child(_ parent: URL, _ name: String) -> URL {
      let existing = try? fm.contentsOfDirectory(
        at: parent, includingPropertiesForKeys: [.isDirectoryKey])
      return existing?.first { $0.lastPathComponent.caseInsensitiveCompare(name) == .orderedSame }
        ?? parent.appendingPathComponent(name)
    }
    let dcim = name == "DCIM" ? selected : child(selected, "DCIM")
    return child(dcim, "100CANON")
  }
  static func photoID(_ url: URL) -> String? {
    guard let image = CGImageSourceCreateWithURL(url as CFURL, nil),
      let properties = CGImageSourceCopyPropertiesAtIndex(image, 0, nil) as? [String: Any],
      let apple = properties[kCGImagePropertyMakerAppleDictionary as String] as? [String: Any],
      let identifier = apple["17"] as? String, !identifier.isEmpty
    else { return nil }
    return identifier.uppercased()
  }
  static func movieID(_ url: URL) async throws -> String? {
    let asset = AVURLAsset(url: url)
    let metadata = try await asset.loadMetadata(for: .quickTimeMetadata)
    for item in metadata where item.identifier == .quickTimeMetadataContentIdentifier {
      if let value = try await item.load(.stringValue), !value.isEmpty { return value.uppercased() }
    }
    return nil
  }
  // PhotoKit validates both resources without reading or modifying the user's library.
  static func isNativeLivePhoto(photo: URL, video: URL) async -> Bool {
    await withCheckedContinuation { continuation in
      PHLivePhoto.request(
        withResourceFileURLs: [photo, video], placeholderImage: nil,
        targetSize: CGSize(width: 64, height: 64), contentMode: .aspectFit
      ) { result, info in
        if (info[PHLivePhotoInfoIsDegradedKey] as? Bool) == true { return }
        continuation.resume(returning: result != nil)
      }
    }
  }
  private static func validatedID(photo: URL, video: URL, expected: String? = nil) async throws -> String {
    guard let id = photoID(photo), expected == nil || id == expected?.uppercased(),
      try await movieID(video) == id, await isNativeLivePhoto(photo: photo, video: video)
    else { throw ArchiveFailure("关联标识缺失、不一致或未通过 PhotoKit 验证") }
    return id
  }
  static func classify(_ url: URL) -> String {
    if url.pathExtension.lowercased() == ArchiveIO.livpExtension { return "LIVP" }
    if ArchiveIO.readableExtensions.contains(url.pathExtension.lowercased()) { return "存档" }
    let type = UTType(filenameExtension: url.pathExtension)
    if type?.conforms(to: .image) == true { return "照片" }
    if type?.conforms(to: .movie) == true { return "视频" }
    return "其他文件"
  }
  static func scan(_ root: URL, includeChildren: Bool = false,
    progress: @escaping @Sendable (String) -> Void = { _ in })
    async throws -> ScanResult
  {
    var warnings: [String] = []
    var files: [URL] = []
    var ignoredCount = 0
    // Foundation hides AppleDouble-style names even without skipsHiddenFiles.
    // POSIX directory enumeration lets us keep ordinary user files named ._*.
    guard let rootHandle = opendir(root.path) else { throw ArchiveFailure("无法读取所选文件夹") }
    closedir(rootHandle)
    var pending = [root]
    while let directory = pending.popLast() {
      try Task.checkCancellation()
      guard let handle = opendir(directory.path) else {
        warnings.append("无法读取 \(directory.path) — \(String(cString:strerror(errno)))")
        continue
      }
      defer { closedir(handle) }
      while let entry = readdir(handle) {
        let name = withUnsafePointer(to: &entry.pointee.d_name) {
          $0.withMemoryRebound(to: CChar.self, capacity: Int(MAXNAMLEN) + 1) { String(cString: $0) }
        }
        if name == "." || name == ".." { continue }
        try Task.checkCancellation()
        let url = directory.appendingPathComponent(name)
        do {
          let values = try url.resourceValues(forKeys: [
            .isRegularFileKey, .isSymbolicLinkKey, .isDirectoryKey,
          ])
          if values.isSymbolicLink == true {
            warnings.append("未跟随符号链接，源文件仍保留 \(url.path)")
            continue
          }
          if isSystemArtifact(url, isDirectory: values.isDirectory == true) {
            ignoredCount += 1
            continue
          }
          if values.isDirectory == true {
            if includeChildren && directory == root { pending.append(url) }
          } else if values.isRegularFile == true {
            files.append(url)
          }
        } catch { warnings.append("无法读取 \(url.path) — \(error.localizedDescription)") }
      }
    }
    files.sort { $0.path.localizedStandardCompare($1.path) == .orderedAscending }
    struct PairKey: Hashable {
      let directory: String
      let id: String
    }
    var photos: [PairKey: [URL]] = [:]
    var videos: [PairKey: [URL]] = [:]
    var identifiers: [URL: String] = [:]
    var kinds: [URL: String] = [:]
    var notes: [URL: String] = [:]
    for (index, url) in files.enumerated() {
      try Task.checkCancellation()
      progress("检查 \(index+1)/\(files.count)  \(url.lastPathComponent)")
      let kind = classify(url)
      kinds[url] = kind
      if kind == "照片", let id = photoID(url) {
        photos[PairKey(directory: url.deletingLastPathComponent().path, id: id), default: []].append(url)
        identifiers[url] = id
      }
      if kind == "视频" {
        do {
          if let id = try await movieID(url) {
            videos[PairKey(directory: url.deletingLastPathComponent().path, id: id), default: []].append(url)
            identifiers[url] = id
          }
        } catch {
          notes[url] = "媒体元数据无法读取，按独立文件保留"
          warnings.append("\(url.lastPathComponent) — \(error.localizedDescription)")
        }
      }
      if kind == "LIVP" {
        let temp = fm.temporaryDirectory.appendingPathComponent("livp-scan-\(UUID().uuidString)")
        defer { try? fm.removeItem(at: temp) }
        do {
          let pair = try ArchiveIO.extractPair(url, into: temp)
          identifiers[url] = try await validatedID(photo: pair.photo, video: pair.video)
          notes[url] = "已通过 PhotoKit 验证，可归档或直接还原"
        } catch {
          try Task.checkCancellation()
          kinds[url] = "其他文件"
          notes[url] = "LIVP 原样保留：\(error.localizedDescription)"
          warnings.append("\(url.lastPathComponent) — \(error.localizedDescription)")
        }
      }
      if kind == "存档" {
        do { _ = try ArchiveIO.manifest(url) } catch {
          kinds[url] = "其他文件"
          notes[url] = "存档校验未通过，打包时原样保留"
          warnings.append("\(url.lastPathComponent) — \(error.localizedDescription)")
        }
      }
    }
    var consumed = Set<URL>()
    var items: [MediaItem] = []
    let keys = Set(photos.keys).union(videos.keys).sorted {
      ($0.directory, $0.id) < ($1.directory, $1.id)
    }
    for key in keys {
      let id = key.id
      let p = photos[key] ?? []
      let v = videos[key] ?? []
      var validated = false
      if p.count == 1 && v.count == 1 {
        validated = await isNativeLivePhoto(photo: p[0], video: v[0])
      }
      if validated {
        consumed.insert(p[0])
        consumed.insert(v[0])
        items.append(
          MediaItem(
            name: p[0].deletingPathExtension().lastPathComponent, kind: "实况照片",
            files: [p[0], v[0]], contentIdentifier: id, note: "内部标识一致，通过 PhotoKit 验证"))
      } else {
        let reason =
          p.count > 1 || v.count > 1
          ? "同一标识存在多个候选，保留所有原件，未自动合并"
          : p.count == 1 && v.count == 1 ? "标识相同，但 PhotoKit 无法验证为实况照片，按独立文件保留" : "配套资源缺失，按独立文件保留"
        for url in p + v { notes[url] = reason }
        warnings.append("\(id) — \(reason)（照片 \(p.count)，视频 \(v.count)）")
      }
    }
    for url in files where !consumed.contains(url) {
      items.append(
        MediaItem(
          name: url.lastPathComponent, kind: kinds[url] ?? "其他文件", files: [url],
          contentIdentifier: identifiers[url], note: notes[url] ?? "原样保留"))
    }
    items.sort { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
    if ignoredCount > 0 { warnings.append("已忽略 \(ignoredCount) 个系统辅助文件或目录，源文件未删除。其他隐藏文件照常保留。") }
    return ScanResult(
      root: root, items: items, warnings: warnings, fileCount: files.count,
      ignoredCount: ignoredCount)
  }
  static func poster(_ photo: URL, destination: URL) throws {
    guard let source = CGImageSourceCreateWithURL(photo as CFURL, nil),
      let image = CGImageSourceCreateThumbnailAtIndex(
        source, 0,
        [
          kCGImageSourceCreateThumbnailFromImageAlways: true,
          kCGImageSourceThumbnailMaxPixelSize: 2048,
          kCGImageSourceCreateThumbnailWithTransform: true,
        ] as CFDictionary),
      let output = CGImageDestinationCreateWithURL(
        destination as CFURL, UTType.jpeg.identifier as CFString, 1, nil)
    else { throw ArchiveFailure("无法生成静态预览") }
    CGImageDestinationAddImage(
      output, image, [kCGImageDestinationLossyCompressionQuality: 0.9] as CFDictionary)
    guard CGImageDestinationFinalize(output) else { throw ArchiveFailure("写入预览失败") }
  }
  static func pack(_ item: MediaItem, root: URL, destination: URL) async throws {
    guard item.kind == "实况照片", let identifier = item.contentIdentifier, item.files.count == 2 else {
      throw ArchiveFailure("缺少可靠的实况配对")
    }
    _ = try await validatedID(photo: item.files[0], video: item.files[1], expected: identifier)
    let temp = fm.temporaryDirectory.appendingPathComponent("lpa-pack-\(UUID().uuidString)")
    try fm.createDirectory(at: temp, withIntermediateDirectories: true)
    defer { try? fm.removeItem(at: temp) }
    var records: [ResourceRecord] = []
    var files: [(String, URL)] = []
    for (index, url) in item.files.enumerated() {
      let role = index == 0 ? "photo" : "video"
      let entry = "originals/\(role).\(url.pathExtension)"
      let (size, _, sha) = try ArchiveIO.digest(url)
      records.append(
        ResourceRecord(
          role: role, entry: entry, originalName: url.lastPathComponent,
          originalRelativePath: relative(url, root: root), byteCount: size, sha256: sha))
      files.append((entry, url))
    }
    let manifest = ArchiveManifest(contentIdentifier: identifier, resources: records)
    let encoder = JSONEncoder()
    encoder.outputFormatting = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
    let manifestURL = temp.appendingPathComponent("manifest.json")
    try encoder.encode(manifest).write(to: manifestURL)
    let posterURL = temp.appendingPathComponent("poster.jpg")
    try poster(item.files[0], destination: posterURL)
    files += [("manifest.json", manifestURL), (manifest.posterEntry, posterURL)]
    try ArchiveIO.create(files: files, destination: destination)
    // Verify streamed data and source hashes before reporting this archive as complete.
    let verified = temp.appendingPathComponent("verified")
    do { _ = try ArchiveIO.unpack(destination, into: verified) } catch {
      try? fm.removeItem(at: destination)
      throw error
    }
  }
  static func relative(_ url: URL, root: URL) -> String {
    let prefix = root.standardizedFileURL.path + "/"
    let path = url.standardizedFileURL.path
    return path.hasPrefix(prefix) ? String(path.dropFirst(prefix.count)) : url.lastPathComponent
  }
  static func unique(_ desired: URL, reserved: inout Set<String>) -> URL {
    var url = desired
    var number = 2
    while reserved.contains(url.standardizedFileURL.path.lowercased())
      || fm.fileExists(atPath: url.path)
    {
      let ext = desired.pathExtension
      url = desired.deletingLastPathComponent().appendingPathComponent(
        desired.deletingPathExtension().lastPathComponent + " (\(number))"
          + (ext.isEmpty ? "" : ".\(ext)"))
      number += 1
    }
    reserved.insert(url.standardizedFileURL.path.lowercased())
    return url
  }
  static func verifiedCopy(_ source: URL, to destination: URL) throws {
    try fm.copyItem(at: source, to: destination)
    do {
      guard try ArchiveIO.digest(source).2 == ArchiveIO.digest(destination).2 else {
        throw ArchiveFailure("复制后校验不一致")
      }
    } catch {
      try? fm.removeItem(at: destination)
      throw error
    }
  }
  static func run(
    _ scan: ScanResult, parent: URL, reverse: Bool, layout: ExportLayout,
    reportsDirectory: URL? = nil, progress: @escaping @Sendable (String) -> Void = { _ in }
  ) async throws -> OperationResult {
    let date = ISO8601DateFormatter().string(from: Date())
    let output = parent.standardizedFileURL.resolvingSymlinksInPath()
    let input = scan.root.standardizedFileURL.resolvingSymlinksInPath()
    guard output.path != input.path, !input.path.hasPrefix(output.path + "/"),
      !output.path.hasPrefix(input.path + "/")
    else {
      throw ArchiveFailure("请选择与源文件夹分开的输出目录，避免将源文件或已有输出重复处理。源文件未修改。")
    }
    let mediaRoot = (reverse && layout == .camera ? cameraDirectory(output) : output)
      .resolvingSymlinksInPath().standardizedFileURL
    // Check the resolved camera location too, before creating anything.
    guard mediaRoot.path != input.path, !input.path.hasPrefix(mediaRoot.path + "/"),
      !mediaRoot.path.hasPrefix(input.path + "/")
    else {
      throw ArchiveFailure("相机输出目录与源文件夹重叠，请选择另一目录。")
    }
    try fm.createDirectory(at: mediaRoot, withIntermediateDirectories: true)
    var reserved = Set<String>()
    for directory in Set([output, mediaRoot, output.appendingPathComponent("Preserved")]) {
      for url in (try? fm.contentsOfDirectory(at: directory, includingPropertiesForKeys: nil)) ?? []
      { reserved.insert(url.standardizedFileURL.path.lowercased()) }
    }
    var report = OperationReport(
      startedAt: date, mode: reverse ? "restore" : "pack", inputRoot: scan.root.path,
      outputRoot: output.path, warnings: scan.warnings, entries: [], cancelled: false)
    if reverse && layout == .camera {
      report.warnings.append(
        "媒体直接写入 \(mediaRoot.path)。非媒体文件保留在所选目录的 Preserved 文件夹。用户已报告 iPhone 导回成功，其他设备和主要照片编辑能力仍需分别验证。"
      )
    }
    var cameraIndex = 1
    var cameraStems = Set(
      ((try? fm.contentsOfDirectory(at: mediaRoot, includingPropertiesForKeys: nil)) ?? []).map {
        $0.deletingPathExtension().lastPathComponent.uppercased()
      })
    func cameraURL(_ ext: String, index: Int) -> URL {
      let suffix = ext.lowercased() == "jpeg" ? "JPG" : ext.uppercased()
      return mediaRoot.appendingPathComponent(String(format: "IMG_%04d", index) + "." + suffix)
    }
    func nextCameraIndex() throws -> Int {
      while cameraIndex <= 9999 {
        let index = cameraIndex
        cameraIndex += 1
        if cameraStems.insert(String(format: "IMG_%04d", index)).inserted { return index }
      }
      throw ArchiveFailure("相机目录 IMG_0001 至 IMG_9999 编号已用完，请选择另一个相机目录或平铺导出")
    }
    // Reports live on this Mac, separate from the exported media and removable drives.
    let logRoot =
      reportsDirectory
      ?? fm.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent(
        "LivePhotoArchive/Reports")
    let reportURL = logRoot.appendingPathComponent(
      date.replacingOccurrences(of: ":", with: "-") + "-" + UUID().uuidString + ".json")
    var savedReportURL: URL?
    var logFailed = false
    func saveReport() {
      guard !logFailed else { return }
      do {
        try fm.createDirectory(at: logRoot, withIntermediateDirectories: true)
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
        try encoder.encode(report).write(to: reportURL, options: .atomic)
        savedReportURL = reportURL
      } catch {
        logFailed = true
        report.warnings.append("本机操作记录保存失败，媒体处理仍继续 — \(error.localizedDescription)")
      }
    }
    for (index, item) in scan.items.enumerated() {
      if Task.isCancelled {
        report.cancelled = true
        break
      }
      progress("\(reverse ? "还原" : "转换") \(index+1)/\(scan.items.count)  \(item.name)")
      var created: [URL] = []
      let action: String
      do {
        let temp = fm.temporaryDirectory.appendingPathComponent("lpa-media-\(UUID().uuidString)")
        defer {
          if item.kind == "LIVP" || (reverse && item.kind == "存档") { try? fm.removeItem(at: temp) }
        }
        if !reverse && (item.kind == "实况照片" || item.kind == "LIVP") {
          action = "packed"
          var source = item
          let livp = item.kind == "LIVP"
          if livp {
            let pair = try ArchiveIO.extractPair(item.files[0], into: temp)
            source.kind = "实况照片"
            source.files = [pair.photo, pair.video]
            source.name = item.files[0].deletingPathExtension().lastPathComponent
          }
          let destination = unique(
            output.appendingPathComponent(source.name).appendingPathExtension(
              ArchiveIO.extensionName), reserved: &reserved)
          try await pack(source, root: livp ? temp : scan.root, destination: destination)
          created.append(destination)
        } else if reverse && (item.kind == "存档" || item.kind == "LIVP") {
          action = "restored"
          let pair = try ArchiveIO.extractPair(item.files[0], into: temp)
          _ = try await validatedID(photo: pair.photo, video: pair.video,
            expected: pair.identifier ?? item.contentIdentifier)
          let resources = [(pair.photo, pair.photoName), (pair.video, pair.videoName)]
          let pairIndex = layout == .camera ? try nextCameraIndex() : 0
          // Allocate a common base in flat mode to assist importers that also use names.
          var base = (pair.photoName as NSString).deletingPathExtension
          // Some cloud exports name both entries after the still, e.g. IMG.JPG.jpeg + IMG.JPG.mov.
          if base == (pair.videoName as NSString).deletingPathExtension,
            ["heic", "heif", "jpg", "jpeg"].contains((base as NSString).pathExtension.lowercased()) {
            base = (base as NSString).deletingPathExtension
          }
          if layout == .flat {
            let originalBase = base
            var suffix = 2
            while resources.contains(where: { _, name in
              let candidate = mediaRoot.appendingPathComponent(base).appendingPathExtension(
                (name as NSString).pathExtension)
              return reserved.contains(candidate.standardizedFileURL.path.lowercased())
                || fm.fileExists(atPath: candidate.path)
            }) {
              base = originalBase + " (\(suffix))"
              suffix += 1
            }
          }
          for (source, name) in resources {
            let ext = (name as NSString).pathExtension
            let target =
              layout == .camera
              ? cameraURL(ext, index: pairIndex)
              : mediaRoot.appendingPathComponent(base).appendingPathExtension(ext)
            reserved.insert(target.standardizedFileURL.path.lowercased())
            try verifiedCopy(source, to: target)
            created.append(target)
          }
        } else {
          action = "copied"
          // Include every unmatched file and sidecar, including unknown types.
          let pairIndex =
            reverse && layout == .camera && item.kind == "实况照片" ? try nextCameraIndex() : nil
          for source in item.files {
            let destination: URL
            if reverse && layout == .camera {
              let kind = classify(source)
              if kind == "照片" || kind == "视频" {
                let number: Int
                if let pairIndex { number = pairIndex } else { number = try nextCameraIndex() }
                destination = cameraURL(source.pathExtension, index: number)
              } else {
                let preserved = output.appendingPathComponent("Preserved")
                try fm.createDirectory(at: preserved, withIntermediateDirectories: true)
                destination = unique(
                  preserved.appendingPathComponent(source.lastPathComponent), reserved: &reserved)
              }
            } else {
              destination = unique(
                mediaRoot.appendingPathComponent(source.lastPathComponent), reserved: &reserved)
            }
            try verifiedCopy(source, to: destination)
            created.append(destination)
          }
        }
        report.entries.append(
          .init(
            sources: item.files.map { relative($0, root: scan.root) },
            outputs: created.map { relative($0, root: output) },
            action: action, error: nil))
      } catch {
        for url in created { try? fm.removeItem(at: url) }
        report.entries.append(
          .init(
            sources: item.files.map { relative($0, root: scan.root) }, outputs: [],
            action: "failed", error: error.localizedDescription))
      }
      saveReport()
    }
    saveReport()
    return OperationResult(outputURL: output, report: report, reportURL: savedReportURL)
  }
}
