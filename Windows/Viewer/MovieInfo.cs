using LivePhotoArchive.Core;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace LivePhotoArchive.Viewer;

// WPF on Windows 11 ignores QuickTime track orientation. Inspect only the video track;
// skip mdat by seeking, and bound both box reads and the total number of boxes visited.
internal sealed class MovieInfo(Stream stream)
{
    private readonly record struct Box(string Type, long Data, long End);
    private int budget = 8192;
    private static InvalidDataException Invalid() => new("MOV 视频轨道异常或不支持此视频格式。");

    private byte[] Read(Box box, int offset, int count)
    {
        if (box.Data + offset + count > box.End) throw Invalid();
        stream.Position = box.Data + offset;
        var bytes = new byte[count];
        stream.ReadExactly(bytes, 0, bytes.Length);
        return bytes;
    }

    private IEnumerable<Box> Children(Box parent, int offset = 0)
    {
        long start = parent.Data + offset;
        while (start + 8 <= parent.End)
        {
            if (--budget < 0) throw Invalid();
            var rest = new Box("", start, parent.End);
            var header = Read(rest, 0, 8);
            long length = BinaryPrimitives.ReadUInt32BigEndian(header);
            int prefix = 8;
            if (length == 0) length = parent.End - start;
            else if (length == 1)
            {
                length = BinaryPrimitives.ReadInt64BigEndian(Read(rest, 8, 8));
                prefix = 16;
            }
            if (length < prefix || length > parent.End - start) throw Invalid();
            yield return new Box(Encoding.ASCII.GetString(header, 4, 4), start + prefix, start + length);
            start += length;
        }
    }

    private Box Find(Box parent, string type) => Children(parent).FirstOrDefault(b => b.Type == type);

    public static void Limit(int width, int height)
    {
        if (width is < 1 or > 8192 || height is < 1 or > 8192 || (long)width * height > 17_000_000)
            throw new InvalidDataException("视频尺寸超出查看器限制。");
    }

    public int ReadRotation()
    {
        var movie = Find(new Box("", 0, stream.Length), "moov");
        foreach (var track in Children(movie).Where(b => b.Type == "trak"))
        {
            var media = Find(track, "mdia");
            var handler = Find(media, "hdlr");
            if (handler == default || !Read(handler, 8, 4).AsSpan().SequenceEqual("vide"u8)) continue;
            var descriptions = Find(Find(Find(media, "minf"), "stbl"), "stsd");
            var formats = Children(descriptions, 8).ToArray();
            if (formats.Length == 0) throw Invalid();
            foreach (var format in formats)
            {
                var size = Read(format, 24, 4);
                Limit(BinaryPrimitives.ReadUInt16BigEndian(size), BinaryPrimitives.ReadUInt16BigEndian(size.AsSpan(2)));
            }
            var header = Find(track, "tkhd");
            int offset = Read(header, 0, 1)[0] switch { 0 => 40, 1 => 52, _ => throw Invalid() };
            var matrix = Read(header, offset, 20);
            int Axis(int pos) => Math.Sign(BinaryPrimitives.ReadInt32BigEndian(matrix.AsSpan(pos)));
            return (Axis(0), Axis(4), Axis(12), Axis(16)) switch
            {
                (1, 0, 0, 1) => 0,
                (0, 1, -1, 0) => 90,
                (-1, 0, 0, -1) => 180,
                (0, -1, 1, 0) => -90,
                _ => throw new InvalidDataException("暂不支持此视频的方向矩阵。")
            };
        }
        throw Invalid();
    }
}
