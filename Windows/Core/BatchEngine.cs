using System.Security.Cryptography;
using System.Text.Json;
using MetadataExtractor;
using MetadataExtractor.Formats.QuickTime;

namespace LivePhotoArchive.Core;

public sealed record MediaCandidate(string Path, string RelativePath, string Kind, string? ContentIdentifier, string Note, LivpInfo? Livp = null);
public sealed record PairCandidate(MediaCandidate Photo, MediaCandidate Video, string ContentIdentifier);
public sealed record ScanResult(string Root, IReadOnlyList<MediaCandidate> Files, IReadOnlyList<PairCandidate> Pairs,
    IReadOnlyList<string> Warnings, int IgnoredCount, int SkippedFolders);
public sealed record OperationEntry(string[] Sources, string[] Outputs, string Action, string? Error, string? Verification = null);
public sealed record OperationReport(int Version, DateTimeOffset StartedAt, string Mode, string InputRoot,
    string OutputRoot, string[] Warnings, OperationEntry[] Entries, bool Cancelled);

public static class BatchEngine
{
    private static readonly HashSet<string> IgnoredFiles = new(StringComparer.OrdinalIgnoreCase)
        { ".DS_Store", "Thumbs.db", "ehthumbs.db", "ehthumbs_vista.db", "desktop.ini" };
    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
        { ".Spotlight-V100", ".Trashes", ".fseventsd", "__MACOSX", "$RECYCLE.BIN", "System Volume Information" };
    private static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase)
        { ".heic", ".heif", ".jpg", ".jpeg", ".png", ".tif", ".tiff", ".dng" };
    private static readonly HashSet<string> Movies = new(StringComparer.OrdinalIgnoreCase)
        { ".mov", ".mp4", ".m4v" };

    public static ScanResult Scan(string root, CancellationToken token = default, bool includeChildFolders = false)
    {
        root = Path.GetFullPath(root);
        if (!System.IO.Directory.Exists(root)) throw new DirectoryNotFoundException("输入文件夹不存在。");
        var rootInfo = new DirectoryInfo(root);
        if ((rootInfo.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("输入根目录不能是符号链接或目录联接。");
        var paths = new List<string>(); var warnings = new List<string>(); var ignored = 0;
        var childFolders = new List<string>();
        int skippedFolders = 0;
        CollectFiles(root, includeChildFolders);
        foreach (var folder in childFolders) CollectFiles(folder, false);

        void CollectFiles(string directory, bool collectChildren)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                foreach (var child in new DirectoryInfo(directory).EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly))
                {
                    token.ThrowIfCancellationRequested();
                    bool isDirectory = child is DirectoryInfo;
                    if ((isDirectory ? IgnoredDirectories : IgnoredFiles).Contains(child.Name)) { ignored++; continue; }
                    if ((child.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        ignored++;
                        warnings.Add($"已跳过链接或联接：{Relative(child.FullName, root)}");
                        continue;
                    }
                    if (isDirectory)
                    {
                        if (collectChildren) childFolders.Add(child.FullName);
                        else skippedFolders++;
                        continue;
                    }
                    if (IsAppleDouble(child.FullName, child.Name)) { ignored++; continue; }
                    paths.Add(child.FullName);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { warnings.Add($"无法读取目录 {Relative(directory, root)}：{ex.Message}"); }
        }

        var candidates = new List<MediaCandidate>();
        foreach (var path in paths.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested(); var ext = Path.GetExtension(path);
            string kind = Images.Contains(ext) ? "photo" : Movies.Contains(ext) ? "video" : "other";
            string? id = null; string note = "";
            if (LivpReader.IsLivp(path))
            {
                var relative = Relative(path, root);
                try
                {
                    using var pair = LivpReader.Validate(path, token);
                    candidates.Add(new(path, relative, "livp", pair.Info.Identifier, "LIVP · 元数据验证通过", pair.Info));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    note = "LIVP 原样保留：" + ex.Message;
                    warnings.Add($"{relative}：{note}");
                    candidates.Add(new(path, relative, "other", null, note));
                }
                continue;
            }
            if (kind is "photo" or "video")
            {
                try { (id, note) = ReadMetadata(path, kind); }
                catch (Exception ex) when (ex is ImageProcessingException or InvalidDataException or MetadataException
                    or IOException or UnauthorizedAccessException or ArgumentException)
                {
                    id = null;
                    note = ex is IOException or UnauthorizedAccessException
                        ? "无法读取媒体元数据，将尝试保留原件。"
                        : "无法识别媒体格式或元数据，作为未配对文件保留。";
                    warnings.Add($"{Relative(path, root)}：{note}");
                }
            }
            candidates.Add(new(path, Relative(path, root), kind, id, note));
        }
        // Identifiers are normalized above. Each AirDrop folder is an independent pairing scope.
        var groups = candidates.Where(c => c.ContentIdentifier != null && c.Livp == null)
            .GroupBy(c => (Folder: Path.GetDirectoryName(c.Path)!, Id: c.ContentIdentifier!));
        var pairs = new List<PairCandidate>();
        foreach (var group in groups)
        {
            var photos = group.Where(c => c.Kind == "photo").ToArray(); var videos = group.Where(c => c.Kind == "video").ToArray();
            if (photos.Length == 1 && videos.Length == 1) pairs.Add(new(photos[0], videos[0], group.Key.Id));
            else warnings.Add($"目录 {Relative(group.Key.Folder, root)} 中的内容标识 {group.Key.Id} 不是唯一的一照片一视频组合，相关文件均保留为独立原件。");
        }
        return new(root, candidates, pairs, warnings, ignored, skippedFolders);
    }

    internal static (string? Id, string Note) ReadMetadata(string path, string kind)
    {
        string? id; string note = "";
        var dirs = ImageMetadataReader.ReadMetadata(path);
        if (kind == "photo")
        {
            var apple = dirs.FirstOrDefault(d => d.Name == "Apple Makernote");
            id = apple?.GetDescription(17)?.Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(id)) note = "缺少 Apple MakerNote key 17，作为未配对文件保留。";
        }
        else
        {
            var videoTrack = dirs.OfType<QuickTimeTrackHeaderDirectory>().Any(d =>
                d.GetDouble(10) > 0 && d.GetDouble(11) > 0);
            var metadata = dirs.FirstOrDefault(d => d.Name == "QuickTime Metadata Header");
            id = metadata?.GetDescription(31)?.Trim().ToUpperInvariant();
            if (!videoTrack) { id = null; note = "未检测到可确认的视频轨道。"; }
            else if (id == null) note = "缺少 QuickTime content identifier，作为未配对文件保留。";
            else if (!HasStillImageTime(path)) { id = null; note = "缺少可确认的 still-image-time 元数据，作为未配对文件保留。"; }
        }
        if (id != null && (id.Length != 36 || !Guid.TryParse(id, out _))) { id = null; note = "实况内容标识格式异常，作为未配对文件保留。"; }
        return (id, note);
    }

    private static bool IsAppleDouble(string path, string name)
    {
        if (!name.StartsWith("._", StringComparison.Ordinal)) return false;
        try
        {
            var magic = new byte[4];
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return stream.Read(magic, 0, 4) == 4 && magic.SequenceEqual(new byte[] { 0, 5, 22, 7 });
        }
        catch { return false; }
    }
    private static bool HasStillImageTime(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.RandomAccess);
        long top = 0;
        while (top + 8 <= stream.Length)
        {
            var (size, type, header) = ReadBox(stream, top, stream.Length);
            if (type == "moov")
            {
                long child = top + header;
                while (child + 8 <= top + size)
                {
                    var (childSize, childType, childHeader) = ReadBox(stream, child, top + size);
                    if (childType == "trak" && ContainsTrackMarker(stream, child + childHeader, child + childSize)) return true;
                    child += childSize;
                }
            }
            top += size;
        }
        return false;
    }

    private static (long Size, string Type, int Header) ReadBox(Stream stream, long position, long limit)
    {
        stream.Position = position; var header = new byte[16]; stream.ReadExactly(header, 0, 8);
        uint shortSize = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0, 4));
        string type = System.Text.Encoding.ASCII.GetString(header, 4, 4);
        long size = shortSize; int headerSize = 8;
        if (shortSize == 1) { stream.ReadExactly(header, 8, 8); size = (long)System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(8, 8)); headerSize = 16; }
        else if (shortSize == 0) size = limit - position;
        if (size < headerSize || position + size > limit) throw new InvalidDataException("QuickTime atom 边界无效。");
        return (size, type, headerSize);
    }

    private static bool ContainsTrackMarker(Stream stream, long start, long end)
    {
        byte[] still = System.Text.Encoding.ASCII.GetBytes("com.apple.quicktime.still-image-time");
        byte[] mdta = System.Text.Encoding.ASCII.GetBytes("mdta");
        byte[] buffer = new byte[65536 + still.Length]; int carry = 0; bool hasStill = false, hasMdta = false;
        stream.Position = start;
        while (stream.Position < end)
        {
            int wanted = (int)Math.Min(65536, end - stream.Position);
            int read = stream.Read(buffer, carry, wanted); if (read == 0) break;
            int length = carry + read; var span = buffer.AsSpan(0, length);
            hasStill |= span.IndexOf(still) >= 0; hasMdta |= span.IndexOf(mdta) >= 0;
            if (hasStill && hasMdta) return true;
            carry = Math.Min(Math.Max(still.Length, mdta.Length) - 1, length);
            Buffer.BlockCopy(buffer, length - carry, buffer, 0, carry);
        }
        return false;
    }
    public static string ReportDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LivePhotoArchive", "Reports");
    public static string SaveReport(OperationReport report)
    {
        try
        {
            System.IO.Directory.CreateDirectory(ReportDirectory);
            string path = Path.Combine(ReportDirectory, $"operation-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");
            File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true })); return path;
        }
        catch { return ""; }
    }
    public static string Relative(string path, string root)
    {
#if NETFRAMEWORK
        string prefix = Path.GetFullPath(root).TrimEnd('\\') + "\\";
        string full = Path.GetFullPath(path);
        if (full.TrimEnd('\\').Equals(prefix.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return ".";
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new IOException("文件不在所选文件夹中。");
        return full.Substring(prefix.Length).Replace('\\', '/');
#else
        return Path.GetRelativePath(root, path).Replace('\\', '/');
#endif
    }
}
