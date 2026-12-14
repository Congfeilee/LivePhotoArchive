import AVFoundation
import AppKit
import Foundation
import ImageIO
import UniformTypeIdentifiers

// Generate a moving dot with a matching Apple photo ID and timed movie metadata.
enum SyntheticPair {
  static func write(photo: URL, movie: URL) async throws {
    let id = UUID().uuidString
    let w = 480
    let h = 320
    func draw(_ c: CGContext, _ i: Int) {
      c.setFillColor(CGColor(red: 0.05, green: 0.13, blue: 0.25, alpha: 1))
      c.fill(CGRect(x: 0, y: 0, width: w, height: h))
      c.setStrokeColor(CGColor(gray: 1, alpha: 1))
      c.setLineWidth(4)
      c.stroke(CGRect(x: 8, y: 8, width: w - 16, height: h - 16))
      c.setFillColor(CGColor(red: 0.1, green: 0.86, blue: 0.75, alpha: 1))
      c.fillEllipse(in: CGRect(x: 36 + 8 * i, y: 116, width: 88, height: 88))
    }
    let space = CGColorSpaceCreateDeviceRGB()
    let bitmap =
      CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue
    let c = CGContext(
      data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4, space: space,
      bitmapInfo: bitmap)!
    draw(c, 20)
    let meta = [kCGImagePropertyMakerAppleDictionary: ["17": id]]
    let dest = CGImageDestinationCreateWithURL(
      photo as CFURL, UTType.heic.identifier as CFString, 1, nil)!
    CGImageDestinationAddImage(dest, c.makeImage()!, meta as CFDictionary)
    precondition(CGImageDestinationFinalize(dest))
    let writer = try AVAssetWriter(outputURL: movie, fileType: .mov)
    let identifier = AVMutableMetadataItem()
    identifier.identifier = .quickTimeMetadataContentIdentifier
    identifier.value = id as NSString
    identifier.dataType = kCMMetadataBaseDataType_UTF8 as String
    writer.metadata = [identifier]
    let input = AVAssetWriterInput(
      mediaType: .video,
      outputSettings: [
        AVVideoCodecKey: AVVideoCodecType.h264, AVVideoWidthKey: w, AVVideoHeightKey: h,
      ])
    let attr: [String: Any] = [
      kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA,
      kCVPixelBufferWidthKey as String: w, kCVPixelBufferHeightKey as String: h,
    ]
    let adapter = AVAssetWriterInputPixelBufferAdaptor(
      assetWriterInput: input, sourcePixelBufferAttributes: attr)
    writer.add(input)
    let key = "mdta/com.apple.quicktime.still-image-time"
    var desc: CMMetadataFormatDescription?
    let fields = [
      [
        kCMMetadataFormatDescriptionMetadataSpecificationKey_Identifier: key,
        kCMMetadataFormatDescriptionMetadataSpecificationKey_DataType: kCMMetadataBaseDataType_SInt8
          as String,
      ]
    ]
    precondition(
      CMMetadataFormatDescriptionCreateWithMetadataSpecifications(
        allocator: kCFAllocatorDefault, metadataType: kCMMetadataFormatType_Boxed,
        metadataSpecifications: fields as CFArray, formatDescriptionOut: &desc) == 0)
    let timed = AVAssetWriterInput(
      mediaType: .metadata, outputSettings: nil, sourceFormatHint: desc)
    let ma = AVAssetWriterInputMetadataAdaptor(assetWriterInput: timed)
    writer.add(timed)
    precondition(writer.startWriting())
    writer.startSession(atSourceTime: .zero)
    let t = AVMutableMetadataItem()
    t.identifier = AVMetadataIdentifier(rawValue: key)
    t.value = NSNumber(value: Int8(0))
    t.dataType = kCMMetadataBaseDataType_SInt8 as String
    precondition(
      ma.append(
        AVTimedMetadataGroup(
          items: [t],
          timeRange: CMTimeRange(
            start: CMTime(value: 20, timescale: 20), duration: CMTime(value: 1, timescale: 20)))))
    timed.markAsFinished()
    for i in 0...40 {
      while !input.isReadyForMoreMediaData {
        if let error = writer.error { throw error }
        try await Task.sleep(nanoseconds: 2_000_000)
      }
      var pb: CVPixelBuffer?
      CVPixelBufferPoolCreatePixelBuffer(nil, adapter.pixelBufferPool!, &pb)
      let p = pb!
      CVPixelBufferLockBaseAddress(p, [])
      let ctx = CGContext(
        data: CVPixelBufferGetBaseAddress(p), width: w, height: h, bitsPerComponent: 8,
        bytesPerRow: CVPixelBufferGetBytesPerRow(p), space: space, bitmapInfo: bitmap)!
      draw(ctx, i)
      CVPixelBufferUnlockBaseAddress(p, [])
      precondition(adapter.append(p, withPresentationTime: CMTime(value: Int64(i), timescale: 20)))
    }
    input.markAsFinished()
    await writer.finishWriting()
    if let e = writer.error { throw e }
  }
}
