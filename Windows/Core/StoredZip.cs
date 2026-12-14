using System.Text;

namespace LivePhotoArchive.Core;

internal sealed record Entry(string Name, uint Size, uint Crc, long Offset);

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

    public static Dictionary<string, Entry> Read(Stream file)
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
        Require(count == 4, "v1 必须恰好包含清单、封面、照片与视频四项。");
        var ranges = new List<(long Start, long End)>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        file.Position = directory;
        for (int i = 0; i < count; i++)
        {
            Require(reader.ReadUInt32() == 0x02014b50);
            reader.ReadUInt16(); // creator
            var central = Header(reader);
            int comment = reader.ReadUInt16();
            Require(reader.ReadUInt16() == 0, "不支持分卷归档。");
            reader.ReadUInt16(); // internal attributes
            uint attributes = reader.ReadUInt32();
            Require((attributes & 0x10) == 0 && (attributes >> 28) is not (4 or 10), "不支持目录或链接条目。");
            long localOffset = reader.ReadUInt32();
            var name = NameAndExtra(reader, central);
            Require(Safe(name) && names.Add(name), "归档条目路径无效或重名。");
            long next = file.Position + comment;
            Require(next <= directory + length && localOffset + 30 <= directory);
            file.Position = localOffset;
            Require(reader.ReadUInt32() == 0x04034b50);
            var local = Header(reader);
            Require(local with { Extra = central.Extra } == central && NameAndExtra(reader, local) == name,
                    "ZIP 本地头与中央目录不一致。");
            Require(file.Position + local.Size <= directory);
            entries.Add(name, new(name, local.Size, local.Crc, file.Position));
            ranges.Add((localOffset, file.Position + local.Size));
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

    private readonly record struct Fields(ushort Version, ushort Flags, uint Crc, uint Size, ushort NameLength, ushort Extra);

    private static Fields Header(BinaryReader reader)
    {
        ushort version = reader.ReadUInt16(), flags = reader.ReadUInt16();
        Require(version < 45 && (flags & ~0x800) == 0 && reader.ReadUInt16() == 0,
                "仅支持未加密、无数据描述符的单卷 STORE 归档，不支持 ZIP64。");
        reader.ReadUInt32(); // timestamp
        uint crc = reader.ReadUInt32(), size = reader.ReadUInt32();
        Require(size == reader.ReadUInt32() && size < uint.MaxValue, "ZIP 资源长度不一致。");
        return new(version, flags, crc, size, reader.ReadUInt16(), reader.ReadUInt16());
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
