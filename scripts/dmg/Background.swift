import AppKit

let version = CommandLine.arguments[1]
let canvas = NSSize(width: 700, height: 436)
func rgb(_ hex: Int) -> NSColor {
  NSColor(srgbRed: CGFloat(hex >> 16) / 255, green: CGFloat((hex >> 8) & 255) / 255,
          blue: CGFloat(hex & 255) / 255, alpha: 1)
}
let ink = rgb(0x122F4A), blue = rgb(0x1678C6), steel = rgb(0x405F7C)
func text(_ value: String, top: CGFloat, size: CGFloat, _ color: NSColor, _ weight: NSFont.Weight) {
  let style = NSMutableParagraphStyle()
  style.alignment = .center
  let attributes: [NSAttributedString.Key: Any] = [
    .font: NSFont.systemFont(ofSize: size, weight: weight), .foregroundColor: color, .paragraphStyle: style
  ]
  (value as NSString).draw(in: NSRect(x: 0, y: canvas.height - top - 1.7 * size, width: canvas.width,
                                      height: 1.7 * size), withAttributes: attributes)
}
// Draw both pixel densities explicitly, including on a headless release runner.
for scale in [1, 2] {
  let bitmap = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(canvas.width) * scale,
    pixelsHigh: Int(canvas.height) * scale, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true,
    isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
  bitmap.size = canvas
  NSGraphicsContext.saveGraphicsState()
  NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: bitmap)
  NSGradient(starting: rgb(0xF4FAFF), ending: rgb(0xDBEEFA))!.draw(in: NSRect(origin: .zero, size: canvas), angle: -80)
  text("LivePhotoArchive", top: 28, size: 31, ink, .bold)
  text("将左侧应用拖到右侧的「应用程序」文件夹", top: 78, size: 16, steel, .medium)
  let arrow = NSBezierPath()
  arrow.lineWidth = 5
  arrow.lineCapStyle = .round
  arrow.lineJoinStyle = .round
  arrow.move(to: NSPoint(x: 306, y: 240))
  arrow.line(to: NSPoint(x: 394, y: 240))
  arrow.move(to: NSPoint(x: 378, y: 256))
  arrow.line(to: NSPoint(x: 394, y: 240))
  arrow.line(to: NSPoint(x: 378, y: 224))
  blue.setStroke()
  arrow.stroke()
  text("推出磁盘镜像，然后从「应用程序」打开一次，启用 .livepa 预览", top: 307, size: 15, ink, .medium)
  text("若仅提示无法验证开发者，请先核对来源，再到「隐私与安全性」选择「仍要打开」", top: 338, size: 13, steel, .regular)
  text("v\(version)    ·    Apple Silicon    ·    macOS 14+    ·    未经 Apple 公证", top: 374, size: 12, steel, .regular)
  NSGraphicsContext.restoreGraphicsState()
  let filename = scale == 1 ? "background.png" : "background@2x.png"
  try bitmap.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: filename))
}
