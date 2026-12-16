import CryptoKit
import Foundation
import zlib

struct ArchiveFailure: LocalizedError {
  let message: String
  init(_ message: String) { self.message = message }
  var errorDescription: String? { message }
}

struct ResourceRecord: Codable {
  var role: String
  var entry: String
  var originalName: String
  var originalRelativePath: String
  var byteCount: UInt64
  var sha256: String
}
struct ArchiveManifest: Codable {
  var format = "LivePhotoArchive"
  var version = 1
  var contentIdentifier: String
  var resources: [ResourceRecord]
  var posterEntry = "preview/poster.jpg"
}
struct ZipEntry {
  var name: String
  var size: UInt32
  var crc: UInt32
  var offset: UInt32
  var method: UInt16 = 0
  var flags: UInt16 = 0
  var storedSize: UInt32 = 0
  var limit: UInt64 = 0
}

// A third-party container supplies media, never a trusted LivePA manifest.
struct ArchivePair {
  let photo: URL
  let video: URL
  let photoName: String
  let videoName: String
  let identifier: String?
}

// Version 1 uses standard ZIP, method 0 (stored). Originals are already compressed.
// Classic ZIP limits are checked explicitly. No system commands or external libraries.
enum ArchiveIO {
  static let extensionName = "livepa"
  static let livpExtension = "livp"
  static let readableExtensions: Set<String> = [extensionName, livpExtension]
  static let livpTypeIdentifier = "cn.local.livephotoarchive.livp"
  static let typeIdentifier = "cn.local.livephotoarchive.document"
  static let fm = FileManager.default
  static let crcTable: [UInt32] = (0..<256).map { index in
    var value = UInt32(index)
    for _ in 0..<8 { value = value & 1 == 1 ? 0xedb8_8320 ^ (value >> 1) : value >> 1 }
    return value
  }
  static func crcUpdate(_ value: UInt32, _ data: Data) -> UInt32 {
    var crc = value
    for byte in data { crc = crcTable[Int((crc ^ UInt32(byte)) & 255)] ^ (crc >> 8) }
    return crc
  }
  static func digest(_ url: URL) throws -> (UInt64, UInt32, String) {
    let file = try FileHandle(forReadingFrom: url)
    defer { try? file.close() }
    var count: UInt64 = 0
    var crc: UInt32 = 0xffff_ffff
    var sha = SHA256()
    while let data = try file.read(upToCount: 1024 * 1024), !data.isEmpty {
      count += UInt64(data.count)
      crc = crcUpdate(crc, data)
      sha.update(data: data)
    }
    return (count, crc ^ 0xffff_ffff, sha.finalize().map { String(format: "%02x", $0) }.joined())
  }
  static func safeEntry(_ name: String) -> Bool {
    !name.isEmpty && !name.hasPrefix("/") && !name.contains("\\") && !name.contains("\0")
      && name.split(separator: "/", omittingEmptySubsequences: false).allSatisfy {
        !$0.isEmpty && $0 != "." && $0 != ".." && !$0.contains(":")
      }
  }
  static func create(files: [(String, URL)], destination: URL) throws {
    guard !fm.fileExists(atPath: destination.path) else {
      throw ArchiveFailure("目标已存在，未覆盖 \(destination.lastPathComponent)")
    }
    let temporary = destination.deletingLastPathComponent().appendingPathComponent(
      ".\(UUID().uuidString).partial")
    fm.createFile(atPath: temporary.path, contents: nil)
    defer { try? fm.removeItem(at: temporary) }
    let output = try FileHandle(forWritingTo: temporary)
    defer { try? output.close() }
    var entries: [ZipEntry] = []
    var names = Set<String>()
    guard files.count < 65535 else { throw ArchiveFailure("资源数量超出 ZIP v1 上限") }
    for (name, url) in files {
      guard safeEntry(name), names.insert(name).inserted, name.utf8.count < 65535 else {
        throw ArchiveFailure("不安全或重复的包内路径")
      }
      let (size, crc, _) = try digest(url)
      let offset = try output.offset()
      guard size < UInt32.max, offset + size + UInt64(name.utf8.count) + 30 < UInt32.max else {
        throw ArchiveFailure("单文件包超过 4 GB，当前版本保留原文件并报告失败")
      }
      var header = Data()
      header.le32(0x0403_4b50)
      header.le16(20)
      header.le16(0x800)
      header.le16(0)
      header.le16(0)
      header.le16(0x21)
      header.le32(crc)
      header.le32(UInt32(size))
      header.le32(UInt32(size))
      header.le16(UInt16(name.utf8.count))
      header.le16(0)
      header.append(contentsOf: name.utf8)
      try output.write(contentsOf: header)
      let input = try FileHandle(forReadingFrom: url)
      do {
        while let data = try input.read(upToCount: 1024 * 1024), !data.isEmpty {
          try output.write(contentsOf: data)
        }
        try input.close()
      } catch {
        try? input.close()
        throw error
      }
      entries.append(ZipEntry(name: name, size: UInt32(size), crc: crc, offset: UInt32(offset)))
    }
    let centralStart = try output.offset()
    for entry in entries {
      var h = Data()
      h.le32(0x0201_4b50)
      h.le16(20)
      h.le16(20)
      h.le16(0x800)
      h.le16(0)
      h.le16(0)
      h.le16(0x21)
      h.le32(entry.crc)
      h.le32(entry.size)
      h.le32(entry.size)
      h.le16(UInt16(entry.name.utf8.count))
      h.le16(0)
      h.le16(0)
      h.le16(0)
      h.le16(0)
      h.le32(0)
      h.le32(entry.offset)
      h.append(contentsOf: entry.name.utf8)
      try output.write(contentsOf: h)
    }
    let centralEnd = try output.offset()
    guard centralEnd + 22 < UInt32.max else { throw ArchiveFailure("ZIP 目录超过 v1 上限") }
    var end = Data()
    end.le32(0x0605_4b50)
    end.le16(0)
    end.le16(0)
    end.le16(UInt16(entries.count))
    end.le16(UInt16(entries.count))
    end.le32(UInt32(centralEnd - centralStart))
    end.le32(UInt32(centralStart))
    end.le16(0)
    try output.write(contentsOf: end)
    try output.synchronize()
    try output.close()
    try fm.moveItem(at: temporary, to: destination)
  }
  private static func entries(_ input: FileHandle, livp: Bool = false) throws -> [ZipEntry] {
    let size = try input.seekToEnd()
    guard size >= 22 else { throw ArchiveFailure("文件不是完整的 ZIP 存档") }
    let length = min(size, 65557)
    try input.seek(toOffset: size - length)
    let tail = try input.readExactly(Int(length))
    var eocd: Int?
    for i in stride(from: tail.count - 22, through: 0, by: -1) {
      if tail.u32(i) == 0x0605_4b50 && i + 22 + Int(tail.u16(i + 20)) == tail.count {
        eocd = i
        break
      }
    }
    guard let e = eocd, tail.u16(e + 4) == 0, tail.u16(e + 6) == 0,
      tail.u16(e + 8) == tail.u16(e + 10), tail.u16(e + 10) < 65535
    else { throw ArchiveFailure("不支持分卷或 ZIP64 存档") }
    if livp && (tail.u16(e + 10) != 2 || size >= UInt32.max) {
      throw ArchiveFailure("LIVP 必须仅含一张照片和一个视频，且小于 4 GiB")
    }
    let centralSize = UInt64(tail.u32(e + 12))
    let centralOffset = UInt64(tail.u32(e + 16))
    guard centralOffset + centralSize == size - length + UInt64(e), centralSize <= 16 * 1024 * 1024
    else { throw ArchiveFailure("ZIP 目录异常") }
    try input.seek(toOffset: centralOffset)
    let data = try input.readExactly(Int(centralSize))
    var index = 0
    var result: [ZipEntry] = []
    var names = Set<String>()
    for _ in 0..<Int(tail.u16(e + 10)) {
      guard index + 46 <= data.count, data.u32(index) == 0x0201_4b50 else {
        throw ArchiveFailure("ZIP 目录损坏")
      }
      let nameCount = Int(data.u16(index + 28))
      let extra = Int(data.u16(index + 30))
      let comment = Int(data.u16(index + 32))
      let next = index + 46 + nameCount + extra + comment
      let method = data.u16(index + 10)
      let flags = data.u16(index + 8)
      let storedSize = data.u32(index + 20)
      let entrySize = data.u32(index + 24)
      let stored = method == 0 && storedSize == entrySize
      let deflated = livp && method == 8
      let attributes = data.u32(index + 38)
      guard next <= data.count, stored || deflated, data.u16(index + 34) == 0,
        data.u16(index + 6) < 45, attributes & 0x10 == 0,
        attributes >> 28 != 4, attributes >> 28 != 10,
        flags & ~(deflated ? 0x806 : 0x800) == 0,
        let name = String(
          data: data.subdata(in: index + 46..<index + 46 + nameCount), encoding: .utf8),
        safeEntry(name), names.insert(name.lowercased()).inserted
      else { throw ArchiveFailure("包含不安全路径、重复项或不支持的压缩方式") }
      let offset = data.u32(index + 42)
      guard UInt64(offset) + 30 + UInt64(nameCount) + UInt64(storedSize) <= centralOffset else {
        throw ArchiveFailure("ZIP 资源超出数据范围")
      }
      result.append(
        ZipEntry(name: name, size: entrySize, crc: data.u32(index + 16), offset: offset,
          method: method, flags: flags, storedSize: storedSize, limit: centralOffset))
      index = next
    }
    guard index == data.count else { throw ArchiveFailure("ZIP 目录长度不符") }
    result.sort { $0.offset < $1.offset }
    for i in result.indices.dropFirst() {
      result[i - 1].limit = UInt64(result[i].offset)
    }
    return result
  }
  private static func content(
    _ input: FileHandle, entry: ZipEntry, maximum: Int? = nil, destination: URL? = nil
  ) throws -> Data {
    if let maximum, UInt64(entry.size) > UInt64(maximum) { throw ArchiveFailure("预览资源过大") }
    try input.seek(toOffset: UInt64(entry.offset))
    let h = try input.readExactly(30)
    guard h.u32(0) == 0x0403_4b50, h.u16(4) < 45, h.u16(8) == entry.method, h.u16(6) == entry.flags,
      h.u32(14) == entry.crc, h.u32(18) == entry.storedSize, h.u32(22) == entry.size
    else { throw ArchiveFailure("ZIP 本地资源头不一致") }
    let name = try input.readExactly(Int(h.u16(26)))
    guard String(data: name, encoding: .utf8) == entry.name else {
      throw ArchiveFailure("ZIP 资源名称不一致")
    }
    let position = try input.offset()
    let start = position + UInt64(h.u16(28))
    guard start + UInt64(entry.storedSize) <= entry.limit else {
      throw ArchiveFailure("ZIP 资源重叠或越界")
    }
    try input.seek(toOffset: start)
    var output: FileHandle?
    if let destination {
      try fm.createDirectory(
        at: destination.deletingLastPathComponent(), withIntermediateDirectories: true)
      guard !fm.fileExists(atPath: destination.path),
        fm.createFile(atPath: destination.path, contents: nil) else {
        throw ArchiveFailure("无法写入解包文件")
      }
      output = try FileHandle(forWritingTo: destination)
    }
    defer { try? output?.close() }
    var remaining = Int(entry.size)
    var result = Data()
    var crc: UInt32 = 0xffff_ffff
    func consume(_ data: Data) throws {
      guard data.count <= remaining else { throw ArchiveFailure("解压数据超过声明大小") }
      crc = crcUpdate(crc, data)
      if let output { try output.write(contentsOf: data) } else { result.append(data) }
      remaining -= data.count
    }
    if entry.method == 8 {
      try inflateEntry(input, length: Int(entry.storedSize), consume: consume)
    } else {
      while remaining > 0 {
        try Task.checkCancellation()
        try consume(input.readExactly(min(remaining, 1024 * 1024)))
      }
    }
    guard remaining == 0, crc ^ 0xffff_ffff == entry.crc else { throw ArchiveFailure("ZIP 校验失败 \(entry.name)") }
    return result
  }
  // ZIP method 8 is raw DEFLATE. Bound both input and decoded output; never
  // allocate the declared movie size or accept a truncated/trailing stream.
  private static func inflateEntry(
    _ input: FileHandle, length: Int, consume: (Data) throws -> Void
  ) throws {
    var stream = z_stream()
    let failure = ArchiveFailure("LIVP 压缩数据无效")
    guard inflateInit2_(&stream, -MAX_WBITS, ZLIB_VERSION, Int32(MemoryLayout<z_stream>.size)) == Z_OK
    else { throw failure }
    defer { inflateEnd(&stream) }
    let chunk = 64 * 1024
    var buffer = [UInt8](repeating: 0, count: chunk)
    var left = length
    var status = Z_OK
    while status != Z_STREAM_END {
      let bytes = try input.readExactly(min(left, chunk))
      left -= bytes.count
      try bytes.withUnsafeBytes { source in
        stream.next_in = UnsafeMutablePointer(mutating: source.bindMemory(to: UInt8.self).baseAddress)
        stream.avail_in = UInt32(bytes.count)
        repeat {
          try Task.checkCancellation()
          let before = stream.avail_in
          try buffer.withUnsafeMutableBufferPointer { output in
            stream.next_out = output.baseAddress
            stream.avail_out = UInt32(chunk)
            status = inflate(&stream, Z_NO_FLUSH)
            guard status == Z_OK || status == Z_STREAM_END else { throw failure }
            let count = chunk - Int(stream.avail_out)
            guard count > 0 || before != stream.avail_in || status == Z_STREAM_END else { throw failure }
            if count > 0 { try consume(Data(bytes: output.baseAddress!, count: count)) }
          }
        } while status != Z_STREAM_END && stream.avail_in > 0
      }
    }
    guard left == 0 && stream.avail_in == 0 else { throw failure }
  }

  private static func livpEntries(_ input: FileHandle) throws -> (photo: ZipEntry, video: ZipEntry) {
    // The optional ZIP comment can be absent or stale. Use the actual directory.
    let items = try entries(input, livp: true)
    func ext(_ item: ZipEntry) -> String { (item.name as NSString).pathExtension.lowercased() }
    guard items.allSatisfy({
      !$0.name.contains("/") && !$0.name.hasPrefix(".") && $0.name.utf8.count <= 255
        && $0.size > 0 && $0.storedSize > 0
    }),
      let photo = items.first(where: { ["heic", "heif", "jpg", "jpeg"].contains(ext($0)) }),
      let video = items.first(where: { ["mov", "mp4"].contains(ext($0)) }),
      photo.size <= 64 * 1024 * 1024, video.size <= 512 * 1024 * 1024,
      photo.storedSize <= 65 * 1024 * 1024, video.storedSize <= 513 * 1024 * 1024
    else { throw ArchiveFailure("LIVP 资源格式、路径或大小不受支持") }
    return (photo, video)
  }

  static func manifest(_ url: URL) throws -> ArchiveManifest {
    let input = try FileHandle(forReadingFrom: url)
    defer { try? input.close() }
    return try manifest(url, input: input, entries: entries(input))
  }
  private static func manifest(_ url: URL, input: FileHandle, entries: [ZipEntry]) throws -> ArchiveManifest {
    guard url.pathExtension.lowercased() == extensionName,
      let item = entries.first(where: { $0.name == "manifest.json" })
    else { throw ArchiveFailure("不是有效的 .livepa 归档") }
    let manifest = try JSONDecoder().decode(
      ArchiveManifest.self, from: content(input, entry: item, maximum: 1024 * 1024))
    try validate(manifest, entries: entries)
    return manifest
  }
  static func validate(_ manifest: ArchiveManifest, entries: [ZipEntry]) throws {
    guard manifest.format == "LivePhotoArchive", manifest.version == 1,
      !manifest.contentIdentifier.isEmpty,
      manifest.resources.count == 2,
      Set(manifest.resources.map(\.role)) == Set(["photo", "video"]),
      Set(manifest.resources.map(\.entry)).count == 2,
      manifest.resources.allSatisfy({ resource in
        safeEntry(resource.entry) && safeEntry(resource.originalName)
          && !resource.originalName.contains("/") && resource.sha256.count == 64
          && entries.contains(where: {
            $0.name == resource.entry && UInt64($0.size) == resource.byteCount
          })
      }), safeEntry(manifest.posterEntry),
      entries.contains(where: { $0.name == manifest.posterEntry })
    else { throw ArchiveFailure("存档版本或资源清单无效") }
    let allowed = Set(manifest.resources.map(\.entry) + [manifest.posterEntry, "manifest.json"])
    guard Set(entries.map(\.name)) == allowed else {
      throw ArchiveFailure("存在未登记资源，为防止丢失，本版本拒绝解包此文件")
    }
  }
  static func poster(_ url: URL) throws -> Data {
    let input = try FileHandle(forReadingFrom: url)
    defer { try? input.close() }
    if url.pathExtension.lowercased() == livpExtension {
      return try content(input, entry: livpEntries(input).photo, maximum: 64 * 1024 * 1024)
    }
    let items = try entries(input)
    let manifest = try manifest(url, input: input, entries: items)
    guard let entry = items.first(where: { $0.name == manifest.posterEntry }) else {
      throw ArchiveFailure("缺少封面")
    }
    return try content(input, entry: entry, maximum: 16 * 1024 * 1024)
  }
  static func extractPair(_ url: URL, into directory: URL) throws -> ArchivePair {
    if url.pathExtension.lowercased() == livpExtension {
      let input = try FileHandle(forReadingFrom: url)
      defer { try? input.close() }
      let (photo, video) = try livpEntries(input)
      let still = directory.appendingPathComponent(photo.name)
      let movie = directory.appendingPathComponent(video.name)
      _ = try content(input, entry: photo, destination: still)
      _ = try content(input, entry: video, destination: movie)
      return ArchivePair(photo: still, video: movie, photoName: photo.name, videoName: video.name,
        identifier: nil)
    }
    let manifest = try unpack(url, into: directory)
    guard let photo = manifest.resources.first(where: { $0.role == "photo" }),
      let video = manifest.resources.first(where: { $0.role == "video" })
    else { throw ArchiveFailure("缺少照片或视频") }
    return ArchivePair(photo: directory.appendingPathComponent(photo.entry),
      video: directory.appendingPathComponent(video.entry), photoName: photo.originalName,
      videoName: video.originalName, identifier: manifest.contentIdentifier.uppercased())
  }
  static func unpack(_ url: URL, into directory: URL) throws -> ArchiveManifest {
    let input = try FileHandle(forReadingFrom: url)
    defer { try? input.close() }
    let items = try entries(input)
    let manifest = try manifest(url, input: input, entries: items)
    try fm.createDirectory(at: directory, withIntermediateDirectories: true)
    for entry in items {
      _ = try content(
        input, entry: entry, destination: directory.appendingPathComponent(entry.name))
    }
    for resource in manifest.resources {
      guard try digest(directory.appendingPathComponent(resource.entry)).2 == resource.sha256 else {
        throw ArchiveFailure("原始文件 SHA-256 校验失败")
      }
    }
    return manifest
  }
}
extension Data {
  mutating func le16(_ value: UInt16) {
    append(UInt8(value & 255))
    append(UInt8((value >> 8) & 255))
  }
  mutating func le32(_ value: UInt32) {
    le16(UInt16(value & 65535))
    le16(UInt16(value >> 16))
  }
  func u16(_ offset: Int) -> UInt16 { UInt16(self[offset]) | UInt16(self[offset + 1]) << 8 }
  func u32(_ offset: Int) -> UInt32 { UInt32(u16(offset)) | UInt32(u16(offset + 2)) << 16 }
}
extension FileHandle {
  func readExactly(_ count: Int) throws -> Data {
    var data = Data()
    while data.count < count {
      guard let part = try read(upToCount: count - data.count), !part.isEmpty else {
        throw ArchiveFailure("文件提前结束")
      }
      data.append(part)
    }
    return data
  }
}
