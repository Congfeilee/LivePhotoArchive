using LivePhotoArchive.Core;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using UserControl = System.Windows.Controls.UserControl;

namespace LivePhotoArchive.Viewer;

public partial class MediaPane : UserControl
{
    private readonly HashSet<Task> pending = [];
    private readonly DispatcherTimer probe = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private CancellationTokenSource? selection;
    private Preview? active;
    private MediaElement? player;
    private bool playing, opened, closing;
    private string? originalVideo;
    private int originalRotation;
    private bool videoOnly, paused;
    private int readyFrames;
    private long deadline;
    private string? cleanupFailure;

    public MediaPane()
    {
        InitializeComponent();
        probe.Tick += ProbeFrame;
    }

    private async void Track(Task operation)
    {
        pending.Add(operation);
        try { await operation; }
        finally { pending.Remove(operation); }
    }

    internal void Open(string path, string? paired = null)
    {
        if (closing) return;
        Release();
        Poster.Source = null;
        Welcome.Visibility = Visibility.Collapsed;
        Placeholder.Text = "无法预览此文件";
        Status.Visibility = Visibility.Collapsed;
        Status.Text = "正在读取归档…";
        selection = new CancellationTokenSource();
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is ".livepa" or ".livp") Track(LoadAsync(path, selection.Token));
        else Track(LoadOriginal(path, paired, extension, selection.Token));
    }

    private async Task LoadAsync(string path, CancellationToken token)
    {
        Preview? next = new();
        try
        {
            await Task.Run(() => next.Prepare(path, image => Dispatcher.Invoke(() =>
            {
                if (token.IsCancellationRequested) return;
                Poster.Source = image;
                Status.Text = "已读取封面，正在校验两份原片…";
            }), token), token);
            token.ThrowIfCancellationRequested();
            active = next;
            next = null;
            Status.Text = LivpReader.IsLivp(path) ? "LIVP 资源校验通过，正在准备视频…" : "原片校验通过，正在准备视频…";
            Mount(active.MoviePath, active.Rotation);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            Release();
            Status.Visibility = Visibility.Visible;
            if (Poster.Source == null) Welcome.Visibility = Visibility.Visible;
            Status.Text = ex switch
            {
                EndOfStreamException => "归档内容不完整。",
                FileFormatException or NotSupportedException => "无法解码封面或视频，请检查文件格式和 HEIF / HEVC 扩展。",
                UnauthorizedAccessException => "没有读取文件或写入临时目录的权限。",
                _ => ex.Message
            };
        }
        finally { if (next != null) await Cleanup(next); }
    }

    private void Mount(string moviePath, int rotation)
    {
        var media = new MediaElement
        {
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Close,
            ScrubbingEnabled = true,
            Stretch = Stretch.Uniform,
            LayoutTransform = new RotateTransform(rotation)
        };
        player = media;
        MovieHost.Children.Add(media);
        media.MediaFailed += Failed;
        media.MediaEnded += Ended;
        media.MediaOpened += Opened;
        media.Source = new Uri(moviePath);
        media.Pause();
        BeginProbe();
    }

    private void Opened(object sender, RoutedEventArgs args)
    {
        if (sender != player || player == null) return;
        try { MovieInfo.Limit(player.NaturalVideoWidth, player.NaturalVideoHeight); }
        catch (InvalidDataException) { Unavailable(); return; }
        opened = true;
    }

    private void BeginProbe()
    {
        readyFrames = 0;
        deadline = LivePhotoArchive.Core.Compatibility.Milliseconds + 8000;
        probe.Start();
    }

    private void ProbeFrame(object? sender, EventArgs e)
    {
        if (player == null || Window.GetWindow(this)?.WindowState == WindowState.Minimized) return;
        if (opened && player.ActualWidth > 0 && player.ActualHeight > 0)
        {
            // MediaOpened only means metadata is available. Probe the composited video
            // itself, not the opaque background, while it is paused behind the poster.
            var sample = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
                dc.DrawRectangle(new VisualBrush(player), null, new Rect(0, 0, 32, 32));
            sample.Render(visual);
            byte[] pixels = new byte[32 * 32 * 4];
            sample.CopyPixels(pixels, 128, 0);
            readyFrames = pixels[16 * 128 + 16 * 4 + 3] == 255 ? readyFrames + 1 : 0;
            if (readyFrames >= 3)
            {
                probe.Stop();
                FitMotionArea();
                PlayButton.IsEnabled = true;
                Status.Text = active != null ? "原片校验通过  ·  空格键播放" : "空格键播放";
                if (videoOnly) Cover.Visibility = Visibility.Hidden;
                return;
            }
        }
        if (LivePhotoArchive.Core.Compatibility.Milliseconds >= deadline) Unavailable();
    }

    private void Failed(object? sender, ExceptionRoutedEventArgs e)
    {
        if (sender == player) Unavailable();
    }

    private void Unavailable()
    {
        Release();
        Status.Visibility = Visibility.Visible;
        if (Poster.Source == null) Welcome.Visibility = Visibility.Visible;
        Status.Text = "视频无法播放，请检查视频或系统解码器（如 HEVC）。";
    }

    private void Ended(object sender, RoutedEventArgs e)
    {
        if (sender != player || player == null || !playing || paused) return;
        player.Position = TimeSpan.Zero;
        player.Play();
    }

    private void Toggle(object sender, RoutedEventArgs args)
    {
        if (player == null || !PlayButton.IsEnabled) return;
        if (playing) { Stop(); return; }
        playing = true;
        player.Play();
        Cover.Visibility = Visibility.Hidden;
        PlayButton.Content = "\uE71A";
        PlayButton.ToolTip = "停止播放（空格暂停或继续）";
    }

    internal void StopMotion()
    {
        if (playing) Stop();
    }
    private void Stop()
    {
        if (player == null) return;
        // Seeking on a paused MediaElement can report the previous frame before
        // blanking its surface. Re-preroll a fresh element behind the poster instead.
        Unmount();
        Status.Text = "正在准备重播…";
        if (active != null) Mount(active.MoviePath, active.Rotation);
        else if (originalVideo != null) Mount(originalVideo, originalRotation);
    }

    private void Unmount()
    {
        probe.Stop();
        paused = playing = opened = false;
        Cover.Visibility = Visibility.Visible;
        PlayButton.Content = "\uE768";
        PlayButton.ToolTip = "播放动态";
        PlayButton.IsEnabled = false;
        if (player is { } media)
        {
            player = null;
            media.IsMuted = true;
            media.Close();
            MovieHost.Children.Clear();
        }
    }

    private void Release()
    {
        originalVideo = null;
        videoOnly = false;
        selection?.Cancel();
        selection?.Dispose();
        selection = null;
        Unmount();
        if (active != null) Track(Cleanup(active));
        active = null;
    }

    private async Task Cleanup(Preview preview)
    {
        try { await preview.DisposeAsync(); }
        catch (Exception ex) { cleanupFailure = $"临时视频清理失败：{ex.Message}"; }
    }


    private async Task LoadOriginal(string path, string? paired, string extension, CancellationToken token)
    {
        Status.Text = "正在读取原片…";
        bool movie = extension is ".mov" or ".mp4" or ".m4v";
        try
        {
            if (!movie)
            {
                if (extension is not (".heic" or ".heif" or ".jpeg" or ".jpg" or ".png" or ".tiff" or ".tif" or ".dng"))
                {
                    Welcome.Visibility = Visibility.Visible;
                    Placeholder.Text = "此文件没有内置预览";
                    Status.Text = "处理时将原样保留";
                    return;
                }
                var image = await Task.Run(() => BatchWindow.ReadStill(path, token), token);
                token.ThrowIfCancellationRequested();
                Poster.Source = image;
                Status.Text = "静态照片";
                if (paired == null) return;
            }
            string video = paired ?? path;
            int angle = await Task.Run(() =>
            {
                using var input = File.OpenRead(video);
                return new MovieInfo(input).ReadRotation();
            }, token);
            token.ThrowIfCancellationRequested();
            originalVideo = video;
            originalRotation = angle;
            videoOnly = movie;
            Status.Text = "正在准备视频…";
            Mount(video, angle);
        }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            Release();
            Status.Visibility = Visibility.Visible;
            if (Poster.Source == null) Welcome.Visibility = Visibility.Visible;
            Status.Text = ex is InvalidDataException ? ex.Message : "无法预览原片，请检查文件和系统解码器。";
        }
    }

    private void FrameSizeChanged(object sender, SizeChangedEventArgs e)
    {
        Frame.Clip = new RectangleGeometry(new Rect(e.NewSize), 12, 12);
        FitMotionArea();
    }

    // Match the Uniform stretch of the still, including when the video covers it.
    private void FitMotionArea()
    {
        double width = Poster.Source?.Width ?? player?.NaturalVideoWidth ?? 0;
        double height = Poster.Source?.Height ?? player?.NaturalVideoHeight ?? 0;
        if (videoOnly && originalRotation % 180 != 0) (width, height) = (height, width);
        if (width <= 0 || height <= 0) return;
        double scale = Math.Min(Frame.ActualWidth / width, Frame.ActualHeight / height);
        MotionArea.Width = width * scale;
        MotionArea.Height = height * scale;
    }

    internal void Clear()
    {
        Release();
        Poster.Source = null;
    }
    internal void SwitchMotion()
    {
        if (player == null || !PlayButton.IsEnabled) return;
        if (!playing) { Toggle(this, new RoutedEventArgs()); return; }
        paused = !paused;
        if (paused) player.Pause();
        else player.Play();
    }
    internal async Task FinishAsync(Window owner)
    {
        closing = true;
        Clear();
        await Dispatcher.Yield();
        await Task.WhenAll(pending.ToArray());
        if (cleanupFailure != null) System.Windows.MessageBox.Show(owner, cleanupFailure, "LivePhotoArchive");
    }
}
