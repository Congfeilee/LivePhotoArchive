import AppKit
import QuickLookThumbnailing

final class ThumbnailProvider: QLThumbnailProvider {
  override func provideThumbnail(
    for request: QLFileThumbnailRequest, _ handler: @escaping (QLThumbnailReply?, Error?) -> Void
  ) {
    do {
      guard let image = NSImage(data: try ArchiveIO.poster(request.fileURL)) else {
        throw ArchiveFailure("静态预览无法解码")
      }
      let maxSize = request.maximumSize
      let scale = min(maxSize.width / image.size.width, maxSize.height / image.size.height)
      let size = NSSize(
        width: max(1, image.size.width * scale), height: max(1, image.size.height * scale))
      let reply = QLThumbnailReply(
        contextSize: size,
        currentContextDrawing: {
          image.draw(
            in: NSRect(origin: .zero, size: size), from: .zero, operation: .sourceOver, fraction: 1)
          return true
        })
      handler(reply, nil)
    } catch { handler(nil, error) }
  }
}
