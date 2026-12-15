import Foundation

/// Read only public GitHub releases. Bare Git tags and drafts aren't updates.
struct ReleaseFeed {
  static let page = URL(string: "https://github.com/Congfeilee/LivePhotoArchive/releases")!
  static let endpoint = URL(
    string: "https://api.github.com/repos/Congfeilee/LivePhotoArchive/releases?per_page=100")!

  struct Release: Decodable {
    struct Asset: Decodable {
      let name: String
      let state: String
      let size: Int
    }
    let tag_name: String
    let draft: Bool
    let prerelease: Bool
    let assets: [Asset]
  }

  struct Update: Codable, Equatable {
    let version: String
    let preview: Bool
    var hasAppcast = false
    var appcast: URL {
      page.appendingPathComponent("download/v\(version)/macOS-arm64.xml")
    }
    var notes: URL { page.appendingPathComponent("tag/v\(version)") }
    var download: URL {
      page.appendingPathComponent("download/v\(version)/\(ReleaseFeed.filename(version))")
    }
  }

  private static func filename(_ version: String) -> String {
    "LivePhotoArchive-\(version)-macOS-arm64.dmg"
  }

  static func parts(_ version: String) -> [Int]? {
    let fields = version.split(separator: ".", omittingEmptySubsequences: false)
    let numbers = fields.compactMap { Int($0) }
    guard fields.count == 3, numbers.count == 3, numbers.allSatisfy({ $0 >= 0 }),
      numbers.map(String.init).joined(separator: ".") == version
    else { return nil }
    return numbers
  }

  static func latest(_ data: Data, current: String, includePreviews: Bool = true) throws -> Update? {
    guard let local = parts(current) else { throw URLError(.cannotParseResponse) }
    let releases = try JSONDecoder().decode([Release].self, from: data)
    var highest = local
    var update: Update?
    for release in releases where !release.draft && release.tag_name.hasPrefix("v") {
      let version = String(release.tag_name.dropFirst())
      guard includePreviews || !release.prerelease,
        let remote = parts(version), highest.lexicographicallyPrecedes(remote),
        release.assets.contains(where: {
          $0.name == filename(version) && $0.state == "uploaded" && $0.size > 0
        })
      else { continue }
      highest = remote
      let hasAppcast = release.assets.contains {
        $0.name == "macOS-arm64.xml" && $0.state == "uploaded" && $0.size > 0
      }
      update = Update(version: version, preview: release.prerelease, hasAppcast: hasAppcast)
    }
    return update
  }

  static func fetch(current: String, includePreviews: Bool = true) async throws -> Update? {
    var request = URLRequest(
      url: endpoint, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 12)
    request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
    request.setValue("LivePhotoArchive", forHTTPHeaderField: "User-Agent")
    let session = URLSession(configuration: .ephemeral)
    defer { session.finishTasksAndInvalidate() }
    let (data, response) = try await session.data(for: request)
    guard let http = response as? HTTPURLResponse, http.statusCode == 200,
      http.url?.host == endpoint.host
    else { throw URLError(.badServerResponse) }
    return try latest(data, current: current, includePreviews: includePreviews)
  }
}
