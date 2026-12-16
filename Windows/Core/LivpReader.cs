using System.IO.Compression;
using System.Security.Cryptography;

namespace LivePhotoArchive.Core;

public sealed record LivpInfo(string PhotoName, string VideoName, string Identifier, string SourceHash);

// Only this short-lived object holds extracted media. No member name is used as a filesystem path.
public sealed class LivpPair : IDisposable
{
    private readonly string scratch = Path.Combine(Path.GetTempPath(), "LivePA-pair-" + Guid.NewGuid().ToString("N"));
    internal LivpPair() => Directory.CreateDirectory(scratch);
    public LivpInfo Info { get; internal set; } = null!;
    public PairCandidate Media { get; internal set; } = null!;
    internal string PhotoHash { get; set; } = "";
    internal string VideoHash { get; set; } = "";
    internal string PathFor(string role, string name) => Path.Combine(scratch, role + Path.GetExtension(name));
    public void Dispose()
    {
        if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
    }
}

public sealed class LivpReader
{
    private readonly Stream input;
    private readonly Entry photo, video;
    public static bool IsLivp(string path) => string.Equals(Path.GetExtension(path), ".livp", StringComparison.OrdinalIgnoreCase);
    public string MovieExtension => Path.GetExtension(video.Name).ToLowerInvariant();
    public LivpReader(Stream stream) : this(stream, StoredZip.Read(stream, livp: true)) { }
    internal LivpReader(Stream stream, Dictionary<string, Entry> entries)
    {
        input = stream;
        photo = Find(64, ".jpg", ".jpeg", ".heic", ".heif");
        video = Find(512, ".mov", ".mp4");
        Entry Find(int mb, params string[] extensions)
        {
            var item = entries.Values.FirstOrDefault(x => extensions.Contains(Path.GetExtension(x.Name), StringComparer.OrdinalIgnoreCase));
            if (item == null || item.Size == 0 || item.StoredSize == 0 || item.Size > mb * 1048576 || item.StoredSize > (mb + 1) * 1048576)
                throw new InvalidDataException("LIVP 资源类型或大小不受支持。需要一张 JPEG/HEIC/HEIF 和一段 MOV/MP4。");
            return item;
        }
    }

    // Preview checks the bytes it displays, but never implies a validated Apple media pair.
    public byte[] ReadPhoto(CancellationToken token)
    {
        var data = new byte[photo.Size];
        using var dest = new MemoryStream(data);
        Copy(photo, dest, token);
        return data;
    }
    public void ReadMovie(Stream target, CancellationToken token) => Copy(video, target, token);

    public static LivpPair Validate(string path, CancellationToken token, LivpInfo? expected = null)
    {
        token.ThrowIfCancellationRequested();
        if (!IsLivp(path)) throw new InvalidDataException("请选择 .livp 文件。");
        using var file = File.OpenRead(path);
        var reader = new LivpReader(file);
        // Hash the whole container, including comments, under the same read lock as extraction.
        file.Position = 0;
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[131072];
        int n;
        while ((n = file.Read(buffer, 0, buffer.Length)) != 0)
        {
            token.ThrowIfCancellationRequested();
            digest.AppendData(buffer, 0, n);
        }
        string hash = Compatibility.Hex(digest.GetHashAndReset());
        if (expected != null && expected.SourceHash != hash) throw new IOException("LIVP 在扫描后已变化，请重新扫描。");
        var pair = new LivpPair();
        try
        {
            string p = pair.PathFor("photo", reader.photo.Name), v = pair.PathFor("video", reader.video.Name);
            using (var output = File.Open(p, FileMode.CreateNew, FileAccess.Write)) pair.PhotoHash = reader.Copy(reader.photo, output, token);
            using (var output = File.Open(v, FileMode.CreateNew, FileAccess.Write)) pair.VideoHash = reader.Copy(reader.video, output, token);
            var (photoId, photoNote) = BatchEngine.ReadMetadata(p, "photo");
            var (videoId, videoNote) = BatchEngine.ReadMetadata(v, "video");
            if (photoId == null || photoId != videoId || (expected != null && expected.Identifier != photoId))
                throw new InvalidDataException("照片和视频的关联标识不匹配或无法验证。" + photoNote + videoNote);
            pair.Info = new(reader.photo.Name, reader.video.Name, photoId, hash);
            pair.Media = new(new(p, reader.photo.Name, "photo", photoId, ""), new(v, reader.video.Name, "video", videoId, ""), photoId);
            return pair;
        }
        catch { pair.Dispose(); throw; }
    }

    private string Copy(Entry entry, Stream output, CancellationToken token)
    {
        input.Position = entry.Offset;
        using var slice = new Slice(input, entry.StoredSize, token);
        using var inflater = entry.Method == 8 ? new DeflateStream(slice, CompressionMode.Decompress, true) : null;
        Stream source = inflater ?? (Stream)slice;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        uint crc = uint.MaxValue;
        var buffer = new byte[131072];
        long remaining = entry.Size;
        while (remaining > 0)
        {
            token.ThrowIfCancellationRequested();
            int n = source.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
            if (n == 0) throw new InvalidDataException("LIVP 媒体数据不完整。");
            crc = Archive.UpdateCrc(crc, buffer.AsSpan(0, n));
            sha.AppendData(buffer, 0, n);
            output.Write(buffer, 0, n);
            remaining -= n;
        }
        if ((inflater != null && inflater.ReadByte() != -1) || slice.Remaining != 0 || ~crc != entry.Crc)
            throw new InvalidDataException("LIVP 资源长度或 CRC32 校验失败。");
        return Compatibility.Hex(sha.GetHashAndReset());
    }

    // DeflateStream must not read the next ZIP member. Asking for more input before the
    // DEFLATE terminator is an error, even on runtimes that accept a truncated stream.
    private sealed class Slice(Stream source, long length, CancellationToken token) : Stream
    {
        public long Remaining { get; private set; } = length;
        public override int Read(byte[] buffer, int offset, int count)
        {
            token.ThrowIfCancellationRequested();
            if (count == 0) return 0;
            int n = source.Read(buffer, offset, (int)Math.Min(Remaining, count));
            if (n == 0) throw new EndOfStreamException("LIVP 的压缩数据不完整。");
            Remaining -= n;
            return n;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
