import AppKit
import SwiftUI
import UniformTypeIdentifiers

// AppKit distinguishes an ordinary launch from a Finder open-documents event.
// No SwiftUI WindowGroup is created just to receive a document URL.
@main @MainActor final class LivePhotoArchiveApp: NSObject, NSApplicationDelegate {
  private var workspace: NSWindow?
  private var model = WorkspaceModel()
  static func main() {
    let app = NSApplication.shared
    let delegate = LivePhotoArchiveApp()
    app.delegate = delegate
    app.setActivationPolicy(.regular)
    withExtendedLifetime(delegate) { app.run() }
  }
  func applicationWillFinishLaunching(_ notification: Notification) {
    UpdateChecker.shared.workspace = model
    let menu = NSMenu()
    func submenu(_ title: String) -> NSMenu {
      let entry = NSMenuItem()
      menu.addItem(entry)
      let sub = NSMenu(title: title)
      entry.submenu = sub
      return sub
    }
    let main = submenu("实况照片归档")
    main.addItem(
      withTitle: "关于实况照片归档", action: #selector(NSApplication.orderFrontStandardAboutPanel(_:)),
      keyEquivalent: "")
    main.addItem(withTitle: "检查更新…", action: #selector(checkForUpdates), keyEquivalent: "").target =
      self
    main.addItem(withTitle: "检查访达预览…", action: #selector(checkFinder), keyEquivalent: "").target = self
    main.addItem(.separator())
    main.addItem(
      withTitle: "隐藏实况照片归档", action: #selector(NSApplication.hide(_:)), keyEquivalent: "h")
    main.addItem(
      withTitle: "退出实况照片归档", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
    let file = submenu("文件")
    file.addItem(withTitle: "显示归档工具", action: #selector(showWorkspace), keyEquivalent: "n").target =
      self
    file.addItem(withTitle: "打开文件…", action: #selector(openDocumentPanel), keyEquivalent: "o")
      .target = self
    file.addItem(
      withTitle: "关闭窗口", action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w")
    let edit = submenu("编辑")
    for (title, action, key) in [
      ("撤销", "undo:", "z"), ("剪切", "cut:", "x"), ("复制", "copy:", "c"), ("粘贴", "paste:", "v"),
      ("全选", "selectAll:", "a"),
    ] {
      edit.addItem(withTitle: title, action: Selector(action), keyEquivalent: key)
    }
    let windows = submenu("窗口")
    windows.addItem(
      withTitle: "最小化", action: #selector(NSWindow.performMiniaturize(_:)), keyEquivalent: "m")
    windows.addItem(withTitle: "缩放", action: #selector(NSWindow.performZoom(_:)), keyEquivalent: "")
    NSApp.windowsMenu = windows
    NSApp.mainMenu = menu
  }
  func applicationShouldOpenUntitledFile(_ sender: NSApplication) -> Bool {
    !PreviewWindow.hasOpenPreview
  }
  func applicationOpenUntitledFile(_ sender: NSApplication) -> Bool {
    if !PreviewWindow.hasOpenPreview { showWorkspace() }
    return true
  }
  func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool
  {
    // A second activation can arrive just after Finder's open-documents event.
    // Never bring the batch window in front of an existing preview.
    if PreviewWindow.hasOpenPreview { return false }
    showWorkspace()
    return false
  }
  func application(_ application: NSApplication, open urls: [URL]) {
    for url in urls where url.isFileURL { PreviewWindow.open(url) }
  }
  func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
    guard model.busy else { return .terminateNow }
    if let job = model.job {
      Task {
        await job.value
        sender.reply(toApplicationShouldTerminate: !model.busy)
      }
      return .terminateLater
    }
    return .terminateCancel
  }
  func applicationDidFinishLaunching(_ notification: Notification) {
    FinderIntegration.refreshAfterInstall()
  }
  @objc private func checkFinder() { FinderIntegration.showStatus() }
  @objc private func checkForUpdates() { UpdateChecker.shared.check(manual: true) }
  @objc private func openDocumentPanel() { model.openFile() }
  @objc private func showWorkspace() {
    if workspace == nil {
      let window = MediaWindow(
        contentRect: NSRect(x: 0, y: 0, width: 1120, height: 780),
        styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered,
        defer: false)
      window.title = "实况照片归档"
      window.isReleasedWhenClosed = false
      window.isRestorable = false
      window.contentView = NSHostingView(rootView: ContentView(model: model))
      window.center()
      workspace = window
    }
    workspace?.makeKeyAndOrderFront(nil)
    UpdateChecker.shared.check(manual: false)
  }
}
