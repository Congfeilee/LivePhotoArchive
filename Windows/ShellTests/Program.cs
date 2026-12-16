using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using LivePhotoArchive.Shell;
using Microsoft.Win32;
using LivePhotoArchive.Integration;

[ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IImageFactory
{
    void GetImage(Size size, int flags, out nint bitmap);
}

internal static class Program
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateStreamOnFileEx(string path, uint mode, uint attributes, bool create, IStream? template, out IStream result);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, nint context, in Guid id, out IImageFactory result);
    [DllImport("ole32.dll", PreserveSig = false)]
    static extern void CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid id, [MarshalAs(UnmanagedType.Interface)] out IPreviewHandler handler);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int AssocQueryStringW(uint flags, uint kind, string extension, string extra,
        System.Text.StringBuilder result, ref uint length);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);
    [DllImport("user32.dll")] static extern nint GetParent(nint hwnd);
    [DllImport("user32.dll")] static extern bool GetClientRect(nint hwnd, out Rect bounds);
    [DllImport("user32.dll")] static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
    static void Inspect(nint bitmap, int limit)
    {
        try
        {
            using var image = Image.FromHbitmap(bitmap);
            int blue = 0;
            for (int y = image.Height * 2 / 3; y < image.Height; y++)
            for (int x = image.Width * 2 / 3; x < image.Width; x++)
            {
                var c = image.GetPixel(x, y);
                if (c.B > 160 && c.B > c.G + 50 && c.R < 100) blue++;
            }
            Check(blue > 2, "blue ring pixels");
            if (limit <= 32) { Check(image.Width == limit && image.Height == limit, "square small icon"); return; }
            Check(image.Width <= limit && image.Height <= limit && Math.Abs((double)image.Width / image.Height - 1.5) < .05,
                  $"thumbnail {image.Width} x {image.Height} within {limit}");
            var center = image.GetPixel(image.Width / 2, image.Height / 2);
            Check(center.G > 130 && center.B > 120 && center.R < 100, "poster pixel");
        }
        finally { DeleteObject(bitmap); }
    }
    static object Open(Guid id, string path, bool direct)
    {
        object handler;
        if (direct) handler = new CoverHandler();
        else if (id == Server.Preview)
        {
            CoCreateInstance(id, 0, 4, typeof(IPreviewHandler).GUID, out var preview);
            handler = preview;
        }
        else handler = Activator.CreateInstance(Type.GetTypeFromCLSID(id, true)!)!;
        SHCreateStreamOnFileEx(path, 0x40, 0, false, null, out var stream);
        try { ((IInitializeWithStream)handler).Initialize(stream, 0); }
        finally { Marshal.ReleaseComObject(stream); }
        return handler;
    }
    [STAThread]
    static int Main(string[] args)
    {
        try { Test(args); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
    static void Test(string[] args)
    {
        Application.OleRequired();
        var path = Path.GetFullPath(args[0]);
        if (args.Length == 1) { Run(path, true); return; }
        if (args.Length == 2 && args[1] == "--photo")
        {
            var thumb = (IThumbnailProvider)Open(Server.Thumbnail, path, true);
            thumb.GetThumbnail(256, out var handle, out uint alpha);
            try
            {
                using var image = Image.FromHbitmap(handle);
                Check(Math.Max(image.Width, image.Height) == 256 && Math.Min(image.Width, image.Height) > 0 && alpha == 1,
                    "full-size LIVP image scaled for Shell");
            }
            finally { DeleteObject(handle); }
            return;
        }
        if (args.Length < 3) throw new ArgumentException("Provide both the main and upgrade build directories");
        var extension = ".lpatest" + Guid.NewGuid().ToString("N");
        string folder = Path.GetFullPath(args[1]);
        var livp = extension + "pair";
        var setup = new ExplorerIntegration(folder, extension, livp);
        if (setup.Location != null) throw new Exception("Existing configuration; test skipped");
        string file = Path.Combine(Path.GetTempPath(), "fixture" + extension);
        string key = @"Software\Classes\" + extension;
        var user = Registry.CurrentUser;
        string livpKey = @"Software\Classes\" + livp;
        string existing = livpKey + @"\ShellEx\{E357FCCD-A995-4576-B01F-234630154E96}";
        File.Copy(path, file);
        try
        {
            using (var k = user.CreateSubKey(key)) k.SetValue("", "Other.Application");
            using (var k = user.CreateSubKey(existing)) k.SetValue("", "Vendor.Thumbnail");
            setup.Apply(true);
            Check(setup.Here && setup.LivpConflict, "first install reports existing LIVP handler");
            using (var k = user.OpenSubKey(existing)) Check(k?.GetValue("") as string == "Vendor.Thumbnail", "third-party LIVP thumbnail preserved");
            using (var k = user.OpenSubKey(livpKey + @"\ShellEx\{8895B1C6-B41F-4C1C-A562-0D564250836F}"))
                Check(k?.GetValue("") as string == Server.Preview.ToString("B").ToUpperInvariant(), "independent LIVP preview enabled");
            var upgrade = new ExplorerIntegration(Path.GetFullPath(args[2]), extension, livp);
            upgrade.Apply(true);
            Check(upgrade.Here && !setup.Here, "upgrade switches installation");
            upgrade.Apply(true);
            setup.Apply(true);
            Check(setup.Here && !upgrade.Here, "idempotence and rollback to original location");
            var result = new System.Text.StringBuilder(256);
            uint length = 256;
            int hr = AssocQueryStringW(0, 16, extension, typeof(IPreviewHandler).GUID.ToString("B"), result, ref length);
            Check(hr == 0 && Guid.Parse(result.ToString()) == Server.Preview, "Windows resolves preview association");
            Run(file, false);
            if (args.Length > 3)
            {
                var real = (IThumbnailProvider)Open(Server.Thumbnail, Path.GetFullPath(args[3]), false);
                real.GetThumbnail(256, out var h, out _);
                try
                {
                    using var image = Image.FromHbitmap(h);
                    Check(Math.Max(image.Width, image.Height) == 256 && Math.Min(image.Width, image.Height) > 0,
                        "real archive thumbnail");
                }
                finally { DeleteObject(h); Marshal.FinalReleaseComObject(real); }
            }
            var broken = File.ReadAllBytes(path);
            int jpeg = broken.AsSpan().IndexOf("preview/poster.jpg"u8);
            if (jpeg < 0) throw new InvalidDataException();
            int offset = broken.AsSpan(jpeg).IndexOf(new byte[] { 255, 216, 255 });
            if (offset < 0) throw new InvalidDataException();
            broken[jpeg + offset] ^= 1;
            string badPath = file + ".bad";
            File.WriteAllBytes(badPath, broken);
            bool rejected = false;
            try { Open(Server.Thumbnail, badPath, false); }
            catch (Exception ex) when (ex.HResult == new InvalidDataException().HResult) { rejected = true; }
            finally { File.Delete(badPath); }
            Check(rejected, "damaged poster refused");
            using (var k = user.CreateSubKey(key + @"\ShellEx\{E357FCCD-A995-4576-B01F-234630154E96}")) k.SetValue("", "Replacement");
            setup.Apply(false);
            using (var k = user.OpenSubKey(existing)) Check(k?.GetValue("") as string == "Vendor.Thumbnail", "uninstall preserves existing LIVP handler");
            using (var k = user.OpenSubKey(key))
                Check(setup.Location == null && (string?)k?.GetValue("") == "Other.Application" &&
                      k.OpenSubKey(@"ShellEx\{E357FCCD-A995-4576-B01F-234630154E96}")?.GetValue("") as string == "Replacement",
                      "uninstall preserves default and later replacement");
            bool blocked = false;
            try { setup.Apply(true); } catch (IOException) { blocked = true; }
            Check(blocked && setup.Location == null && user.OpenSubKey(@"Software\Classes\LivePhotoArchive.Document.1") == null,
                "registration conflict rolls back without overwriting");
        }
        finally
        {
            if (setup.Location is { } current) new ExplorerIntegration(current, extension, livp).Apply(false);
            user.DeleteSubKeyTree(key, false);
            user.DeleteSubKeyTree(livpKey, false);
            File.Delete(file);
        }
    }
    static void Run(string path, bool direct)
    {
        var thumb = (IThumbnailProvider)Open(Server.Thumbnail, path, direct);
        foreach (uint size in new uint[] { 32, 128, 512 })
        {
            thumb.GetThumbnail(size, out var bitmap, out var alpha);
            Check(alpha == (size <= 32 ? 2 : 1), "alpha mode");
            Inspect(bitmap, (int)size);
        }
        // Keep the parent window pumping while a separate COM apartment resizes the child.
        var parent = new TaskCompletionSource<Form>();
        var thread = new Thread(() =>
        {
            using var host = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
                Location = new Point(-2000, -2000), ClientSize = new Size(400, 400) };
            host.Shown += (_, _) => parent.SetResult(host);
            Application.Run(host);
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        var form = parent.Task.GetAwaiter().GetResult();
        var hwnd = (IntPtr)form.Invoke(new Func<IntPtr>(() => form.Handle))!;
        var preview = (IPreviewHandler)Open(Server.Preview, path, direct);
        var rect = new Rect { Right = 350, Bottom = 200 };
        preview.SetWindow(hwnd, ref rect);
        preview.DoPreview();
        ((IOleWindow)preview).GetWindow(out var child);
        Check(GetParent(child) == hwnd && IsWindowVisible(child), "visible preview child");
        rect.Right = 160; rect.Bottom = 230;
        preview.SetRect(ref rect);
        Check(GetClientRect(child, out var actual) && actual.Right == rect.Right && actual.Bottom == rect.Bottom, "resize preview");
        preview.Unload();
        Check(!IsWindow(child), "unload preview");
        form.BeginInvoke(form.Close);
        if (direct) return;
        Marshal.FinalReleaseComObject(preview);
        Marshal.FinalReleaseComObject(thumb);
        SHCreateItemFromParsingName(path, 0, typeof(IImageFactory).GUID, out var factory);
        foreach (var flags in new[] { 8, 8 | 16 })
        {
            nint result;
            try { factory.GetImage(new Size(128, 128), flags, out result); }
            catch (COMException error) when (flags == 8 && error.HResult == unchecked((int)0x80040154)
                && Environment.GetEnvironmentVariable("LIVEPA_SERVER_TEST") == "1")
            {
                // The server image may lack the system cache. Require both checks on Windows 11.
                Console.WriteLine("::warning::Shell thumbnail cache unavailable on this server (REGDB_E_CLASSNOTREG). Check extraction and caching on Windows 11.");
                break;
            }
            Inspect(result, 128);
            Console.WriteLine(flags == 8 ? "PASS shell extraction" : "PASS shell cache");
        }
    }
}
