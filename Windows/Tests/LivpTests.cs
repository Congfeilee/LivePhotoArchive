using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using LivePhotoArchive.Core;
using LivePhotoArchive.Viewer;

internal static partial class Tests
{
    // The Windows Server runner lacks the HEIF codec. Reuse the matching Mac-generated
    // poster only in this interop test; the desktop tests exercise actual WIC encoding.
    private static int Interop(string[] args)
    {
        try
        {
            using var pair = LivpReader.Validate(args[1], default);
            using var original = Archive.Open(args[2]);
            Check(pair.Info.Identifier.Equals(original.ContentIdentifier, StringComparison.OrdinalIgnoreCase), "Mac media identity");
            string path = ArchiveWriter.ConvertLivp(pair, args[1], args[3], original.PosterBytes, default);
            using var result = Archive.Open(path);
            Check(result.Photo.Sha256.Equals(original.Photo.Sha256, StringComparison.OrdinalIgnoreCase) &&
                result.Video.Sha256.Equals(original.Video.Sha256, StringComparison.OrdinalIgnoreCase), "Mac to Windows hashes");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static int RunLivpTests(string[] args)
    {
        work = Temp("LivePA-LIVP-").FullName;
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Startup += async (_, _) =>
            {
                try { await LivpTests(Path.GetFullPath(args[1]), args.ElementAtOrDefault(2)); app.Shutdown(0); }
                catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
            };
            return app.Run();
        }
        finally { Directory.Delete(work, true); }
    }

    private static async Task LivpTests(string samples, string? personal)
    {
        string Folder(string name) => Directory.CreateDirectory(Path.Combine(work, name)).FullName;
        string source = Folder("input");
        foreach (string path in Directory.GetFiles(Path.Combine(samples, "valid"))) File.Copy(path, Path.Combine(source, Path.GetFileName(path)));
        if (personal != null) File.Copy(personal, Path.Combine(source, "Camera.livp"));
        static string Hash(Stream stream)
        {
            using var sha = SHA256.Create();
            return Compatibility.Hex(sha.ComputeHash(stream)).ToLowerInvariant();
        }
        static string Digest(string path) { using var input = File.OpenRead(path); return Hash(input); }
        static string[] Hashes(string dir) => Directory.GetFiles(dir).Select(Digest).OrderBy(x => x).ToArray();
        static List<OperationEntry> Run(ScanResult scan, string dest, string mode, RestoreLayout layout = RestoreLayout.Flat,
            Func<string, CancellationToken, byte[]>? poster = null)
        {
            var entries = new List<OperationEntry>();
            BatchWindow.RunOperation(scan, dest, mode, layout, default, entries, (_, _) => { }, poster);
            return entries;
        }
        var originals = new List<string>();
        var scan = BatchEngine.Scan(source);
        foreach (var item in scan.Files)
        {
            Check(item.Livp != null && item.Kind == "livp", $"{item.RelativePath} {item.Note}");
            using var file = File.OpenRead(item.Path);
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            foreach (var member in zip.Entries) { using var raw = member.Open(); originals.Add(Hash(raw)); }
        }
        Check(scan.Files.Count == (personal == null ? 2 : 3) && scan.Pairs.Count == 0 && scan.Warnings.Count == 0, "LIVPs never pair with loose files");
        var before = Hashes(source);
        var expected = originals.OrderBy(x => x).ToArray();
        var known = File.ReadAllLines(Path.Combine(samples, "expected-sha256.txt")).Select(line => line.Split(' ')[0]).ToArray();
        Check(known.Take(4).All(expected.Contains), "fixture digests match handoff");
        var flat = Folder("flat"); var camera = Folder("camera"); var pack = Folder("pack"); var back = Folder("back");
        var direct = Run(scan, flat, "restore");
        Check(direct.All(e => e.Verification != null && e.Action == "restored") && Hashes(flat).SequenceEqual(expected), "direct restore: all media SHA-256");
        Check(File.Exists(Path.Combine(flat, "IMG_0001.jpeg")) && File.Exists(Path.Combine(flat, "IMG_0001.mov")) && File.Exists(Path.Combine(flat, "still.MOV")), "common stem for double suffix and differing names");
        Run(scan, flat, "restore");
        Check(File.Exists(Path.Combine(flat, "IMG_0001 (2).mov")) && File.Exists(Path.Combine(flat, "IMG_0001 (2).jpeg")), "pair collisions advance together");
        Run(scan, camera, "restore", RestoreLayout.Camera);
        var dcim = Path.Combine(camera, "DCIM", "100CANON");
        Check(Hashes(dcim).SequenceEqual(expected) && Directory.GetFiles(dcim, "*.JPG").Length > 0 && Directory.GetFiles(dcim, "*.MOV").Length == scan.Files.Count, "camera numbering and JPG extension, hashes");
        var packed = Run(scan, pack, "pack");
        foreach (var item in scan.Files)
        {
            using var archive = Archive.Open(Path.Combine(pack, Path.ChangeExtension(item.RelativePath, ".livepa")));
            Check(archive.Photo.OriginalName == item.Livp!.PhotoName && archive.Video.OriginalName == item.Livp.VideoName &&
                archive.Photo.OriginalName == archive.Photo.OriginalRelativePath && archive.Video.OriginalName == archive.Video.OriginalRelativePath,
                "outer filename, original inner names, no scratch paths");
        }
        Run(BatchEngine.Scan(pack), back, "restore");
        Check(packed.All(e => e.Action == "packed") && Hashes(back).SequenceEqual(expected) && File.Exists(Path.Combine(back, "IMG_0001.jpeg")), "LivePA round trip: all media SHA-256");
        var preserved = Folder("codec");
        var failure = Run(scan, preserved, "pack", poster: (_, _) => throw new NotSupportedException());
        Check(failure.All(e => e.Action == "preserved" && e.Error != null) && Hashes(preserved).SequenceEqual(before), "no decoder: original packages preserved");
        var keep = BatchEngine.Scan(Path.Combine(samples, "keep"));
        Check(keep.Warnings.Count == 4 && keep.Files.All(x => x.Livp == null), "mismatch, extra, missing, CRC and ordinary ZIP");
        foreach (var mode in new[] { "pack", "restore" })
        {
            var dest = Folder("keep-" + mode);
            var result = Run(keep, dest, mode, RestoreLayout.Camera);
            Check(result.Count == 5 && Hashes(mode == "pack" ? dest : Path.Combine(dest, "Preserved")).SequenceEqual(known.Skip(4).OrderBy(x => x)), "preserve exact packages: " + mode);
        }
        using (var input = File.OpenRead(Path.Combine(samples, "keep", "mismatched.livp")))
            Check(new LivpReader(input).ReadPhoto(default).Length > 0, "preview independent of metadata validation");
        var file1 = Path.Combine(source, "Cloud 001.LIVP");
        var file2 = Path.Combine(source, "Cloud 002.livp");
        try { using var cancelled = LivpReader.Validate(file2, new CancellationToken(true)); throw new Exception("not cancelled"); }
        catch (OperationCanceledException) { Check(true, "cancel validation"); }
        void Bad(string label, Action<byte[], int> change)
        {
            byte[] bytes = File.ReadAllBytes(file2); int cd = BitConverter.ToInt32(bytes, bytes.Length - 6);
            change(bytes, cd);
            try
            {
                using var data = new MemoryStream(bytes);
                var reader = new LivpReader(data); reader.ReadPhoto(default); reader.ReadMovie(Stream.Null, default);
                throw new Exception("accepted " + label);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException) { Check(true, label); }
        }
        Bad("descriptor", (b, c) => b[6] = b[c + 8] = 8);
        Bad("encrypted", (b, c) => b[6] = b[c + 8] = 1);
        Bad("unsafe member", (b, c) => b[30] = b[c + 46] = (byte)'/');
        Bad("link", (b, c) => b[c + 41] = 0xa0);
        Bad("corrupt DEFLATE", (b, c) => b[51] ^= 0x7f);
        Bad("over limit", (b, c) => b[25] = b[c + 27] = 0x30);
        Bad("inflated bytes exceed declared length", (b, c) => { BitConverter.GetBytes(1).CopyTo(b, 22); BitConverter.GetBytes(1).CopyTo(b, c + 24); });
        Bad("local header mismatch", (b, c) => b[14] ^= 1);
        using (var raw = new MemoryStream(File.ReadAllBytes(file1)))
        {
            byte[] bytes = raw.ToArray();
            int video = BitConverter.ToInt32(bytes, 18) + 30 + BitConverter.ToUInt16(bytes, 26);
            bytes[video + 30 + BitConverter.ToUInt16(bytes, video + 26) + 1] ^= 1;
            using var brokenMovie = new MemoryStream(bytes);
            Check(Archive.ReadShellImage(brokenMovie, out var isLivp).Length > 0 && isLivp, "Shell ignores damaged video data");
            try { new LivpReader(brokenMovie).ReadMovie(Stream.Null, default); throw new Exception("accepted damaged video"); }
            catch (InvalidDataException) { Check(true, "video CRC enforced by viewer"); }
        }
        var renamed = Folder("renamed");
        File.Copy(file1, Path.Combine(renamed, "renamed.livepa"));
        Reject(Path.Combine(renamed, "renamed.livepa"));
        File.Copy(Path.Combine(pack, "Cloud 001.livepa"), Path.Combine(renamed, "not-livp.livp"));
        Check(BatchEngine.Scan(renamed).Files.All(f => f.Livp == null), "renaming cannot convert formats");
        Check(Hashes(source).SequenceEqual(before), "source files unchanged");
        var window = new BatchWindow { ShowActivated = false };
        window.Show();
        async Task Until(Func<bool> ready)
        {
            long end = Compatibility.Milliseconds + 15000;
            while (!ready()) { if (Compatibility.Milliseconds > end) throw new Exception(window.StatusText.Text + " / " + window.Surface.Status.Text); await Task.Delay(25); }
        }
        window.LoadFolder(source);
        await Until(() => window.ScanButton.IsEnabled && window.Results.Items.Count == scan.Files.Count);
        window.Search.Text = "Cloud 001";
        Check(window.Results.Items.Count == 1 && window.OutputPreview.Text.Contains("Cloud 001.livepa"), "search and conversion preview");
        window.ModeBox.SelectedIndex = 1;
        Check(window.OutputPreview.Text.Contains("IMG_0001.jpeg"), "restore preview");
        var preview = new MainWindow { ShowActivated = false };
        preview.Show();
        string? last = null;
        foreach (var item in scan.Files)
        {
            preview.Open(item.Path);
            await Until(() => preview.Surface.PlayButton.IsEnabled || preview.Surface.Status.IsVisible);
            if (!preview.Surface.PlayButton.IsEnabled) throw new Exception(preview.Surface.Status.Text);
            var media = (MediaElement)preview.Surface.MovieHost.Children[0];
            media.IsMuted = true;
            last = media.Source.LocalPath;
            preview.Surface.SwitchMotion();
            await Until(() => media.Position.TotalMilliseconds > 120);
            preview.Surface.SwitchMotion();
            await Task.Delay(100); var position = media.Position; await Task.Delay(180);
            Check(!preview.Surface.Cover.IsVisible && Math.Abs((position - media.Position).TotalMilliseconds) < 60, "viewer playback and pause " + item.RelativePath);
            preview.Surface.StopMotion();
            Check(preview.Surface.Cover.IsVisible, "stop restores still");
        }
        preview.Close(); window.Close();
        await Until(() => !preview.IsVisible && !window.IsVisible && !File.Exists(last));
        Check(true, "close releases movies");
        File.Copy(file2, file1, true);
        var stale = Folder("changed");
        var staleReport = Run(scan, stale, "pack");
        Check(staleReport.Count(x => x.Action == "failed") == 1 && !File.Exists(Path.Combine(stale, "Cloud 001.livepa")), "changed after scan: no partial conversion");
    }
}
