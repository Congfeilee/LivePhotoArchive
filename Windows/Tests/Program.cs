using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Windows;
using LivePhotoArchive.Core;
using LivePhotoArchive.Viewer;

internal static partial class Tests
{
    static DirectoryInfo Temp(string prefix) => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N")));
    static int passed;
    static string root = "", work = "";
    static string Fixture => Path.Combine(root, "synthetic.livepa");
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine($"PASS {++passed}: {name}");
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 0) throw new ArgumentException("Tests <handoff/fixtures> [media-directory]");
        if (args.Length >= 2 && args[0] == "--livp-test") return RunLivpTests(args);
        if (args.Length == 4 && args[0] == "--livp-interop") return Interop(args);
        if (args.Length == 3 && args[0] is "--pack-test" or "--restore-test")
        {
            try
            {
                string source = Path.GetFullPath(args[1]), output = Path.GetFullPath(args[2]);
                if (Directory.Exists(output)) throw new IOException("Use a new test directory.");
                if (args[0] == "--pack-test")
                {
                    var pair = BatchEngine.Scan(source).Pairs.Single();
                    ArchiveWriter.Create(pair, output, BatchWindow.CreatePoster(pair.Photo.Path, default));
                }
                else ArchiveRestorer.Restore(source, output, RestoreLayout.Flat);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
        root = Path.GetFullPath(args[0]);
        work = Temp("实况测试 ").FullName;
        try
        {
            Protocol();
            BatchScan();

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Startup += async (_, _) =>
            {
                try { await BatchWindowFlow(); await Viewer(args.ElementAtOrDefault(1)); app.Shutdown(0); }
                catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
            };
            return app.Run();
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { Directory.Delete(work, recursive: true); }
    }

    static string FlatSample(string name)
    {
        var mixed = Path.Combine(root, "mixed");
        var flat = Directory.CreateDirectory(Path.Combine(work, name)).FullName;
        foreach (string relative in new[] { "sub/TEST_001.HEIC", "clip.MOV", "solo.jpg" })
            File.Copy(Path.Combine(mixed, relative), Path.Combine(flat, Path.GetFileName(relative)));
        return flat;
    }

    static void BatchScan()
    {
        var split = Path.Combine(root, "mixed");
        var direct = BatchEngine.Scan(split);
        Check(direct.Files.Count == 2 && direct.Pairs.Count == 0 && direct.SkippedFolders == 1 &&
              direct.Files.All(f => !f.RelativePath.Contains('/')), "default scan stays at the selected level");
        var expanded = BatchEngine.Scan(split, includeChildFolders: true);
        Check(expanded.Files.Count == 3 && expanded.Pairs.Count == 0,
              "one-level scan does not pair across folders even for matching identifiers");
        var mixed = FlatSample("平铺样本");
        var scan = BatchEngine.Scan(mixed);
        Check(scan.Files.Count == 3, "batch scanner finds all ordinary fixture files");
        Check(scan.Pairs.Count == 1 && scan.Pairs[0].Photo.RelativePath == "TEST_001.HEIC" &&
              scan.Pairs[0].Video.RelativePath == "clip.MOV", "same-folder pairing works across different file names");
        Check(scan.Files.Single(f => f.RelativePath == "solo.jpg").ContentIdentifier == null, "unpaired photo retained");
        var posterBytes = BatchWindow.CreatePoster(Path.Combine(mixed, "TEST_001.HEIC"), CancellationToken.None);
        using (var posterStream = new MemoryStream(posterBytes))
        {
            var posterDecoder = System.Windows.Media.Imaging.BitmapDecoder.Create(posterStream, System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            Check(posterBytes.Length <= 16 * 1024 * 1024 && posterDecoder.Frames[0].PixelWidth <= 2048 && posterDecoder.Frames[0].PixelHeight <= 2048,
                "HEIC cover converts to bounded JPEG at quality 90");
        }
        var output = Temp("archive-output ").FullName;
        try
        {
            var made = ArchiveWriter.Create(scan.Pairs[0], output, posterBytes);
            using var created = Archive.Open(made);
            var duplicateArchive = ArchiveWriter.Create(scan.Pairs[0], output, posterBytes);
            Check(Path.GetFileName(duplicateArchive) == "TEST_001 (2).livepa", "archive conflicts are assigned a new name without overwrite");
            using var photo = new MemoryStream(); using var movie = new MemoryStream(); created.VerifyOriginals(photo, movie);
            Check(created.ContentIdentifier == scan.Pairs[0].ContentIdentifier && photo.ToArray().SequenceEqual(File.ReadAllBytes(Path.Combine(mixed, "TEST_001.HEIC"))) &&
                  movie.ToArray().SequenceEqual(File.ReadAllBytes(Path.Combine(mixed, "clip.MOV"))), "new STORE archive verifies original fixture bytes");
        }
        finally { Directory.Delete(output, true); }
        var restore = Temp("restore-flat ").FullName;
        try
        {
            string made = ArchiveWriter.Create(scan.Pairs[0], restore, posterBytes);
            string destination = Temp("restored-files ").FullName;
            try
            {
                var files = ArchiveRestorer.Restore(made, destination, RestoreLayout.Flat);
                Check(files.Length == 2 && File.ReadAllBytes(Path.Combine(destination, "TEST_001.HEIC")).SequenceEqual(File.ReadAllBytes(Path.Combine(mixed, "TEST_001.HEIC"))) &&
                      File.ReadAllBytes(Path.Combine(destination, "TEST_001.MOV")).SequenceEqual(File.ReadAllBytes(Path.Combine(mixed, "clip.MOV"))), "flat restore validates association and preserves original bytes");
                var second = ArchiveRestorer.Restore(made, destination, RestoreLayout.Flat);
                Check(File.Exists(Path.Combine(destination, "TEST_001 (2).HEIC")) && second.Length == 2, "flat restore resolves pair conflicts with a shared suffix");
            }
            finally { Directory.Delete(destination, true); }
            string cameraBase = Temp("camera ").FullName;
            try
            {
                var dcim = Path.Combine(cameraBase, "DCIM", "100CANON"); Directory.CreateDirectory(dcim);
                File.WriteAllText(Path.Combine(dcim, "IMG_0001.aae"), "occupied");
                ArchiveRestorer.Restore(made, Path.Combine(cameraBase, "DCIM"), RestoreLayout.Camera);
                Check(File.Exists(Path.Combine(dcim, "IMG_0002.HEIC")) && File.Exists(Path.Combine(dcim, "IMG_0002.MOV")), "camera restore skips occupied case-insensitive stem");
                string standalone = ArchiveRestorer.RestoreStandalone(Path.Combine(mixed, "solo.jpg"), dcim);
                Check(Path.GetFileName(standalone) == "IMG_0003.jpg", "camera layout assigns the next number to standalone media");
                Check(ArchiveRestorer.NormalizeCameraRoot(cameraBase, RestoreLayout.Camera).EndsWith(Path.Combine("DCIM", "100CANON"), StringComparison.OrdinalIgnoreCase) &&
                      ArchiveRestorer.NormalizeCameraRoot(Path.Combine(cameraBase, "DCIM"), RestoreLayout.Camera).EndsWith("100CANON", StringComparison.OrdinalIgnoreCase), "camera root selections normalize to DCIM/100CANON");
            }
            finally { Directory.Delete(cameraBase, true); }
        }
        finally { Directory.Delete(restore, true); }        var duplicateRoot = Temp("duplicate-id ").FullName;
        try
        {
            File.Copy(Path.Combine(mixed, "TEST_001.HEIC"), Path.Combine(duplicateRoot, "one.HEIC"));
            File.Copy(Path.Combine(mixed, "TEST_001.HEIC"), Path.Combine(duplicateRoot, "two.HEIC"));
            File.Copy(Path.Combine(mixed, "clip.MOV"), Path.Combine(duplicateRoot, "video.MOV"));
            var duplicate = BatchEngine.Scan(duplicateRoot);
            Check(duplicate.Pairs.Count == 0 && duplicate.Warnings.Any(w => w.Contains("不是唯一")), "duplicate content identifiers are not paired");
            var noMarkerPath = Path.Combine(duplicateRoot, "no-marker.MOV");
            var movieBytes = File.ReadAllBytes(Path.Combine(mixed, "clip.MOV"));
            var marker = System.Text.Encoding.ASCII.GetBytes("com.apple.quicktime.still-image-time");
            var markerAt = movieBytes.AsSpan().IndexOf(marker); Array.Clear(movieBytes, markerAt, marker.Length); File.WriteAllBytes(noMarkerPath, movieBytes);
            var noMarker = BatchEngine.Scan(duplicateRoot);
            Check(noMarker.Pairs.Count == 0, "video without a timed still-image marker is never paired");

        }
        finally { Directory.Delete(duplicateRoot, true); }
        var artifactsRoot = Temp("artifact-filter ").FullName;
        try
        {
            File.WriteAllText(Path.Combine(artifactsRoot, ".DS_Store"), "ignored");
            File.WriteAllText(Path.Combine(artifactsRoot, ".user-hidden"), "kept");
            File.WriteAllBytes(Path.Combine(artifactsRoot, "._appledouble"), [0, 5, 22, 7, 1]);
            File.WriteAllText(Path.Combine(artifactsRoot, "._ordinary"), "kept too");
            Directory.CreateDirectory(Path.Combine(artifactsRoot, "$RECYCLE.BIN"));
            File.WriteAllText(Path.Combine(artifactsRoot, "$RECYCLE.BIN", "ignored.txt"), "ignored");
            var filtered = BatchEngine.Scan(artifactsRoot);
            Check(filtered.Files.Count == 2 && filtered.Files.Any(f => f.RelativePath == ".user-hidden") && filtered.Files.Any(f => f.RelativePath == "._ordinary") && filtered.IgnoredCount == 3,
                "known artifacts and valid AppleDouble are filtered while other hidden files remain");
        }
        finally { Directory.Delete(artifactsRoot, true); }
        var large = Directory.CreateDirectory(Path.Combine(work, "大目录")).FullName;
        for (int i = 0; i < 5000; i++) File.WriteAllBytes(Path.Combine(large, $"{i}.txt"), []);
        File.Copy(Path.Combine(mixed, "TEST_001.HEIC"), Path.Combine(large, "photo.HEIC"));
        File.Copy(Path.Combine(mixed, "clip.MOV"), Path.Combine(large, "video.MOV"));
        var largeScan = BatchEngine.Scan(large);
        Check(largeScan.Files.Count == 5002 && largeScan.Pairs.Count == 1, "5002-file directory retains pair and every standalone file");
        var reportOutput = Temp("report-isolation ").FullName;
        var report = new OperationReport(1, DateTimeOffset.UtcNow, "pack", mixed, reportOutput, [], [], false);
        var reportPath = BatchEngine.SaveReport(report);
        Check(!string.IsNullOrWhiteSpace(reportPath) && File.Exists(reportPath) && !Path.GetFullPath(reportPath).StartsWith(Path.GetFullPath(reportOutput), StringComparison.OrdinalIgnoreCase),
            "operation reports are written outside media output");
        File.Delete(reportPath); Directory.Delete(reportOutput, true);
    }
    static string Repack(string name, Action<JsonNode>? edit = null, byte[]? movie = null,
                         string? extra = null, byte[]? poster = null)
    {
        var path = Path.Combine(work, name + ".livepa");
        using var source = ZipFile.OpenRead(Fixture);
#if NETFRAMEWORK
        using var file = File.Create(path);
        using var target = new StoreWriter(file);
        void Add(string key, Action<Stream> write) => target.Add(key, write);
#else
        using var target = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string key, Action<Stream> write)
        {
            using var output = target.CreateEntry(key, CompressionLevel.NoCompression).Open();
            write(output);
        }
#endif
        foreach (var entry in source.Entries)
        {
            using var input = entry.Open();
            Add(entry.FullName, output => WriteEntry(entry, input, output));
        }
        void WriteEntry(ZipArchiveEntry entry, Stream input, Stream output)
        {
            if (entry.Name == "manifest.json")
            {
                var json = JsonNode.Parse(input)!;
                if (movie != null)
                {
                    var record = json["resources"]!.AsArray().Single(r => (string?)r!["role"] == "video")!;
                    using var hash = SHA256.Create();
                    record["sha256"] = Compatibility.Hex(hash.ComputeHash(movie));
                    record["byteCount"] = movie.Length;
                }
                edit?.Invoke(json);
                var data = System.Text.Encoding.UTF8.GetBytes(json.ToJsonString());
                output.Write(data, 0, data.Length);
            }
            else if (movie != null && entry.Name == "video.MOV") output.Write(movie, 0, movie.Length);
            else if (poster != null && entry.Name == "poster.jpg") output.Write(poster, 0, poster.Length);
            else input.CopyTo(output);
        }
        if (extra != null) Add(extra, _ => { });
        return path;
    }

    static void Reject(string path, string message = "")
    {
        try
        {
            using var archive = Archive.Open(path);
            archive.VerifyOriginals(Stream.Null, Stream.Null);
        }
        catch (InvalidDataException ex) when (ex.Message.Contains(message))
        {
            Check(true, "reject " + Path.GetFileName(path) + ": " + ex.Message);
            return;
        }
        throw new Exception("Unexpected acceptance: " + path);
    }

    static void Protocol()
    {
        var expected = JsonNode.Parse(File.ReadAllBytes(Path.Combine(root, "expected.json")))!;
        var reversed = Repack("逆序", j =>
        {
            var a = j["resources"]!.AsArray();
            var first = a[0]; a.RemoveAt(0); a.Add(first);
        });
        foreach (string path in new[] { Fixture, reversed })
        {
            using var archive = Archive.Open(path);
            using var photo = new MemoryStream();
            using var movie = new MemoryStream();
            archive.VerifyOriginals(photo, movie);
            Check(archive.ContentIdentifier == (string?)expected["contentIdentifier"] &&
                  archive.Photo.OriginalRelativePath == "sub/TEST_001.HEIC" && archive.Video.OriginalName == "clip.MOV" &&
                  photo.ToArray().SequenceEqual(File.ReadAllBytes(Path.Combine(root, "mixed/sub/TEST_001.HEIC"))) &&
                  movie.ToArray().SequenceEqual(File.ReadAllBytes(Path.Combine(root, "mixed/clip.MOV"))),
                  Path.GetFileName(path) + " original bytes + records");
        }
        using (var archive = Archive.Open(Fixture))
        {
            try { archive.VerifyOriginals(Stream.Null, Stream.Null, new CancellationToken(true)); throw new Exception(); }
            catch (OperationCanceledException) { Check(true, "cancel verification"); }
        }
        var longDir = Directory.CreateDirectory(Path.Combine(work, new string('图', 150), new string('片', 120)));
        var readOnly = Path.Combine(longDir.FullName, "只读样本.LIVEPA");
        File.Copy(Fixture, readOnly);
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        try
        {
            using var locked = Archive.Open(readOnly);
            locked.VerifyOriginals(Stream.Null, Stream.Null);
            Check(File.ReadAllBytes(readOnly).SequenceEqual(File.ReadAllBytes(Fixture)), "read-only long Unicode path");
        }
        finally { File.SetAttributes(readOnly, FileAttributes.Normal); }
        Reject(Repack("hugeManifest", j => j["other"] = new string('x', 1024 * 1024)), "manifest.json");
        Reject(Repack("wrongName", j => j["resources"]![1]!["entry"] = "absent.mov"));
        Reject(Repack("invalidHash", j => j["resources"]![0]!["sha256"] = new string('x', 64)));
        Reject(Repack("nullRecord", j => j["resources"]![0] = null));
        Reject(Repack("invalidJpeg", poster: [1, 2, 3]), "JPEG");
        Reject(Repack("future", j => j["version"] = 2), "升级");
        Reject(Repack("format", j => j["format"] = "Other"));
        Reject(Repack("role", j => j["resources"]![0]!["role"] = "video"));
        Reject(Repack("length", j => j["resources"]![0]!["byteCount"] = 123));
        Reject(Repack("sha", j => j["resources"]![1]!["sha256"] = new string('0', 64)), "SHA-256");
        Reject(Repack("path", j => j["resources"]![1]!["originalRelativePath"] = "../a"));
        Reject(Repack("extra", extra: "other"));
        Reject(Repack("oversize", poster: new byte[16 * 1024 * 1024 + 1]));
        foreach (string ext in new[] { "livp", "livephoto", "lpa", "livephotoarchive" })
        {
            var path = Path.Combine(work, "other." + ext);
            File.Copy(Fixture, path); Reject(path);
        }
        var other = Path.Combine(work, "bad.livepa");
        File.WriteAllText(other, "not an archive"); Reject(other);
        var original = File.ReadAllBytes(Fixture);
        int cd = BitConverter.ToInt32(original, original.Length - 6);
        void Mutate(string name, Action<byte[]> change, string reason = "")
        {
            var data = original.ToArray(); change(data);
            var path = Path.Combine(work, name + ".livepa");
            File.WriteAllBytes(path, data); Reject(path, reason);
        }
        Mutate("localCRC", a => a[14] ^= 1);
        Mutate("localSize", a => a[18] ^= 1);
        Mutate("name", a => a[30] ^= 1);
        Mutate("encryption", a => a[cd + 8] |= 1);
        Mutate("descriptor", a => a[6] |= 8);
        Mutate("compressed", a => a[cd + 10] = 8);
        Mutate("split", a => a[^18] = 1);
        Mutate("zip64", a => a[cd + 6] = 45);
        Mutate("directory", a => a[^7] = 2);
        Mutate("overlap", a => Array.Clear(a, cd + 42 + 46 + 20, 4));
        static int FindData(byte[] data, string entry)
        {
            int pos = 0;
            for (int i = 0; i < 4; i++)
            {
                int length = BitConverter.ToUInt16(data, pos + 26);
                int start = pos + 30 + length + BitConverter.ToUInt16(data, pos + 28);
                if (System.Text.Encoding.UTF8.GetString(data, pos + 30, length) == entry) return start;
                pos = start + BitConverter.ToInt32(data, pos + 18);
            }
            throw new Exception(entry);
        }
        foreach (string entry in new[] { "manifest.json", "preview/poster.jpg", "originals/photo.HEIC", "originals/video.MOV" })
            Mutate("crc-" + Path.GetFileName(entry), a => a[FindData(a, entry)] ^= 1, "CRC32 校验失败：" + entry);
        int id = 0;
        foreach (var bad in new[] { "/", "../", "./", "a//", "a\\", "a:", "a\0" })
            Mutate($"unsafe{++id}", a =>
            {
                System.Text.Encoding.UTF8.GetBytes(bad).CopyTo(a, 30);
                System.Text.Encoding.UTF8.GetBytes(bad).CopyTo(a, cd + 46);
            }, "路径");
        Mutate("duplicate", a =>
        {
            // Change the second central name to the first, growing the one-byte-shorter name
            // into the following header. Duplicate detection must fire before local lookup.
            int second = cd + 46 + 20;
            a[second + 28] = 20;
            "ORIGINALS/PHOTO.HEIC"u8.CopyTo(a.AsSpan(second + 46));
        }, "重名");
    }
}
