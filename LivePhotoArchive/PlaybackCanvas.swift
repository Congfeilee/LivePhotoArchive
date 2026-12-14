import AVKit
import AppKit

// Neither the photo nor AVPlayerView participates in sizing the host window.
// Quick Look may resize its remote view after preparePreviewOfFile has returned.
@MainActor final class PlaybackCanvas: NSView {
  private let control = NSButton(frame: .zero)
  private var tracking: NSTrackingArea?
  private var paused = false
  private var hovering = false
  var hasMotion: Bool { cover.image != nil && video.player != nil }
  private let video = AVPlayerView()
  private let cover = PhotoCover()
  private var wantsMotion = false
  private var ready: NSKeyValueObservation?
  private var status: NSKeyValueObservation?
  private var reveal: Task<Void, Never>?

  override init(frame: NSRect) {
    super.init(frame: frame)
    wantsLayer = true
    layer?.backgroundColor = NSColor.black.cgColor
    video.videoGravity = .resizeAspect
    video.controlsStyle = .none
    addSubview(video)
    addSubview(cover)
    control.isBordered = false
    control.wantsLayer = true
    control.layer?.cornerRadius = 24
    control.layer?.backgroundColor = NSColor.black.withAlphaComponent(0.64).cgColor
    control.contentTintColor = .white
    control.imagePosition = .imageOnly
    control.target = self
    control.action = #selector(pressControl)
    addSubview(control)
    refreshControl()
  }
  required init?(coder: NSCoder) { fatalError("Use init(frame:)") }

  override func layout() {
    super.layout()
    video.frame = bounds
    cover.frame = bounds
    control.frame = NSRect(x: bounds.midX - 24, y: cover.imageRect.minY + 16, width: 48, height: 48)
    cover.needsDisplay = true
  }

  override func updateTrackingAreas() {
    super.updateTrackingAreas()
    if let tracking { removeTrackingArea(tracking) }
    guard !visibleRect.isEmpty else { tracking = nil; hovering = false; refreshControl(); return }
    let rect = cover.imageRect.intersection(visibleRect)
    guard !rect.isEmpty else { tracking = nil; hovering = false; refreshControl(); return }
    let area = NSTrackingArea(rect: rect, options: [.activeAlways, .mouseEnteredAndExited], owner: self, userInfo: nil)
    tracking = area
    addTrackingArea(area)
    if let window { hovering = rect.contains(convert(window.mouseLocationOutsideOfEventStream, from: nil)) }
    refreshControl()
  }
  override func mouseEntered(with event: NSEvent) { hovering = true; refreshControl() }
  override func mouseExited(with event: NSEvent) { hovering = false; refreshControl() }

  private func refreshControl() {
    control.isHidden = !hovering || !hasMotion
    let label = wantsMotion ? "停止并显示静态照片" : "播放动态"
    control.toolTip = label
    let symbol = NSImage(systemSymbolName: wantsMotion ? "stop.fill" : "play.fill", accessibilityDescription: label)
    control.image = symbol?.withSymbolConfiguration(.init(pointSize: 19, weight: .semibold))
  }
  @objc private func pressControl() {
    guard let player = video.player, hasMotion else { return }
    wantsMotion.toggle()
    paused = false
    player.cancelPendingPrerolls()
    if wantsMotion { player.play() }
    else {
      player.pause()
      player.seek(to: .zero, toleranceBefore: .zero, toleranceAfter: .zero)
    }
    refreshControl()
    updateCover()
  }
  func space() {
    guard let player = video.player, hasMotion else { return }
    guard wantsMotion else { pressControl(); return }
    paused.toggle()
    if paused { player.pause() } else { player.play() }
  }
  @objc private func ended(_ notification: Notification) {
    guard let item = notification.object as? AVPlayerItem, let player = video.player,
      player.currentItem === item, wantsMotion, !paused else { return }
    player.seek(to: .zero, toleranceBefore: .zero, toleranceAfter: .zero)
    player.play()
  }

  func configure(image: NSImage?, player: AVPlayer?) {
    if cover.image !== image {
      cover.image = image
      needsLayout = true
      updateTrackingAreas()
    }
    if video.player !== player {
      resetPlayer()
      video.player = player
      if let player, image != nil {
        player.actionAtItemEnd = .none
        NotificationCenter.default.addObserver(self, selector: #selector(ended(_:)),
          name: AVPlayerItem.didPlayToEndTimeNotification, object: player.currentItem)
        // Prepare the decoder while the opaque still covers the mounted player.
        ready = video.observe(\.isReadyForDisplay, options: [.initial, .new]) { [weak self] _, _ in
          Task { @MainActor [weak self] in self?.updateCover() }
        }
        status = player.currentItem?.observe(\.status, options: [.initial, .new]) {
          [weak self] _, _ in
          Task { @MainActor [weak self] in
            guard let self, let player = self.video.player else { return }
            if player.status == .readyToPlay && !self.wantsMotion {
              player.preroll(atRate: 1, completionHandler: nil)
            }
            self.updateCover()
          }
        }
      }
    }
    video.controlsStyle = image == nil ? .floating : .none
    refreshControl()
    if image == nil { cover.isHidden = true; return }
    updateCover()
  }

  private func updateCover() {
    guard cover.image != nil else { return }
    guard wantsMotion, video.isReadyForDisplay, video.player?.currentItem?.status == .readyToPlay
    else {
      reveal?.cancel()
      reveal = nil
      cover.isHidden = false
      return
    }
    guard !cover.isHidden, reveal == nil else { return }
    // Give the compositing layer a display cycle after AVKit reports a frame.
    reveal = Task { [weak self] in
      try? await Task.sleep(for: .milliseconds(32))
      guard !Task.isCancelled, let self else { return }
      self.reveal = nil
      if self.wantsMotion && self.video.isReadyForDisplay { self.cover.isHidden = true }
    }
  }

  private func resetPlayer() {
    NotificationCenter.default.removeObserver(self, name: AVPlayerItem.didPlayToEndTimeNotification, object: nil)
    paused = false
    ready = nil
    status = nil
    reveal?.cancel()
    reveal = nil
    video.player?.cancelPendingPrerolls()
    video.player?.pause()
    video.player = nil
    wantsMotion = false
    cover.isHidden = false
  }
  func clear() {
    resetPlayer()
    cover.image = nil
    refreshControl()
  }
}

@MainActor private final class PhotoCover: NSView {
  var image: NSImage? { didSet { needsDisplay = true } }
  override var isOpaque: Bool { true }
  var imageRect: NSRect {
    guard let image, image.size.width > 0, image.size.height > 0 else { return bounds }
    let scale = min(bounds.width / image.size.width, bounds.height / image.size.height)
    let width = image.size.width * scale
    let height = image.size.height * scale
    return NSRect(
      x: bounds.midX - width / 2, y: bounds.midY - height / 2, width: width, height: height)
  }
  override func draw(_ dirtyRect: NSRect) {
    NSColor.black.setFill()
    bounds.fill()
    image?.draw(in: imageRect, from: .zero, operation: .sourceOver, fraction: 1)
  }
}
