import AVKit
import AppKit
import Quartz

final class PreviewViewController: NSViewController, QLPreviewingController {
  private let content = PlaybackCanvas(frame: NSRect(x: 0, y: 0, width: 600, height: 720))
  private var photo: NSImage?
  private var player: AVPlayer?
  private var temporary: URL?

  override func loadView() {
    view = content
  }
  func preparePreviewOfFile(at url: URL) async throws {
    cleanup()
    let directory = FileManager.default.temporaryDirectory.appendingPathComponent(
      "lpa-ql-\(UUID().uuidString)")
    temporary = directory
    do {
      let manifest = try await Task.detached { try ArchiveIO.unpack(url, into: directory) }.value
      guard temporary == directory, !Task.isCancelled else { throw CancellationError() }
      guard let still = manifest.resources.first(where: { $0.role == "photo" }),
        let movie = manifest.resources.first(where: { $0.role == "video" })
      else { throw ArchiveFailure("缺少媒体资源") }
      photo = NSImage(contentsOf: directory.appendingPathComponent(still.entry))
      if photo == nil { photo = NSImage(data: try ArchiveIO.poster(url)) }
      guard let photo, photo.size.width > 0, photo.size.height > 0 else {
        throw ArchiveFailure("无法读取照片")
      }
      let ratio = min(960 / photo.size.width, 680 / photo.size.height)
      preferredContentSize = NSSize(
        width: max(280, round(photo.size.width * ratio)),
        height: round(photo.size.height * ratio))
      player = AVPlayer(url: directory.appendingPathComponent(movie.entry))
      content.configure(image: photo, player: player)
    } catch {
      if temporary == directory {
        cleanup()
      } else {
        try? FileManager.default.removeItem(at: directory)
      }
      throw error
    }
  }
  override func viewDidDisappear() {
    super.viewDidDisappear()
    cleanup()
  }
  private func cleanup() {
    content.clear()
    player = nil
    photo = nil
    if let temporary { try? FileManager.default.removeItem(at: temporary) }
    temporary = nil
  }
}
