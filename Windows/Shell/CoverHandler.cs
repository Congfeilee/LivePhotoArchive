using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using LivePhotoArchive.Core;

namespace LivePhotoArchive.Shell;

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class CoverHandler : IInitializeWithStream, IThumbnailProvider, IPreviewHandler, IOleWindow, IObjectWithSite
{
    private Bitmap? cover;
    private PictureBox? view;
    private nint parent;
    private Rect bounds;
    private object? site;
    internal bool HasWindow => view is { IsHandleCreated: true } && GetParent(view.Handle) != 0;

    public void Initialize(IStream stream, uint mode)
    {
        if (cover != null) throw new InvalidOperationException();
        using var input = new BufferedStream(new ReadOnlyStream(stream), 32768);
        using var bytes = new MemoryStream(Archive.ReadShellImage(input, out bool livp), writable: false);
        if (livp)
        {
            var still = Imaging.StillImage.Decode(bytes, default);
            var converted = new System.Windows.Media.Imaging.FormatConvertedBitmap(still,
                System.Windows.Media.PixelFormats.Bgra32, null, 0);
            using var bitmap = new Bitmap(converted.PixelWidth, converted.PixelHeight, PixelFormat.Format32bppArgb);
            var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.WriteOnly, bitmap.PixelFormat);
            try { converted.CopyPixels(System.Windows.Int32Rect.Empty, data.Scan0, data.Stride * data.Height, data.Stride); }
            finally { bitmap.UnlockBits(data); }
            cover = new Bitmap(bitmap);
            Server.LastUse = Compatibility.Milliseconds;
            return;
        }
        using var decoder = Image.FromStream(bytes, false, false);
        if (!decoder.RawFormat.Equals(ImageFormat.Jpeg) || decoder.Width is < 1 or > 2048 || decoder.Height is < 1 or > 2048)
            throw new InvalidDataException("归档封面尺寸或格式不正确。");
        cover = new Bitmap(decoder);
        Server.LastUse = LivePhotoArchive.Core.Compatibility.Milliseconds;
    }

    public void GetThumbnail(uint size, out nint bitmap, out uint alpha)
    {
        var image = cover ?? throw new InvalidOperationException();
        if (size == 0) throw new ArgumentOutOfRangeException(nameof(size));
        double scale = Math.Min(1, (double)size / Math.Max(image.Width, image.Height));
        bool icon = size <= 32;
        using var thumb = new Bitmap(icon ? (int)size : Math.Max(1, (int)Math.Round(image.Width * scale)),
            icon ? (int)size : Math.Max(1, (int)Math.Round(image.Height * scale)), PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(thumb))
        using (var resource = typeof(CoverHandler).Assembly.GetManifestResourceStream("LiveRing.png")!)
        using (var ring = Image.FromStream(resource))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            if (!icon) g.DrawImage(image, 0, 0, thumb.Width, thumb.Height);
            int side = Math.Min(thumb.Width, thumb.Height);
            int diameter = icon ? side : Math.Min(side, Math.Max(16, side / 5));
            int inset = icon ? 0 : Math.Min(side - diameter, side / 24);
            g.DrawImage(ring, thumb.Width - diameter - inset, thumb.Height - diameter - inset, diameter, diameter);
        }
        bitmap = thumb.GetHbitmap(Color.FromArgb(0));
        Server.LastUse = LivePhotoArchive.Core.Compatibility.Milliseconds;
        alpha = icon ? 2U : 1U; // WTSAT_ARGB for the transparent icon, RGB for photos.
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetParent(nint child, nint parent);
    [DllImport("user32.dll")] private static extern nint GetFocus();
    [DllImport("user32.dll")] private static extern nint GetParent(nint child);
    // COM may dispatch consecutive preview calls on different RPC worker threads.
    // The window, its handle and all WinForms state belong to the server's STA.
    private readonly Control? dispatcher;
    public CoverHandler() { }
    internal CoverHandler(Control dispatcher) => this.dispatcher = dispatcher;
    private void Ui(Action action)
    {
        if (dispatcher != null && dispatcher.InvokeRequired) dispatcher.Invoke(action);
        else action();
    }
    public void SetWindow(nint parent, ref Rect bounds)
    {
        var rect = bounds;
        Ui(() =>
        {
            this.parent = parent;
            if (view != null) Attach(view);
            Resize(rect);
        });
    }
    private void Attach(Control child)
    {
        SetParent(child.Handle, parent);
        if (parent == 0 || GetParent(child.Handle) != parent) throw new InvalidOperationException();
    }
    public void SetRect(ref Rect bounds)
    {
        var rect = bounds;
        Ui(() => Resize(rect));
    }
    private void Resize(Rect rect)
    {
        bounds = rect;
        if (view != null) view.Bounds = new Rectangle(rect.Left, rect.Top,
            Math.Max(0, rect.Right - rect.Left), Math.Max(0, rect.Bottom - rect.Top));
    }
    public void DoPreview() => Ui(() =>
    {
        if (cover == null || parent == 0 || view != null) throw new InvalidOperationException();
        view = new PictureBox { Image = cover, BackColor = Color.FromArgb(24, 27, 32),
            SizeMode = PictureBoxSizeMode.Zoom, Visible = false };
        try { Attach(view); Resize(bounds); view.Show(); }
        catch { Unload(); throw; }
    });
    public void Unload() => Ui(() =>
    {
        view?.Dispose(); view = null;
        cover?.Dispose(); cover = null;
        parent = 0; site = null;
    });
    public void SetFocus() => Ui(() => view?.Focus());
    public void QueryFocus(out nint window)
    {
        nint handle = 0;
        Ui(() => handle = GetFocus());
        window = handle;
    }
    public int TranslateAccelerator(nint message) => 1;
    public void GetWindow(out nint hwnd)
    {
        nint handle = 0;
        Ui(() => handle = view?.Handle ?? parent);
        hwnd = handle;
    }
    public int ContextSensitiveHelp(int enter) => unchecked((int)0x80004001);
    public void SetSite(object? value) => site = value;
    public void GetSite(ref Guid id, out nint result) => result = Server.Query(site ?? throw new InvalidOperationException(), id);
}
