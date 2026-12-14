namespace LivePhotoArchive.Core;

public enum RestoreLayout { Flat, Camera }

public static class ArchiveRestorer
{
    public static string[] Restore(string archivePath, string outputDirectory, RestoreLayout layout, CancellationToken token = default)
    {
        string output = NormalizeCameraRoot(Path.GetFullPath(outputDirectory), layout);
        if (System.IO.Directory.Exists(archivePath) && SameOrNested(archivePath, output)) throw new IOException("输出文件夹不能与输入文件夹相同或互相嵌套。");
        System.IO.Directory.CreateDirectory(output);
        string scratch = Path.Combine(Path.GetTempPath(), "LivePhotoArchive-restore-" + Guid.NewGuid().ToString("N"));
        var created = new List<string>();
        try
        {
            System.IO.Directory.CreateDirectory(scratch);
            using (var archive = Archive.Open(archivePath, token))
            {
                string p = Path.Combine(scratch, "photo" + Path.GetExtension(archive.Photo.OriginalName));
                string v = Path.Combine(scratch, "video" + Path.GetExtension(archive.Video.OriginalName));
                using (var ps = new FileStream(p, FileMode.CreateNew, FileAccess.Write))
                using (var vs = new FileStream(v, FileMode.CreateNew, FileAccess.Write)) archive.VerifyOriginals(ps, vs, token);
                var check = BatchEngine.Scan(scratch, token);
                if (check.Pairs.Count != 1 || !check.Pairs[0].ContentIdentifier.Equals(archive.ContentIdentifier, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("归档内照片、视频标识或 still-image-time 校验失败，未导出。");
                string photoName, videoName;
                if (layout == RestoreLayout.Flat)
                {
                    var stem = SafeName(Path.GetFileNameWithoutExtension(archive.Photo.OriginalName));
                    int n = 1;
                    do { var suffix = n == 1 ? "" : $" ({n})"; photoName = stem + suffix + Path.GetExtension(archive.Photo.OriginalName); videoName = stem + suffix + Path.GetExtension(archive.Video.OriginalName); n++; }
                    while (File.Exists(Path.Combine(output, photoName)) || File.Exists(Path.Combine(output, videoName)) ||
                           string.Equals(photoName, videoName, StringComparison.OrdinalIgnoreCase));
                }
                else
                {
                    int index = NextCameraIndex(output);
                    photoName = $"IMG_{index:0000}" + Path.GetExtension(archive.Photo.OriginalName);
                    videoName = $"IMG_{index:0000}" + Path.GetExtension(archive.Video.OriginalName);
                }
                CopyVerified(p, Path.Combine(output, photoName), archive.Photo.Sha256, token, created);
                CopyVerified(v, Path.Combine(output, videoName), archive.Video.Sha256, token, created);
            }
            return created.ToArray();
        }
        catch { foreach (var path in created) try { File.Delete(path); } catch { } throw; }
        finally { try { System.IO.Directory.Delete(scratch, true); } catch { } }
    }

    public static string RestoreStandalone(string sourcePath, string outputDirectory, CancellationToken token = default)
    {
        string output = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(output);
        int index = NextCameraIndex(output);
        string target = Path.Combine(output, $"IMG_{index:0000}" + Path.GetExtension(sourcePath));
        var info = new FileInfo(sourcePath); var beforeLength = info.Length; var beforeWrite = info.LastWriteTimeUtc;
        using var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.SequentialScan);
        using var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, FileOptions.SequentialScan);
        using var sourceHash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        using var outputHash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        try
        {
            var buffer = new byte[131072]; int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0) { token.ThrowIfCancellationRequested(); destination.Write(buffer, 0, read); sourceHash.AppendData(buffer, 0, read); outputHash.AppendData(buffer, 0, read); }
            destination.Flush(true);
            var after = new FileInfo(sourcePath);
            if (input.Length != beforeLength || after.Length != beforeLength || after.LastWriteTimeUtc != beforeWrite ||
                !Compatibility.DigestEquals(sourceHash.GetHashAndReset(), outputHash.GetHashAndReset()))
                throw new IOException("复制期间源文件发生变化或 SHA-256 校验失败。");
            return target;
        }
        catch { try { destination.Dispose(); File.Delete(target); } catch { } throw; }
    }

    public static string NormalizeCameraRoot(string selected, RestoreLayout layout)
    {
        if (layout != RestoreLayout.Camera) return selected;
        var name = Path.GetFileName(selected.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (name.Equals("100CANON", StringComparison.OrdinalIgnoreCase)) return selected;
        if (name.Equals("DCIM", StringComparison.OrdinalIgnoreCase)) return Path.Combine(selected, "100CANON");
        return Path.Combine(selected, "DCIM", "100CANON");
    }

    private static int NextCameraIndex(string root)
    {
        for (int n = 1; n <= 9999; n++)
        {
            string stem = $"IMG_{n:0000}";
            bool occupied = System.IO.Directory.EnumerateFiles(root).Any(f => Path.GetFileNameWithoutExtension(f).Equals(stem, StringComparison.OrdinalIgnoreCase));
            if (!occupied) return n;
        }
        throw new IOException("相机目录的 IMG_0001–IMG_9999 编号已用完。");
    }

    private static void CopyVerified(string source, string target, string expected, CancellationToken token, List<string> created)
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.SequentialScan);
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, FileOptions.SequentialScan);
        created.Add(target); using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        byte[] buffer = new byte[131072]; int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0) { token.ThrowIfCancellationRequested(); output.Write(buffer, 0, read); sha.AppendData(buffer, 0, read); }
        output.Flush(true);
        if (!Compatibility.Hex(sha.GetHashAndReset()).Equals(expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("导出文件 SHA-256 校验失败。");
    }

    private static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars(); var chars = name.Select(c => invalid.Contains(c) || c is ':' or '/' or '\\' ? '_' : c).ToArray();
        var result = new string(chars).TrimEnd(' ', '.');
        if (string.IsNullOrWhiteSpace(result)) result = "LivePhoto";
        if (new[] { "CON", "PRN", "AUX", "NUL", "COM1", "LPT1" }.Contains(result.Split('.')[0], StringComparer.OrdinalIgnoreCase)) result = "_" + result;
        return result.Length > 120 ? result[..120] : result;
    }

    private static bool SameOrNested(string fileOrDir, string dir)
    {
        string source = Path.GetFullPath(fileOrDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string dest = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return source.StartsWith(dest, StringComparison.OrdinalIgnoreCase) || dest.StartsWith(source, StringComparison.OrdinalIgnoreCase);
    }
}
