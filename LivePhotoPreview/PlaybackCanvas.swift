import AVKit
import AppKit

// Neither the photo nor AVPlayerView participates in sizing the host window.
// Quick Look may resize its remote view after preparePreviewOfFile has returned.
@MainActor final class PlaybackCanvas: NSView {
  var toggleMotion: (() -> Void)?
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
    video.controlsStyle = .floating
    addSubview(video)
    addSubview(cover)
  }
  required init?(coder: NSCoder) { fatalError("Use init(frame:)") }

  override func layout() {
    super.layout()
    video.frame = bounds
    cover.frame = bounds
    cover.needsDisplay = true
  }

  func configure(image: NSImage?, player: AVPlayer?, motion: Bool) {
    if cover.image !== image { cover.image = image }
    if video.player !== player {
      resetPlayer()
      video.player = player
      if let player, image != nil {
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
    // Standalone movies use the normal AVKit controls, without a still overlay.
    guard image != nil else {
      cover.isHidden = true
      return
    }
    if wantsMotion != motion {
      wantsMotion = motion
      if motion {
        player?.cancelPendingPrerolls()
        player?.play()
      } else {
        player?.pause()
        player?.seek(to: .zero, toleranceBefore: .zero, toleranceAfter: .zero)
      }
    }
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
    toggleMotion = nil
  }
}

@MainActor private final class PhotoCover: NSView {
  var image: NSImage? { didSet { needsDisplay = true } }
  override var isOpaque: Bool { true }
  override func draw(_ dirtyRect: NSRect) {
    NSColor.black.setFill()
    bounds.fill()
    guard let image, image.size.width > 0, image.size.height > 0 else { return }
    let scale = min(bounds.width / image.size.width, bounds.height / image.size.height)
    let width = image.size.width * scale
    let height = image.size.height * scale
    let rect = NSRect(
      x: bounds.midX - width / 2, y: bounds.midY - height / 2, width: width, height: height)
    image.draw(in: rect, from: .zero, operation: .sourceOver, fraction: 1)
  }
}
