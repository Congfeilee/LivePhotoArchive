using System.Text;

namespace LivePhotoArchive.Core;

internal sealed record Entry(string Name, uint Size, uint Crc, long Offset, uint StoredSize, ushort Method);

// ZipArchive alone does not enforce STORE, final local headers or non-overlapping data.
internal static class StoredZip
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static bool Safe(string? path) => !string.IsNullOrWhiteSpace(path)
        && path!.IndexOfAny(['\\', ':', '\0']) < 0
        && path.Split('/').All(part => part is not ("" or "." or ".."));

    private static void Require(bool valid, string reason = "ZIP 结构损坏或不是 LivePhotoArchive 归档。")
    {
        if (!valid) throw new InvalidDataException(reason);
    }

    public static Dictionary<string, Entry> Read(Stream file, bool? livp = false)
    {
        Require(file.Length is >= 22 and < (1L << 32), "归档长度无效，v1 仅支持小于 4 GiB 的文件。");
        using var reader = new BinaryReader(file, Utf8, leaveOpen: true);
        // The only variable-length field after EOCD is the ZIP comment.
        long start = Math.Max(0, file.Length - 22 - ushort.MaxValue);
        file.Position = start;
        var tail = reader.ReadBytes((int)(file.Length - start));
        int end = tail.Length - 22;
        while (end >= 0 && !(BitConverter.ToUInt32(tail, end) == 0x06054b50 &&
               end + 22 + BitConverter.ToUInt16(tail, end + 20) == tail.Length)) end--;
        Require(end >= 0);
        file.Position = start + end + 4;
        Require(reader.ReadUInt32() == 0, "不支持分卷归档。");
        int count = reader.ReadUInt16();
        Require(count == reader.ReadUInt16() && count is > 0 and < ushort.MaxValue);
        long length = reader.ReadUInt32(), directory = reader.ReadUInt32();
        Require(length <= 16 * 1024 * 1024 && directory + length == start + end, "中央目录异常或使用了 ZIP64。");
        // Only Shell streams have no extension. Never fall back from a malformed LivePA to LIVP.
        bool pair = livp ?? count == 2;
        Require(count == (pair ? 2 : 4), pair ? "LIVP 必须恰好包含一张照片和一个视频。" : "v1 必须恰好包含清单、封面、照片与视频四项。");
        var ranges = new List<(long Start, long End)>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        file.Position = directory;
        for (int i = 0; i < count; i++)
        {
            Require(reader.ReadUInt32() == 0x02014b50);
            reader.ReadUInt16(); // creator
            var central = Header(reader, pair);
            int comment = reader.ReadUInt16();
            Require(reader.ReadUInt16() == 0, "不支持分卷归档。");
            reader.ReadUInt16(); // internal attributes
            uint attributes = reader.ReadUInt32();
            Require((attributes & 0x10) == 0 && (attributes >> 28) is not (4 or 10), "不支持目录或链接条目。");
            if (pair) Require((attributes & 0x400) == 0 && (attributes >> 28) is 0 or 8, "LIVP 只支持普通文件。");
            long localOffset = reader.ReadUInt32();
            var name = NameAndExtra(reader, central);
            Require(Safe(name) && names.Add(name), "归档条目路径无效或重名。");
            if (pair) Require(central.NameLength <= 255 && !name.StartsWith(".", StringComparison.Ordinal) && !name.Contains('/') &&
                name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0, "LIVP 仅接受根目录中的普通媒体文件。");
            long next = file.Position + comment;
            Require(next <= directory + length && localOffset + 30 <= directory);
            file.Position = localOffset;
            Require(reader.ReadUInt32() == 0x04034b50);
            var local = Header(reader, pair);
            Require(local with { Extra = central.Extra } == central && NameAndExtra(reader, local) == name,
                    "ZIP 本地头与中央目录不一致。");
            Require(file.Position + local.StoredSize <= directory);
            entries.Add(name, new(name, local.Size, local.Crc, file.Position, local.StoredSize, local.Method));
            ranges.Add((localOffset, file.Position + local.StoredSize));
            file.Position = next;
        }
        Require(file.Position == directory + length);
        long cursor = 0;
        foreach (var range in ranges.OrderBy(r => r.Start))
        {
            Require(range.Start == cursor, "归档含重叠或未登记的数据。");
            cursor = range.End;
        }
        Require(cursor == directory);
        return entries;
    }

    private readonly record struct Fields(ushort Version, ushort Flags, ushort Method, uint Crc, uint StoredSize, uint Size, ushort NameLength, ushort Extra);

    private static Fields Header(BinaryReader reader, bool pair)
    {
        ushort version = reader.ReadUInt16(), flags = reader.ReadUInt16();
        ushort method = reader.ReadUInt16();
        bool deflate = pair && method == 8;
        Require(version < 45 && (flags & ~(deflate ? 0x806 : 0x800)) == 0 && (method == 0 || deflate),
                "ZIP 压缩方式、加密、数据描述符或 ZIP64 不受支持。");
        reader.ReadUInt32(); // timestamp
        uint crc = reader.ReadUInt32(), stored = reader.ReadUInt32(), size = reader.ReadUInt32();
        Require((deflate || size == stored) && size < uint.MaxValue && stored < uint.MaxValue, "ZIP 资源长度不一致。");
        return new(version, flags, method, crc, stored, size, reader.ReadUInt16(), reader.ReadUInt16());
    }

    private static string NameAndExtra(BinaryReader reader, Fields header)
    {
        string name;
        try { name = Utf8.GetString(reader.ReadBytes(header.NameLength)); }
        catch (DecoderFallbackException ex) { throw new InvalidDataException("条目名不是 UTF-8。", ex); }
        long end = reader.BaseStream.Position + header.Extra;
        while (reader.BaseStream.Position < end)
        {
            Require(end - reader.BaseStream.Position >= 4 && reader.ReadUInt16() != 1, "扩展字段异常或使用了 ZIP64。");
            int length = reader.ReadUInt16();
            reader.BaseStream.Position += length;
        }
        Require(reader.BaseStream.Position == end);
        return name;
    }
}
