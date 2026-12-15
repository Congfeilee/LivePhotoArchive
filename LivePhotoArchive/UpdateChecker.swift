import AppKit
import Combine
import SwiftUI

@MainActor final class UpdateChecker: ObservableObject {
  static let shared = UpdateChecker()
  static let enabledKey = "checkForUpdatesAutomatically"
  let version =
    Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "dev"
  private let defaults = UserDefaults.standard
  private let lastKey = "lastUpdateAttempt"
  private let cacheKey = "availableMacUpdate"
  @Published private(set) var checking = false
  @Published private(set) var available: ReleaseFeed.Update?
  private var showResult = false

  private init() {
    defaults.register(defaults: [Self.enabledKey: true])
    if let data = defaults.data(forKey: cacheKey),
      let saved = try? JSONDecoder().decode(ReleaseFeed.Update.self, from: data),
      let current = ReleaseFeed.parts(version), let remote = ReleaseFeed.parts(saved.version),
      current.lexicographicallyPrecedes(remote)
    {
      available = saved
    }
  }

  func check(manual: Bool) {
    if checking {
      if manual { showResult = true }
      return
    }
    let now = Date().timeIntervalSince1970
    let age = now - defaults.double(forKey: lastKey)
    guard manual || (defaults.bool(forKey: Self.enabledKey) && (age < 0 || age >= 86400)) else {
      return
    }
    defaults.set(now, forKey: lastKey)
    checking = true
    showResult = manual
    Task {
      do {
        let update = try await ReleaseFeed.fetch(current: version)
        available = update
        defaults.set(update.flatMap { try? JSONEncoder().encode($0) }, forKey: cacheKey)
        checking = false
        if showResult { present(update) }
      } catch {
        checking = false
        if showResult { present(nil, failed: true) }
      }
    }
  }

  func present(_ update: ReleaseFeed.Update?, failed: Bool = false) {
    let alert = NSAlert()
    if let update {
      alert.messageText = "发现新版本 v\(update.version)" + (update.preview ? "（预发布版）" : "")
      alert.informativeText =
        "当前为 v\(version)。下载后请等待归档任务完成，退出旧版，打开 DMG 并将应用拖至「应用程序」替换旧版。推出镜像，从「应用程序」启动新版。未经公证的版本可能需要在「隐私与安全性」中确认。"
      alert.addButton(withTitle: "下载 DMG")
      alert.addButton(withTitle: "查看发布说明")
      alert.addButton(withTitle: "稍后").keyEquivalent = "\u{1b}"
      switch alert.runModal() {
      case .alertFirstButtonReturn: NSWorkspace.shared.open(update.download)
      case .alertSecondButtonReturn: NSWorkspace.shared.open(update.notes)
      default: break
      }
    } else {
      alert.messageText = failed ? "暂时无法检查更新" : "未发现可用更新"
      alert.informativeText =
        failed ? "无法从 GitHub 获取版本信息。请稍后重试，或前往发布页查看。" : "当前版本为 v\(version)，未发现更新的 Apple Silicon 安装包。"
      alert.addButton(withTitle: "好")
      alert.addButton(withTitle: "查看发布页")
      if alert.runModal() == .alertSecondButtonReturn { NSWorkspace.shared.open(ReleaseFeed.page) }
    }
  }
}

struct UpdateControl: View {
  @ObservedObject private var checker = UpdateChecker.shared
  @AppStorage(UpdateChecker.enabledKey) private var automatic = true
  var body: some View {
    HStack(spacing: 8) {
      if let update = checker.available {
        Button("更新至 v\(update.version)") { checker.present(update) }.buttonStyle(.borderedProminent)
      }
      Menu {
        Button("检查更新…") { checker.check(manual: true) }
        Toggle("自动检查更新（含预发布版）", isOn: $automatic)
        Button("检查访达预览…") { FinderIntegration.showStatus() }
        Button("查看 GitHub 发布页") { NSWorkspace.shared.open(ReleaseFeed.page) }
      } label: {
        Text(checker.checking ? "正在检查…" : "v\(checker.version) · 更新")
      }.fixedSize().help("检查 GitHub 上的 macOS 版本。照片和视频仅在本机处理。")
    }
  }
}
