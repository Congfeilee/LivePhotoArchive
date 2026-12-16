using System.IO.Compression;
#if NETFRAMEWORK
using Writer = LivePhotoArchive.Core.StoreWriter;
#else
using Writer = System.IO.Compression.ZipArchive;
#endif
using System.Security.Cryptography;
using System.Text.Json;

namespace LivePhotoArchive.Core;

public static class ArchiveWriter
{
    private sealed record Item(string Role, string Entry, string OriginalName, string OriginalRelativePath, long ByteCount, string Sha256);
    private sealed record Manifest(string ContentIdentifier, string Format, string PosterEntry, Item[] Resources, int Version);

    public static string Create(PairCandidate pair, string outputDirectory, byte[] posterJpeg, CancellationToken token = default)
        => Write(pair, outputDirectory, posterJpeg, token, null, null);

    public static string ConvertLivp(LivpPair pair, string source, string outputDirectory, byte[] posterJpeg, CancellationToken token)
        => Write(pair.Media, outputDirectory, posterJpeg, token, source, pair.Info);

    private static string Write(PairCandidate pair, string outputDirectory, byte[] posterJpeg, CancellationToken token,
        string? source, LivpInfo? livp)
    {
        if (posterJpeg.Length < 3 || posterJpeg[0] != 0xff || posterJpeg[1] != 0xd8 || posterJpeg[2] != 0xff)
            throw new InvalidDataException("封面必须是 JPEG。");
        string targetDir = Path.GetFullPath(outputDirectory);
        System.IO.Directory.CreateDirectory(targetDir);
        string baseName = SafeBase(Path.GetFileNameWithoutExtension(source ?? pair.Photo.Path));
        string target = Path.Combine(targetDir, baseName + ".livepa");
        for (int suffix = 2; File.Exists(target) || Directory.Exists(target); suffix++) target = Path.Combine(targetDir, $"{baseName} ({suffix}).livepa");
        var photo = Measure(pair.Photo.Path, token); var video = Measure(pair.Video.Path, token);
        var items = new[] {
            new Item("photo", "originals/photo" + Path.GetExtension(pair.Photo.Path), livp?.PhotoName ?? Path.GetFileName(pair.Photo.Path), pair.Photo.RelativePath, photo.Size, photo.Hash),
            new Item("video", "originals/video" + Path.GetExtension(pair.Video.Path), livp?.VideoName ?? Path.GetFileName(pair.Video.Path), pair.Video.RelativePath, video.Size, video.Hash)
        };
        if (photo.Size >= uint.MaxValue || video.Size >= uint.MaxValue || photo.Size + video.Size + posterJpeg.LongLength + 1_048_576L + 4096 >= uint.MaxValue) throw new InvalidDataException("v1 归档必须严格小于 4 GiB。");
        byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(new Manifest(pair.ContentIdentifier, "LivePhotoArchive", "preview/poster.jpg", items, 1), new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        if (manifest.Length > 1024 * 1024 || posterJpeg.Length > 16 * 1024 * 1024) throw new InvalidDataException("清单或封面超出协议限制。");
        bool ownsTarget = false;
        try
        {
            using (var fs = new FileStream(target, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                ownsTarget = true;
#if NETFRAMEWORK
                using var zip = new StoreWriter(fs);
#else
                using var zip = new ZipArchive(fs, ZipArchiveMode.Create, true, System.Text.Encoding.UTF8);
#endif
                AddBytes(zip, "manifest.json", manifest);
                AddBytes(zip, "preview/poster.jpg", posterJpeg);
                AddSource(zip, items[0], pair.Photo.Path, token);
                AddSource(zip, items[1], pair.Video.Path, token);
            }
            token.ThrowIfCancellationRequested();
            using var archive = Archive.Open(target, token);
            string scratch = Path.Combine(Path.GetTempPath(), "LivePhotoArchive-verify-" + Guid.NewGuid().ToString("N"));
            try
            {
                System.IO.Directory.CreateDirectory(scratch);
                string p = Path.Combine(scratch, "p" + Path.GetExtension(pair.Photo.Path));
                string v = Path.Combine(scratch, "v" + Path.GetExtension(pair.Video.Path));
                using (var ps = new FileStream(p, FileMode.CreateNew, FileAccess.Write))
                using (var vs = new FileStream(v, FileMode.CreateNew, FileAccess.Write)) archive.VerifyOriginals(ps, vs, token);
                var rescanned = BatchEngine.Scan(scratch, token);
                if (rescanned.Pairs.Count != 1 || !rescanned.Pairs[0].ContentIdentifier.Equals(pair.ContentIdentifier, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("写入后的原始媒体关联验证失败。");
            }
            finally { try { System.IO.Directory.Delete(scratch, true); } catch { } }
            return target;
        }
        catch { if (ownsTarget) try { File.Delete(target); } catch { } throw; }
    }

    private static string SafeBase(string name)
    {
        var invalid = Path.GetInvalidFileNameChars(); var chars = name.Select(c => invalid.Contains(c) || c is ':' or '/' or '\\' ? '_' : c).ToArray();
        var result = new string(chars).TrimEnd(' ', '.');
        if (string.IsNullOrWhiteSpace(result)) result = "LivePhoto";
        if (new[] { "CON", "PRN", "AUX", "NUL", "COM1", "LPT1" }.Contains(result.Split('.')[0], StringComparer.OrdinalIgnoreCase)) result = "_" + result;
        return result.Length > 120 ? result[..120] : result;
    }

    private static (long Size, string Hash) Measure(string path, CancellationToken token)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.SequentialScan);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); var buffer = new byte[131072]; int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0) { token.ThrowIfCancellationRequested(); sha.AppendData(buffer, 0, read); }
        return (input.Length, Compatibility.Hex(sha.GetHashAndReset()).ToLowerInvariant());
    }

    private static void AddBytes(Writer zip, string name, byte[] bytes) =>
        WriteEntry(zip, name, output => output.Write(bytes, 0, bytes.Length));

    private static void WriteEntry(Writer zip, string name, Action<Stream> write)
    {
#if NETFRAMEWORK
        zip.Add(name, write);
#else
        using var output = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
        write(output);
#endif
    }

    private static void AddSource(Writer zip, Item item, string source, CancellationToken token) =>
        WriteEntry(zip, item.Entry, output => CopySource(output, item, source, token));

    private static void CopySource(Stream output, Item item, string source, CancellationToken token)
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.SequentialScan);
        if (input.Length != item.ByteCount) throw new IOException("源文件在归档过程中发生变化。");
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[131072]; int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        { token.ThrowIfCancellationRequested(); output.Write(buffer, 0, read); sha.AppendData(buffer, 0, read); }
        if (!Compatibility.Hex(sha.GetHashAndReset()).ToLowerInvariant().Equals(item.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new IOException("源文件在归档过程中发生变化。");
    }
}
