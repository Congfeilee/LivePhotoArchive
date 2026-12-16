import AVKit
import AppKit
import Combine
import ImageIO
import SwiftUI
import UniformTypeIdentifiers

@MainActor final class WorkspaceModel: ObservableObject {
  @Published var scan: ScanResult?
  @Published var selection: UUID?
  @Published var status = "选择一个文件夹，扫描原始照片、视频、.livepa 或 .livp"
  @Published var busy = false
  @Published var reverse = false
  @Published var layout = ExportLayout.flat
  @Published var reportURL: URL?
  @Published var source: URL?
  @Published var destination: URL?
  @Published var includeChildren = false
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
    panel.message = "默认仅检查当前文件夹。源文件不会被修改。"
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
    if let source, source != root { includeChildren = false }
    source = root
    let children = includeChildren
    query = ""
    busy = true
    error = nil
    output = nil
    reportURL = nil
    scan = nil
    selection = nil
    job = Task.detached(priority: .userInitiated) { [weak self] in
      guard let model = self else { return }
      do {
        let result = try await MediaEngine.scan(root, includeChildren: children) { text in
          Task { @MainActor in if model.busy { model.status = text } }
        }
        await MainActor.run {
          model.scan = result
          model.selection = result.items.first?.id
          model.busy = false
          model.status =
            "已检查 \(result.fileCount) 个文件，忽略 \(result.ignoredCount) 个系统辅助项，识别 \(result.items.filter{$0.kind == "实况照片" || $0.kind == "LIVP"}.count) 组实况照片"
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
  func chooseOutput() {
    guard !busy else { return }
    let panel = NSOpenPanel()
    panel.canChooseFiles = false
    panel.canChooseDirectories = true
    panel.canCreateDirectories = true
    panel.message = "直接写入所选目录，不建立批次子文件夹。相机模式可选 U 盘根目录、DCIM 或 100CANON，工具会识别层级。已有文件与源文件保留。"
    guard panel.runModal() == .OK, let parent = panel.url else { return }
    destination = parent
    output = nil
    reportURL = nil
  }
  func convert() {
    guard let scan, !scan.items.isEmpty, let parent = destination, !busy else { return }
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
      VStack(spacing: 12) {
        HStack(spacing: 12) {
          Image(systemName: "livephoto").font(.system(size: 30)).foregroundStyle(.blue)
          Text("实况照片归档").font(.title2.bold())
          Picker("操作", selection: $model.reverse) {
            Text("归档为 .livepa").tag(false)
            Text("还原原片").tag(true)
          }.labelsHidden().pickerStyle(.segmented).frame(width: 230)
          if model.reverse {
            Picker("输出布局", selection: $model.layout) {
              ForEach(ExportLayout.allCases) { Text($0.rawValue).tag($0) }
            }.frame(width: 285)
          }
          Spacer()
        }
        HStack(spacing: 12) {
          Button { model.selectFolder() } label: { Label("选择源文件夹", systemImage: "folder").frame(width: 116) }
          path(model.source, hint: "选择要扫描的文件夹")
          Toggle("包含一级子文件夹", isOn: Binding(get: { model.includeChildren }, set: { value in
            model.includeChildren = value
            if let root = model.source { model.load(root) }
          })).frame(width: 160).help("隔空投送文件夹只多扫描一层，各目录独立配对")
        }
        HStack(spacing: 12) {
          Button { model.chooseOutput() } label: { Label("选择输出位置", systemImage: "folder.badge.plus").frame(width: 116) }
          path(model.destination, hint: "选择保存结果的文件夹")
          Button { model.convert() } label: {
            Label(model.reverse ? "开始还原" : "开始归档", systemImage: "play").frame(width: 128)
          }.buttonStyle(.borderedProminent).frame(width: 160)
            .disabled(model.destination == nil || model.scan?.items.isEmpty != false)
        }
      }.controlSize(.large).padding(16).disabled(model.busy)
      Divider()
      if model.reverse && model.layout == .camera {
        Label(
          "相机模式会识别所选目录层级，直接写入 DCIM/100CANON。", systemImage: "info.circle"
        ).font(.caption).foregroundStyle(.orange).frame(maxWidth: .infinity, alignment: .leading)
          .padding(.horizontal, 20).padding(.bottom, 10)
      }
      HSplitView {
        VStack(spacing: 8) {
          HStack {
            Text("扫描结果  \(model.visibleItems.count) 项").font(.headline)
            Spacer()
            Button("重新扫描", systemImage: "arrow.clockwise") {
              if let root = model.source { model.load(root) }
            }.buttonStyle(.borderless).disabled(model.source == nil || model.busy)
          }.padding([.horizontal, .top], 12)
          TextField("筛选名称、类型或识别说明", text: $model.query).textFieldStyle(.roundedBorder)
            .padding(.horizontal, 12).onChange(of: model.query) {
              let items = model.visibleItems
              if !items.contains(where: { $0.id == model.selection }) { model.selection = items.first?.id }
            }
          List(selection: $model.selection) {
            ForEach(model.visibleItems) { item in
              HStack(spacing: 10) {
                ScanThumbnail(item: item, symbol: icon(item.kind))
                VStack(alignment: .leading, spacing: 3) {
                  Text(item.name).lineLimit(1)
                  Text(item.kind + " · " + item.note).font(.caption).foregroundStyle(.secondary)
                    .lineLimit(2)
                }
              }.padding(.vertical, 4).tag(item.id)
            }
          }
        }.frame(minWidth: 292, idealWidth: 345)
        VStack(alignment: .leading, spacing: 12) {
          if let item = model.selectedItem {
            MediaPreview(item: item).id(item.id)
            Text(item.name).font(.headline).textSelection(.enabled)
            Text(item.note).font(.caption).foregroundStyle(.secondary)
            if let identifier = item.contentIdentifier {
              Text(identifier).font(.system(.caption, design: .monospaced)).textSelection(.enabled)
            }
            HStack {
              Text("输出预览    " + outputName(item)).font(.caption).lineLimit(1)
                .frame(maxWidth: .infinity, alignment: .leading).padding(9)
                .background(.quaternary, in: RoundedRectangle(cornerRadius: 6))
              Button("在访达中显示") { NSWorkspace.shared.activateFileViewerSelecting(item.files) }
                .help(item.files.map { $0.path }.joined(separator: "\n"))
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
        }.padding(18).frame(minWidth: 380, idealWidth: 690)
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
        UpdateControl()
      }.padding(14)
    }.frame(minWidth: 960, minHeight: 660)
    .dropDestination(for: URL.self) { files, _ in
      guard !model.busy, let url = files.first, url.isFileURL else { return false }
      if url.hasDirectoryPath { model.load(url) } else { PreviewWindow.open(url) }
      return true
    }
  }
  private func path(_ url: URL?, hint: String) -> some View {
    Text(url?.path ?? hint).foregroundColor(url == nil ? .secondary : .primary)
      .lineLimit(1).truncationMode(.middle).textSelection(.enabled)
      .frame(maxWidth: .infinity, alignment: .leading).padding(.horizontal, 10).frame(height: 32)
      .background(Color(nsColor: .textBackgroundColor), in: RoundedRectangle(cornerRadius: 6))
      .overlay(RoundedRectangle(cornerRadius: 6).stroke(.quaternary)).help(url?.path ?? hint)
  }
  private func outputName(_ item: MediaItem) -> String {
    if !model.reverse && item.kind == "LIVP" {
      return item.files[0].deletingPathExtension().lastPathComponent + ".livepa"
    }
    if model.reverse && model.layout == .camera && item.kind == "其他文件" { return "Preserved/" + item.name }
    if !model.reverse && item.kind == "实况照片" { return item.name + ".livepa" }
    if model.reverse && model.layout == .camera && item.kind != "其他文件" { return "DCIM/100CANON/IMG_####" }
    if model.reverse && ["存档", "LIVP"].contains(item.kind) { return "同名照片 + 视频（按归档记录）" }
    return item.files.map { $0.lastPathComponent }.joined(separator: " + ")
  }
  func icon(_ kind: String) -> String {
    switch kind {
    case "实况照片", "LIVP": return "livephoto"
    case "存档": return "archivebox"
    case "照片": return "photo"
    case "视频": return "video"
    default: return "doc"
    }
  }
}

private struct ScanThumbnail: View {
  let item: MediaItem
  let symbol: String
  @State private var image: NSImage?
  var body: some View {
    ZStack {
      if let image { Image(nsImage: image).resizable().scaledToFill() }
      else { Image(systemName: symbol).font(.title2).foregroundStyle(.secondary) }
    }.frame(width: 54, height: 44).clipShape(RoundedRectangle(cornerRadius: 5))
      .task(id: item.id) {
        image = nil
        guard ["照片", "实况照片", "存档", "LIVP"].contains(item.kind) else { return }
        let sourceURL = item.files[0]
        let archive = item.kind == "存档" || item.kind == "LIVP"
        let bitmap = await Task.detached(priority: .utility) { () -> CGImage? in
          let source: CGImageSource?
          if archive {
            guard let bytes = try? ArchiveIO.poster(sourceURL) else { return nil }
            source = CGImageSourceCreateWithData(bytes as CFData, nil)
          } else { source = CGImageSourceCreateWithURL(sourceURL as CFURL, nil) }
          guard let source else { return nil }
          return CGImageSourceCreateThumbnailAtIndex(source, 0, [
            kCGImageSourceCreateThumbnailFromImageAlways: true,
            kCGImageSourceCreateThumbnailWithTransform: true,
            kCGImageSourceThumbnailMaxPixelSize: 132,
          ] as CFDictionary)
        }.value
        if !Task.isCancelled, let bitmap { image = NSImage(cgImage: bitmap, size: .zero) }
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
          let result = try await Task.detached { try ArchiveIO.extractPair(url, into: directory) }.value
          guard !Task.isCancelled else {
            try? FileManager.default.removeItem(at: directory)
            return
          }
          guard let photo = NSImage(contentsOf: result.photo) else { throw ArchiveFailure("无法解码照片") }
          image = photo
          player = AVPlayer(url: result.video)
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
  var body: some View {
    ZStack {
      RoundedRectangle(cornerRadius: 12).fill(.black.opacity(0.92))
      if model.image != nil || model.player != nil {
        PlayerSurface(image: model.image, player: model.player).clipShape(
          RoundedRectangle(cornerRadius: 12))
      } else if let error = model.error {
        Text(error).foregroundStyle(.white.opacity(0.8)).padding()
      } else {
        ProgressView()
      }
    }.frame(maxWidth: .infinity, minHeight: 250, maxHeight: .infinity)
    .task {
      model.load(item.files[0], pairedVideo: item.kind == "实况照片" ? item.files[1] : nil)
    }
    .onDisappear { model.cleanup() }
  }
}
struct PlayerSurface: NSViewRepresentable {
  let image: NSImage?
  let player: AVPlayer?
  func makeNSView(context: Context) -> PlaybackCanvas { PlaybackCanvas(frame: .zero) }
  func updateNSView(_ view: PlaybackCanvas, context: Context) {
    view.configure(image: image, player: player)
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
    if let canvas = view as? PlaybackCanvas, canvas.hasMotion { return { canvas.space() } }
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
    let content = MediaPreview(item: item).frame(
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
