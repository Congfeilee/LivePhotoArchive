import AVKit
import AppKit
import Combine
import SwiftUI
import UniformTypeIdentifiers

@MainActor final class WorkspaceModel: ObservableObject {
  @Published var scan: ScanResult?
  @Published var selection: UUID?
  @Published var status = "选择一个文件夹，扫描原始照片、视频或 .livepa 存档（兼容旧版）"
  @Published var busy = false
  @Published var reverse = false
  @Published var layout = ExportLayout.flat
  @Published var reportURL: URL?
  @Published var output: URL?
  @Published var query = ""
  @Published var error: String?
  var job: Task<Void, Never>?
  var selectedItem: MediaItem? { scan?.items.first(where: { $0.id == selection }) }
  var visibleItems: [MediaItem] {
    (scan?.items ?? []).filter {
      query.isEmpty || $0.name.localizedCaseInsensitiveContains(query) || $0.kind.contains(query)
        || $0.note.localizedCaseInsensitiveContains(query)
    }
  }
  func selectFolder() {
    let panel = NSOpenPanel()
    panel.canChooseDirectories = true
    panel.canChooseFiles = false
    panel.message = "递归检查所选文件夹。源文件不会被修改。"
    if panel.runModal() == .OK, let url = panel.url { load(url) }
  }
  func openFile() {
    let panel = NSOpenPanel()
    panel.allowedContentTypes = [.data]
    panel.canChooseDirectories = false
    if panel.runModal() == .OK, let url = panel.url { PreviewWindow.open(url) }
  }
  func load(_ root: URL) {
    guard !busy else { return }
    busy = true
    error = nil
    output = nil
    reportURL = nil
    scan = nil
    selection = nil
    job = Task.detached(priority: .userInitiated) { [weak self] in
      guard let model = self else { return }
      do {
        let result = try await MediaEngine.scan(root) { text in
          Task { @MainActor in if model.busy { model.status = text } }
        }
        await MainActor.run {
          model.scan = result
          model.selection = result.items.first?.id
          model.busy = false
          model.status =
            "已检查 \(result.fileCount) 个文件，忽略 \(result.ignoredCount) 个系统辅助项，识别 \(result.items.filter{$0.kind == "实况照片"}.count) 组实况照片"
        }
      } catch {
        await MainActor.run {
          model.busy = false
          model.error = error.localizedDescription
          model.status = "扫描未完成"
        }
      }
    }
  }
  func convert() {
    guard let scan, !busy else { return }
    let panel = NSOpenPanel()
    panel.canChooseFiles = false
    panel.canChooseDirectories = true
    panel.canCreateDirectories = true
    panel.message = "直接写入所选目录，不建立批次子文件夹。相机模式可选 U 盘根目录、DCIM 或 100CANON，工具会识别层级。已有文件与源文件保留。"
    guard panel.runModal() == .OK, let parent = panel.url else { return }
    busy = true
    error = nil
    output = nil
    reportURL = nil
    let reverse = self.reverse
    let layout = self.layout
    job = Task.detached(priority: .userInitiated) { [weak self] in
      guard let model = self else { return }
      do {
        let result = try await MediaEngine.run(
          scan, parent: parent, reverse: reverse, layout: layout
        ) { text in Task { @MainActor in if model.busy { model.status = text } } }
        let report = result.report
        let failures = report.entries.filter { $0.error != nil }.count
        await MainActor.run {
          model.busy = false
          model.output = result.outputURL
          model.reportURL = result.reportURL
          model.status =
            "\(report.cancelled ? "已停止" : "已完成")，成功 \(report.entries.count-failures) 项，失败 \(failures) 项。源文件保留。"
          if result.reportURL == nil { model.error = "本机操作记录未能保存。处理结果已保留，请检查输出文件。" }
          if failures > 0 {
            model.error = report.entries.filter { $0.error != nil }.map {
              ($0.sources.first ?? "") + " — " + ($0.error ?? "")
            }.joined(separator: "\n")
          }
        }
      } catch {
        await MainActor.run {
          model.busy = false
          model.error = error.localizedDescription
          model.status = "操作未完成，源文件保留"
        }
      }
    }
  }
  func cancel() {
    job?.cancel()
    status = "正在停止，当前文件完成后保存报告"
  }
}

struct ContentView: View {
  @ObservedObject var model: WorkspaceModel
  var body: some View {
    VStack(spacing: 0) {
      HStack(spacing: 12) {
        Image(systemName: "livephoto").font(.system(size: 30)).foregroundStyle(.blue)
        VStack(alignment: .leading, spacing: 4) {
          Text("实况照片归档").font(.title2.bold())
          Text("原片无损封装 · 唯一标识配对 · 静态照片与独立视频完整保留").font(.caption).foregroundStyle(.secondary)
        }
        Spacer()
        Button("打开文件", systemImage: "doc") { model.openFile() }
        Button("选择文件夹", systemImage: "folder") { model.selectFolder() }.buttonStyle(
          .borderedProminent
        ).disabled(model.busy)
      }.padding(20)
      Divider()
      HStack {
        Picker("操作", selection: $model.reverse) {
          Text("组合为 .livepa").tag(false)
          Text("还原原始文件").tag(true)
        }.pickerStyle(.segmented).frame(width: 360)
        if model.reverse {
          Picker("输出布局", selection: $model.layout) {
            ForEach(ExportLayout.allCases) { Text($0.rawValue).tag($0) }
          }.frame(width: 285)
        }
        Spacer()
        Button(model.reverse ? "选择位置并还原" : "选择位置并转换") { model.convert() }.disabled(
          model.busy || model.scan == nil)
      }.padding(.horizontal, 20).padding(.vertical, 12).disabled(model.busy)
      if model.reverse && model.layout == .camera {
        Label(
          "相机模式识别所选目录层级，直接写入 DCIM/100CANON。iPhone 导回已获用户验证，主要照片编辑需另测。", systemImage: "info.circle"
        ).font(.caption).foregroundStyle(.orange).frame(maxWidth: .infinity, alignment: .leading)
          .padding(.horizontal, 20).padding(.bottom, 10)
      }
      HSplitView {
        VStack(spacing: 8) {
          TextField("筛选名称、类型或识别说明", text: $model.query).textFieldStyle(.roundedBorder).padding(
            [.horizontal, .top], 12)
          List(selection: $model.selection) {
            ForEach(model.visibleItems) { item in
              HStack(spacing: 10) {
                Image(systemName: icon(item.kind)).font(.title3).foregroundStyle(
                  item.kind == "实况照片" ? .blue : .secondary
                ).frame(width: 25)
                VStack(alignment: .leading, spacing: 3) {
                  Text(item.name).lineLimit(1)
                  Text(item.kind + " · " + item.note).font(.caption).foregroundStyle(.secondary)
                    .lineLimit(2)
                }
              }.padding(.vertical, 4).tag(item.id)
            }
          }
          if let scan = model.scan {
            Text(scan.root.path).font(.caption2).foregroundStyle(.secondary).lineLimit(2)
              .textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading).padding(12)
          }
        }.frame(minWidth: 300, idealWidth: 430)
        VStack(alignment: .leading, spacing: 12) {
          if let item = model.selectedItem {
            MediaPreview(item: item).id(item.id)
            Text(item.name).font(.headline).textSelection(.enabled)
            Text(item.note).font(.caption).foregroundStyle(.secondary)
            if let identifier = item.contentIdentifier {
              Text(identifier).font(.system(.caption, design: .monospaced)).textSelection(.enabled)
            }
            ForEach(item.files, id: \.path) { url in
              Text(url.path).font(.caption2).foregroundStyle(.secondary).textSelection(.enabled)
            }
            HStack {
              Button("在访达中显示") { NSWorkspace.shared.activateFileViewerSelecting(item.files) }
              Button("独立预览窗口") {
                PreviewWindow.open(
                  item.files[0], pairedVideo: item.kind == "实况照片" ? item.files[1] : nil)
              }
            }
          } else {
            ContentUnavailableView(
              "选择文件查看", systemImage: "photo.on.rectangle", description: Text("识别结果和转换操作均不会修改源文件"))
          }
          Spacer(minLength: 0)
        }.padding(18).frame(minWidth: 380, idealWidth: 540)
      }
      if let scan = model.scan, !scan.warnings.isEmpty {
        DisclosureGroup("\(scan.warnings.count) 条检查提示，无法确定的文件均保留") {
          ScrollView {
            Text(scan.warnings.joined(separator: "\n")).font(.caption).textSelection(.enabled)
              .frame(maxWidth: .infinity, alignment: .leading)
          }.frame(maxHeight: 90)
        }.padding(.horizontal, 20).padding(.vertical, 8)
      }
      if let error = model.error {
        ScrollView {
          Text(error).font(.caption).foregroundStyle(.red).textSelection(.enabled).frame(
            maxWidth: .infinity, alignment: .leading)
        }.frame(maxHeight: 70).padding(.horizontal, 20)
      }
      Divider()
      HStack(spacing: 12) {
        if model.busy {
          ProgressView().controlSize(.small)
          Button("停止") { model.cancel() }
        }
        Text(model.status).font(.caption).lineLimit(2)
        Spacer()
        if let report = model.reportURL {
          Button("查看操作记录") { NSWorkspace.shared.activateFileViewerSelecting([report]) }
        }
        if let output = model.output { Button("打开输出文件夹") { NSWorkspace.shared.open(output) } }
        let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "dev"
        Text("v\(version) · 本地处理").font(.caption2).foregroundStyle(.secondary)
      }.padding(14)
    }.frame(minWidth: 960, minHeight: 660)
  }
  func icon(_ kind: String) -> String {
    switch kind {
    case "实况照片": return "livephoto"
    case "存档": return "archivebox"
    case "照片": return "photo"
    case "视频": return "video"
    default: return "doc"
    }
  }
}

@MainActor final class PreviewModel: ObservableObject {
  @Published var image: NSImage?
  @Published var player: AVPlayer?
  @Published var error: String?
  var temporary: URL?
  var task: Task<Void, Never>?
  func load(_ url: URL, pairedVideo: URL? = nil) {
    task?.cancel()
    player?.pause()
    player = nil
    image = nil
    error = nil
    if let temporary { try? FileManager.default.removeItem(at: temporary) }
    temporary = nil
    if ArchiveIO.readableExtensions.contains(url.pathExtension.lowercased()) {
      let directory = FileManager.default.temporaryDirectory.appendingPathComponent(
        "lpa-preview-\(UUID().uuidString)")
      temporary = directory
      task = Task {
        do {
          let result = try await Task.detached { try ArchiveIO.unpack(url, into: directory) }.value
          guard !Task.isCancelled else {
            try? FileManager.default.removeItem(at: directory)
            return
          }
          guard let photo = result.resources.first(where: { $0.role == "photo" }),
            let video = result.resources.first(where: { $0.role == "video" })
          else { throw ArchiveFailure("缺少照片或视频") }
          image = NSImage(contentsOf: directory.appendingPathComponent(photo.entry))
          player = AVPlayer(url: directory.appendingPathComponent(video.entry))
        } catch {
          if !Task.isCancelled { self.error = error.localizedDescription }
          try? FileManager.default.removeItem(at: directory)
        }
      }
    } else if MediaEngine.classify(url) == "视频" {
      player = AVPlayer(url: url)
    } else if MediaEngine.classify(url) == "照片" {
      image = NSImage(contentsOf: url)
      if let pairedVideo { player = AVPlayer(url: pairedVideo) }
    } else {
      error = "此文件原样保留，没有内置预览"
    }
  }
  func cleanup() {
    task?.cancel()
    player?.pause()
    player = nil
    image = nil
    if let temporary { try? FileManager.default.removeItem(at: temporary) }
    temporary = nil
  }
}
struct MediaPreview: View {
  let item: MediaItem
  @StateObject private var model = PreviewModel()
  @State private var motion = false
  var body: some View {
    ZStack {
      RoundedRectangle(cornerRadius: 12).fill(.black.opacity(0.92))
      if model.image != nil || model.player != nil {
        PlayerSurface(image: model.image, player: model.player, motion: $motion).clipShape(
          RoundedRectangle(cornerRadius: 12))
      } else if let error = model.error {
        Text(error).foregroundStyle(.white.opacity(0.8)).padding()
      } else {
        ProgressView()
      }
    }.frame(maxWidth: .infinity, minHeight: 250, maxHeight: .infinity)
    HStack {
      if model.player != nil && model.image != nil {
        Button(motion ? "显示静态照片" : "播放动态", systemImage: motion ? "photo" : "play.fill") {
          motion.toggle()
        }
        Text("空格切换 · 播放器支持声音和拖动进度").font(.caption2).foregroundStyle(.secondary)
      }
    }
    .task {
      model.load(item.files[0], pairedVideo: item.kind == "实况照片" ? item.files[1] : nil)
      if item.kind == "视频" { motion = true }
    }
    .onDisappear { model.cleanup() }
  }
}
struct PlayerSurface: NSViewRepresentable {
  let image: NSImage?
  let player: AVPlayer?
  @Binding var motion: Bool
  func makeNSView(context: Context) -> PlaybackCanvas { PlaybackCanvas(frame: .zero) }
  func updateNSView(_ view: PlaybackCanvas, context: Context) {
    let binding = _motion
    view.toggleMotion = image != nil && player != nil ? { binding.wrappedValue.toggle() } : nil
    view.configure(image: image, player: player, motion: motion)
  }
  static func dismantleNSView(_ view: PlaybackCanvas, coordinator: ()) { view.clear() }
}

// Route unmodified space before AVKit can consume it behind the still image.
@MainActor final class MediaWindow: NSWindow {
  override func sendEvent(_ event: NSEvent) {
    if event.type == .keyDown, event.keyCode == 49,
      event.modifierFlags.intersection([.command, .option, .control, .shift]).isEmpty,
      !(firstResponder is NSTextView), attachedSheet == nil,
      let root = contentView, let action = motionAction(in: root)
    {
      if !event.isARepeat { action() }
      return
    }
    super.sendEvent(event)
  }
  private func motionAction(in view: NSView) -> (() -> Void)? {
    if view.isHidden { return nil }
    if let canvas = view as? PlaybackCanvas { return canvas.toggleMotion }
    for child in view.subviews {
      if let action = motionAction(in: child) { return action }
    }
    return nil
  }
}

@MainActor final class PreviewWindow: NSObject, NSWindowDelegate {
  private static let delegate = PreviewWindow()
  private static var windows: [URL: NSWindow] = [:]

  static var hasOpenPreview: Bool { !windows.isEmpty }

  static func open(_ url: URL, pairedVideo: URL? = nil) {
    let key = url.standardizedFileURL
    if let existing = windows[key] {
      existing.makeKeyAndOrderFront(nil)
      return
    }
    let item = MediaItem(
      name: url.lastPathComponent, kind: pairedVideo == nil ? MediaEngine.classify(url) : "实况照片",
      files: pairedVideo.map { [url, $0] } ?? [url])
    let content = VStack { MediaPreview(item: item) }.padding(16).frame(
      minWidth: 480, minHeight: 450)
    let window = MediaWindow(
      contentRect: NSRect(x: 0, y: 0, width: 640, height: 700),
      styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false
    )
    window.title = url.lastPathComponent
    window.representedURL = key
    window.isRestorable = false
    window.isReleasedWhenClosed = false
    window.delegate = delegate
    window.contentView = NSHostingView(rootView: content)
    window.center()
    windows[key] = window
    window.makeKeyAndOrderFront(nil)
  }
  func windowWillClose(_ notification: Notification) {
    guard let window = notification.object as? NSWindow, let key = window.representedURL else {
      return
    }
    window.contentView = nil
    if Self.windows[key] === window { Self.windows[key] = nil }
  }
}
