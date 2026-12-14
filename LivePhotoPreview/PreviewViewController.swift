import AVKit
import AppKit
import Quartz

@MainActor private final class QuickLookContent: NSView {
  let canvas = PlaybackCanvas(frame: .zero)
  let button = NSButton(title: "播放动态", target: nil, action: nil)

  override init(frame: NSRect) {
    super.init(frame: frame)
    appearance = NSAppearance(named: .darkAqua)
    wantsLayer = true
    layer?.backgroundColor = NSColor.black.cgColor
    button.bezelStyle = .rounded
    addSubview(canvas)
    addSubview(button)
  }
  required init?(coder: NSCoder) { fatalError("Use init(frame:)") }
  override func layout() {
    super.layout()
    let bar = min(bounds.height, 48)
    let width = min(bounds.width, 156)
    button.frame = NSRect(
      x: (bounds.width - width) / 2, y: (bar - 32) / 2, width: width, height: 32)
    canvas.frame = NSRect(x: 0, y: bar, width: bounds.width, height: bounds.height - bar)
  }
}

final class PreviewViewController: NSViewController, QLPreviewingController {
  private let content = QuickLookContent(frame: NSRect(x: 0, y: 0, width: 600, height: 720))
  private var photo: NSImage?
  private var player: AVPlayer?
  private var temporary: URL?
  private var playing = false

  override func loadView() {
    view = content
    content.button.target = self
    content.button.action = #selector(togglePlayback)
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
        height: round(photo.size.height * ratio) + 48)
      player = AVPlayer(url: directory.appendingPathComponent(movie.entry))
      playing = false
      refresh()
    } catch {
      if temporary == directory {
        cleanup()
      } else {
        try? FileManager.default.removeItem(at: directory)
      }
      throw error
    }
  }
  @objc private func togglePlayback() {
    playing.toggle()
    refresh()
  }
  private func refresh() {
    content.canvas.configure(image: photo, player: player, motion: playing)
    content.button.title = playing ? "显示静态照片" : "播放动态"
  }
  override func viewDidDisappear() {
    super.viewDidDisappear()
    cleanup()
  }
  private func cleanup() {
    content.canvas.clear()
    player = nil
    photo = nil
    if let temporary { try? FileManager.default.removeItem(at: temporary) }
    temporary = nil
  }
}
