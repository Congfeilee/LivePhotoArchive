using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LivePhotoArchive.Imaging;

// WIC handles JPEG and installed HEIF codecs. Read dimensions before materializing pixels.
internal static class StillImage
{
    internal static BitmapSource Decode(Stream source, CancellationToken token, int limit = 2048)
    {
        token.ThrowIfCancellationRequested();
        var decoder = BitmapDecoder.Create(source, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
        if (decoder.Frames.Count == 0) throw new InvalidDataException("Windows 图片解码器无法读取封面原图。");
        var frame = decoder.Frames[0];
        if (frame.PixelWidth <= 0 || frame.PixelHeight <= 0 || (long)frame.PixelWidth * frame.PixelHeight > 100_000_000)
            throw new InvalidDataException("图片尺寸超出封面处理上限。");
        int orientation = 1;
        if (decoder is JpegBitmapDecoder && frame.Metadata is BitmapMetadata metadata &&
            metadata.GetQuery("/app1/ifd/{ushort=274}") is ushort value) orientation = value;
        double scale = Math.Min(1d, (double)limit / Math.Max(frame.PixelWidth, frame.PixelHeight));
        var transform = new TransformGroup();
        transform.Children.Add(new ScaleTransform(orientation is 2 or 5 or 7 ? -scale : scale, orientation == 4 ? -scale : scale));
        int angle = orientation switch { 3 => 180, 5 or 8 => 270, 6 or 7 => 90, _ => 0 };
        if (angle != 0) transform.Children.Add(new RotateTransform(angle));
        BitmapSource image = scale < 1 || orientation != 1 ? new TransformedBitmap(frame, transform) : frame;
        token.ThrowIfCancellationRequested();
        var frozen = new WriteableBitmap(image);
        frozen.Freeze();
        return frozen;
    }
}
