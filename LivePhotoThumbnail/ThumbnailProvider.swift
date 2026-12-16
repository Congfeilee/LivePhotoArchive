import AppKit
import ImageIO
import QuickLookThumbnailing

final class ThumbnailProvider: QLThumbnailProvider {
  override func provideThumbnail(
    for request: QLFileThumbnailRequest, _ handler: @escaping (QLThumbnailReply?, Error?) -> Void
  ) {
    do {
      // LIVP contains the full still, not a small pre-rendered cover.
      let maxSize = request.maximumSize
      let pixels = min(2048, max(maxSize.width, maxSize.height) * request.scale)
      let data = try ArchiveIO.poster(request.fileURL)
      guard let source = CGImageSourceCreateWithData(data as CFData, nil),
        let bitmap = CGImageSourceCreateThumbnailAtIndex(source, 0, [
          kCGImageSourceCreateThumbnailFromImageAlways: true,
          kCGImageSourceCreateThumbnailWithTransform: true,
          kCGImageSourceThumbnailMaxPixelSize: max(1, Int(pixels.rounded(.up))),
        ] as CFDictionary)
      else { throw ArchiveFailure("静态预览无法解码") }
      let image = NSImage(cgImage: bitmap, size: .zero)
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
