import AppKit
import Combine
import Sparkle
import SwiftUI

/// GitHub discovers compatible Mac releases, even if the latest release is Windows-only.
/// Only Sparkle may install an update; neither a filename nor a GitHub checksum authorizes it.
@MainActor final class UpdateChecker: NSObject, ObservableObject, SPUUpdaterDelegate {
  static let shared = UpdateChecker()
  static let enabledKey = "checkForUpdatesAutomatically"
  static let previewKey = "includePreviewUpdates"
  let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "dev"
  weak var workspace: WorkspaceModel?
  private let defaults = UserDefaults.standard
  private let cacheKey = "availableMacUpdate"
  private let lastKey = "lastUpdateAttempt"
  private var feed: URL?
  private var started = false
  private var showResult = false
  @Published private(set) var checking = false
  @Published private(set) var available: ReleaseFeed.Update?
  @Published private(set) var waiting = false
  private lazy var updater = SPUUpdater(hostBundle: .main, applicationBundle: .main,
    userDriver: SPUStandardUserDriver(hostBundle: .main, delegate: nil), delegate: self)

  private override init() {
    super.init()
    defaults.register(defaults: [Self.enabledKey: true])
    if let data = defaults.data(forKey: cacheKey),
      let saved = try? JSONDecoder().decode(ReleaseFeed.Update.self, from: data),
      let current = ReleaseFeed.parts(version), let remote = ReleaseFeed.parts(saved.version),
      current.lexicographicallyPrecedes(remote) {
      available = saved
    }
  }

  var automaticInstall: Bool {
    get { updater.automaticallyDownloadsUpdates }
    set {
      objectWillChange.send()
      updater.automaticallyDownloadsUpdates = newValue
    }
  }

  func check(manual: Bool) {
    if started && updater.sessionInProgress {
      if manual && updater.canCheckForUpdates { updater.checkForUpdates() }
      return
    }
    if checking {
      if manual { showResult = true }
      return
    }
    let now = Date().timeIntervalSince1970
    let age = now - defaults.double(forKey: lastKey)
    guard manual || (defaults.bool(forKey: Self.enabledKey) && (age < 0 || age >= 86400)) else { return }
    defaults.set(now, forKey: lastKey)
    checking = true
    showResult = manual
    Task {
      defer { checking = false }
      do {
        let update = try await ReleaseFeed.fetch(current: version,
          includePreviews: defaults.bool(forKey: Self.previewKey))
        guard showResult || defaults.bool(forKey: Self.enabledKey) else { return }
        available = update
        defaults.set(update.flatMap { try? JSONEncoder().encode($0) }, forKey: cacheKey)
        if let update {
          if showResult || (update.hasAppcast && FinderIntegration.installed && !update.preview) {
            present(update, manual: showResult)
          }
        } else if showResult { message("已是最新版本", "当前版本为 v\(version)，未发现更新的 Apple 芯片安装包。") }
      } catch {
        defaults.removeObject(forKey: lastKey)
        if showResult { message("暂时无法检查更新", "无法从 GitHub 获取版本信息，请稍后重试。") }
      }
    }
  }

  func present(_ update: ReleaseFeed.Update, manual: Bool = true) {
    guard !waiting else { return }
    guard FinderIntegration.installed, update.hasAppcast else {
      let detail = FinderIntegration.installed ? "该版本没有应用内更新清单，请在发布页核实后手动安装。"
        : "请先将 App 拖至「应用程序」，推出安装镜像，再从「应用程序」打开以使用应用内更新。"
      if manual { message("发现新版本 v\(update.version)", detail) }
      return
    }
    if !updater.sessionInProgress { feed = update.appcast }
    do {
      if !started { try updater.start(); started = true }
      if manual {
        if updater.canCheckForUpdates { updater.checkForUpdates() }
      } else {
        // GitHub discovery above owns scheduling; disable Sparkle's second timer in Info.plist.
        updater.checkForUpdatesInBackground()
      }
    } catch {
      if manual { message("无法启动应用内更新", error.localizedDescription) }
    }
  }

  func feedURLString(for updater: SPUUpdater) -> String? { feed?.absoluteString }

  func updater(_ updater: SPUUpdater, shouldPostponeRelaunchForUpdate item: SUAppcastItem,
               untilInvokingBlock installHandler: @escaping () -> Void) -> Bool {
    guard let workspace, workspace.busy, workspace.job != nil else { return false }
    waiting = true
    Task {
      while workspace.busy, let job = workspace.job { await job.value }
      waiting = false
      installHandler()
    }
    return true
  }

  private func message(_ title: String, _ text: String) {
    let alert = NSAlert()
    alert.messageText = title
    alert.informativeText = text
    alert.addButton(withTitle: "好")
    alert.addButton(withTitle: "查看发布页")
    if alert.runModal() == .alertSecondButtonReturn { NSWorkspace.shared.open(ReleaseFeed.page) }
  }
}

struct UpdateControl: View {
  @ObservedObject private var checker = UpdateChecker.shared
  @AppStorage(UpdateChecker.enabledKey) private var automatic = true
  @AppStorage(UpdateChecker.previewKey) private var previews = false
  var body: some View {
    HStack(spacing: 8) {
      if checker.waiting {
        Text("任务完成后重启更新").foregroundStyle(.secondary)
      } else if let update = checker.available, !update.preview || previews {
        Button("更新至 v\(update.version)" + (update.preview ? "（预发布版）" : "")) {
          checker.present(update)
        }.buttonStyle(.borderedProminent)
      }
      Menu {
        Button("检查更新…") { checker.check(manual: true) }.disabled(checker.waiting)
        Toggle("自动检查更新", isOn: $automatic)
        Toggle("自动下载正式版并在退出时安装", isOn: Binding(
          get: { automatic && checker.automaticInstall }, set: { checker.automaticInstall = $0 }
        )).disabled(!automatic || !FinderIntegration.installed)
        Toggle("也检查预发布版（手动安装）", isOn: $previews)
        Divider()
        Button("检查访达预览…") { FinderIntegration.showStatus() }
        Button("查看 GitHub 发布页") { NSWorkspace.shared.open(ReleaseFeed.page) }
      } label: {
        Text(checker.checking ? "正在检查…" : "v\(checker.version) · 更新")
      }.fixedSize().help("检查 GitHub 上的 macOS 版本。照片和视频仅在本机处理。")
    }
  }
}
