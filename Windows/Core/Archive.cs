using System.Security.Cryptography;
using System.Text.Json;

namespace LivePhotoArchive.Core;

public sealed record Resource(string Role, string Entry, string OriginalName, string OriginalRelativePath,
                              long ByteCount, string Sha256);

// One read-only handle for preview and verification: never reopen a possibly replaced source path.
public sealed class Archive : IDisposable
{
    private const string Manifest = "manifest.json", Poster = "preview/poster.jpg";
    private readonly Stream file;
    private readonly Dictionary<string, Entry> entries;
    public string ContentIdentifier { get; }
    public Resource Photo { get; }
    public Resource Video { get; }
    public byte[] PosterBytes { get; }

    public static Archive Open(string path, CancellationToken token = default)
    {
        if (Path.GetExtension(path).ToLowerInvariant() is not ".livepa")
            throw new InvalidDataException("请选择 .livepa 归档。");
        var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try { return new Archive(stream, token); }
        catch { stream.Dispose(); throw; }
    }

    // The shell supplies a seekable IStream. Borrow it only while reading the container and poster.
    public static byte[] ReadPoster(Stream stream) => new Archive(stream, default).PosterBytes;

    public static byte[] ReadShellImage(Stream stream, out bool isLivp)
    {
        var directory = StoredZip.Read(stream, livp: null);
        isLivp = directory.Count == 2;
        return isLivp ? new LivpReader(stream, directory).ReadPhoto(default)
                      : new Archive(stream, default, directory).PosterBytes;
    }

    private Archive(Stream stream, CancellationToken token, Dictionary<string, Entry>? directory = null)
    {
        file = stream;
        entries = directory ?? StoredZip.Read(file);
        var bytes = ReadSmall(Manifest, 1024 * 1024, token);
        try
        {
            using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("format", out var fmt) ||
                fmt.GetString() != "LivePhotoArchive" || !root.TryGetProperty("version", out var ver))
                throw new InvalidDataException("不是 LivePhotoArchive 归档。");
            if (ver.GetInt32() > 1) throw new InvalidDataException("这是较新版本的归档，请升级查看器。");
            if (ver.GetInt32() != 1 || root.GetProperty("posterEntry").GetString() != Poster ||
                string.IsNullOrWhiteSpace(root.GetProperty("contentIdentifier").GetString())) throw new JsonException();
            ContentIdentifier = root.GetProperty("contentIdentifier").GetString()!;
            var resources = root.GetProperty("resources");
            if (resources.GetArrayLength() != 2) throw new JsonException();
            var options = new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                RespectNullableAnnotations = true,
                RespectRequiredConstructorParameters = true
            };
            var records = resources.Deserialize<Resource[]>(options)!;
            if (records.Any(r => r is null) || records.Count(r => r.Role == "photo") != 1 ||
                records.Count(r => r.Role == "video") != 1) throw new JsonException();
            Photo = records.Single(r => r.Role == "photo");
            Video = records.Single(r => r.Role == "video");
            if (!entries.Keys.ToHashSet().SetEquals([Manifest, Poster, Photo.Entry, Video.Entry])) throw new JsonException();
            foreach (var r in records)
            {
                if (!StoredZip.Safe(r.OriginalName) || r.OriginalName.Contains('/') || !StoredZip.Safe(r.OriginalRelativePath)
                    || r.ByteCount <= 0 || r.ByteCount != entries[r.Entry].Size
                    || r.Sha256.Length != 64 || !r.Sha256.All(Uri.IsHexDigit)) throw new JsonException();
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("清单格式、资源记录或长度不正确。", ex);
        }
        PosterBytes = ReadSmall(Poster, 16 * 1024 * 1024, token);
        if (PosterBytes.Length < 3 || PosterBytes[0] != 255 || PosterBytes[1] != 216 || PosterBytes[2] != 255)
            throw new InvalidDataException("归档封面不是 JPEG。");
    }

    private byte[] ReadSmall(string name, int limit, CancellationToken token)
    {
        if (!entries.TryGetValue(name, out var entry) || entry.Size > limit)
            throw new InvalidDataException($"缺少 {name} 或文件过大。");
        var bytes = new byte[entry.Size];
        using var target = new MemoryStream(bytes);
        Copy(entry, target, null, token);
        return bytes;
    }

    // Destinations are caller-owned scratch streams. Consume only after BOTH checks succeed.
    public void VerifyOriginals(Stream photo, Stream video, CancellationToken token = default)
    {
        Copy(entries[Photo.Entry], photo, Photo.Sha256, token);
        Copy(entries[Video.Entry], video, Video.Sha256, token);
    }

    private void Copy(Entry entry, Stream output, string? expected, CancellationToken token)
    {
        using var sha = expected == null ? null : IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        uint crc = uint.MaxValue;
        file.Position = entry.Offset;
        var buffer = new byte[128 * 1024];
        for (long remaining = entry.Size; remaining > 0;)
        {
            token.ThrowIfCancellationRequested();
            var block = buffer.AsSpan(0, (int)Math.Min(remaining, buffer.Length));
            file.ReadExactly(buffer, 0, block.Length);
            crc = UpdateCrc(crc, block);
            sha?.AppendData(buffer, 0, block.Length);
            output.Write(buffer, 0, block.Length);
            remaining -= block.Length;
        }
        if (~crc != entry.Crc) throw new InvalidDataException($"CRC32 校验失败：{entry.Name}");
        if (sha != null && !Compatibility.Hex(sha.GetHashAndReset()).Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"SHA-256 校验失败：{entry.Name}");
    }

    internal static uint UpdateCrc(uint crc, ReadOnlySpan<byte> block)
    {
        foreach (byte value in block) crc = CrcTable[(byte)(crc ^ value)] ^ (crc >> 8);
        return crc;
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(i =>
    {
        uint value = (uint)i;
        for (int j = 0; j < 8; j++) value = (value >> 1) ^ ((value & 1) != 0 ? 0xedb88320u : 0u);
        return value;
    }).ToArray();

    public void Dispose() => file.Dispose();
}
