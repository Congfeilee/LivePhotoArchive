import Foundation

// Run only against CI-generated archives. Do not access the user's photo library.
@main struct VerifyInterop {
  static func main() async throws {
    for path in CommandLine.arguments.dropFirst() {
      let scratch = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
      defer { try? FileManager.default.removeItem(at: scratch) }
      let pair = try ArchiveIO.extractPair(URL(fileURLWithPath: path), into: scratch)
      guard let id = pair.identifier, MediaEngine.photoID(pair.photo) == id,
        try await MediaEngine.movieID(pair.video) == id,
        await MediaEngine.isNativeLivePhoto(photo: pair.photo, video: pair.video)
      else { throw ArchiveFailure("Windows archive failed PhotoKit verification") }
      print("PASS: " + path)
    }
  }
}
