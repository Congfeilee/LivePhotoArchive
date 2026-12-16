import AppKit
import CoreServices
import UniformTypeIdentifiers

/// Only refresh a copy installed in an Applications folder. A DMG or a development
/// build should never replace the registered copy during a preview or test run.
enum FinderIntegration {
  private static let app = Bundle.main.bundleURL.resolvingSymlinksInPath()
  private static let extensions = ["LivePhotoPreview", "LivePhotoThumbnail"]

  static var installed: Bool {
    FileManager.default.urls(for: .applicationDirectory, in: [.localDomainMask, .userDomainMask])
      .contains { app.deletingLastPathComponent().path == $0.resolvingSymlinksInPath().path }
  }

  static func refreshAfterInstall() {
    guard installed else { return }
    let key = "finderRegistration"
    let stamp =
      ["CFBundleShortVersionString", "CFBundleVersion"].compactMap {
        Bundle.main.object(forInfoDictionaryKey: $0) as? String
      }.joined(separator: "-") + app.path
    guard UserDefaults.standard.string(forKey: key) != stamp else { return }
    if LSRegisterURL(app as CFURL, true) == noErr {
      UserDefaults.standard.set(stamp, forKey: key)
    }
  }

  // Ask for the selected plug-in, not all installed versions. Never override
  // a user's enable/disable preference or remove another app's registrations.
  private static func status(_ name: String) -> String {
    guard let identifier = Bundle.main.bundleIdentifier,
      let url = Bundle.main.builtInPlugInsURL?.appendingPathComponent(name + ".appex"),
      FileManager.default.fileExists(atPath: url.path)
    else { return "缺少扩展，请重新安装" }
    let process = Process()
    process.executableURL = URL(fileURLWithPath: "/usr/bin/pluginkit")
    process.arguments = ["-m", "-v", "-i", identifier + "." + name]
    let pipe = Pipe()
    process.standardOutput = pipe
    process.standardError = FileHandle.nullDevice
    do { try process.run() } catch { return "无法查询" }
    let output = String(decoding: pipe.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self)
    process.waitUntilExit()
    guard process.terminationStatus == 0 else { return "无法查询" }
    guard let record = output.split(separator: "\n").first(where: { $0.contains(identifier) })
    else { return "未检测到，请检查系统扩展设置" }
    if record.trimmingCharacters(in: .whitespaces).hasPrefix("-") { return "已停用" }
    return record.contains(url.path) ? "已登记此副本" : "系统选中了其他副本"
  }

  @MainActor static func showStatus() {
    let alert = NSAlert()
    alert.messageText = "访达预览 · v\(UpdateChecker.shared.version)"
    alert.addButton(withTitle: "好")
    alert.addButton(withTitle: "在访达中显示此 App")
    let tip = "如需固定图标，右键点按程序坞里的「实况照片归档」，选择「选项」→「在程序坞中保留」。"
    guard installed else {
      alert.informativeText = "当前运行位置：\(app.path)\n\n请退出此副本，将 App 拖入「应用程序」，推出安装镜像后从那里启动。\n\n\(tip)"
      if alert.runModal() == .alertSecondButtonReturn {
        NSWorkspace.shared.activateFileViewerSelecting([app])
      }
      return
    }
    Task {
      let report = await Task.detached(priority: .userInitiated) {
        let refreshed = LSRegisterURL(app as CFURL, true) == noErr
        let declared = UTType(filenameExtension: ArchiveIO.extensionName)?.identifier == ArchiveIO.typeIdentifier
        let livp = UTType(filenameExtension: ArchiveIO.livpExtension)
        let imported = livp?.identifier == ArchiveIO.livpTypeIdentifier
          ? "已识别" : (livp?.isDeclared == true ? "系统使用其他类型，可通过「打开方式」选择此 App" : "未确认")
        let type = refreshed && declared ? "已识别" : "未确认，请重新打开应用"
        return
          ([".livepa 文件类型　\(type)", ".livp 文件类型　\(imported)"]
          + zip(["空格预览", "缩略图"], extensions).map {
            "\($0.0)　\(status($0.1))"
          }).joined(separator: "\n")
      }.value
      alert.informativeText =
        "\(app.path)\n\n\(report)\n\n请选中 .livepa 或 .livp 按空格验证。若仍显示旧版，关闭预览并推出旧镜像，检查「系统设置」中的「快速查看」扩展。\n\n\(tip)"
      if alert.runModal() == .alertSecondButtonReturn {
        NSWorkspace.shared.activateFileViewerSelecting([app])
      }
    }
  }
}
