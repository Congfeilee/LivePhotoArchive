import AppKit

let version = CommandLine.arguments[1]
let canvas = NSSize(width: 700, height: 510)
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
  text("安装实况照片归档", top: 24, size: 29, ink, .bold)
  text("将左侧图标拖到「应用程序」中", top: 72, size: 16, steel, .medium)
  let arrow = NSBezierPath()
  arrow.lineWidth = 5
  arrow.lineCapStyle = .round
  arrow.lineJoinStyle = .round
  arrow.move(to: NSPoint(x: 306, y: 314))
  arrow.line(to: NSPoint(x: 394, y: 314))
  arrow.move(to: NSPoint(x: 378, y: 330))
  arrow.line(to: NSPoint(x: 394, y: 314))
  arrow.line(to: NSPoint(x: 378, y: 298))
  blue.setStroke()
  arrow.stroke()
  let card = NSBezierPath(roundedRect: NSRect(x: 30, y: 55, width: 640, height: 155),
                          xRadius: 17, yRadius: 17)
  NSColor.white.withAlphaComponent(0.74).setFill()
  card.fill()
  func line(_ value: String, x: CGFloat, top: CGFloat, size: CGFloat, color: NSColor,
            weight: NSFont.Weight = .regular) {
    (value as NSString).draw(at: NSPoint(x: x, y: canvas.height - top - size * 1.35),
      withAttributes: [.font: NSFont.systemFont(ofSize: size, weight: weight), .foregroundColor: color])
  }
  for (index, row) in [
    ("安装完成后", "推出磁盘镜像，从「应用程序」打开一次，启用访达预览。"),
    ("无法验证开发者？", "先点「取消」并核实来源。确认可信后，打开「系统设置」"),
    ("", "→「隐私与安全性」→「仍要打开」，按提示确认。")
  ].enumerated() {
    let top: CGFloat = [318, 354, 377][index]
    line(row.0, x: 53, top: top, size: 15, color: blue, weight: .semibold)
    line(row.1, x: 202, top: top, size: 15, color: ink)
  }
  text("如果系统明确提示文件已损坏或含有恶意软件，请停止安装。", top: 418, size: 13, steel, .medium)
  text("LivePhotoArchive  v\(version)    ·    Apple Silicon    ·    macOS 14+    ·    未经 Apple 公证", top: 470, size: 12, steel, .regular)
  NSGraphicsContext.restoreGraphicsState()
  let filename = scale == 1 ? "background.png" : "background@2x.png"
  try bitmap.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: filename))
}
