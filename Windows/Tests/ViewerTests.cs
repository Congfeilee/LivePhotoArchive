using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LivePhotoArchive.Viewer;

internal static partial class Tests
{
    static async Task Viewer(string? media)
    {
        var w = new MainWindow { Width = 740, Height = 560, ShowActivated = false };
        w.Show();
        async Task Until(Func<bool> condition, int ms = 10500)
        {
            long deadline = LivePhotoArchive.Core.Compatibility.Milliseconds + ms;
            while (!condition())
            {
                if (LivePhotoArchive.Core.Compatibility.Milliseconds > deadline) throw new Exception("Timeout: " + w.Surface.Status.Text);
                await Task.Delay(30);
            }
        }
        void Click() => w.Surface.PlayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        byte[] Capture(string? name = null)
        {
            w.UpdateLayout();
            var frame = new RenderTargetBitmap((int)w.Surface.Canvas.ActualWidth, (int)w.Surface.Canvas.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            frame.Render(w.Surface.Canvas);
            var pixels = new byte[frame.PixelWidth * frame.PixelHeight * 4];
            frame.CopyPixels(pixels, frame.PixelWidth * 4, 0);
            if (name != null && media != null)
            {
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(frame));
                using var dest = File.Create(Path.Combine(media, name + ".png")); encoder.Save(dest);
            }
            return pixels;
        }
        double Circle(string? name = null, bool vertical = false)
        {
            var pixels = Capture(name);
            int width = (int)w.Surface.Canvas.ActualWidth, height = (int)w.Surface.Canvas.ActualHeight;
            int count = 0, xMin = width, xMax = 0, yMin = height, yMax = 0;
            double sum = 0;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                int x = i / 4 % width, y = i / 4 / width;
                if (pixels[i] > 130 && pixels[i + 1] > 175 && pixels[i + 2] < 100)
                {
                    sum += vertical ? y : x; count++;
                }
                if (pixels[i] > 200 && pixels[i + 1] > 200 && pixels[i + 2] > 200)
                {
                    xMin = Math.Min(x, xMin); xMax = Math.Max(x, xMax);
                    yMin = Math.Min(y, yMin); yMax = Math.Max(y, yMax);
                }
            }
            double ratio = (xMax - xMin) / (double)(yMax - yMin);
            if (count < 100 || Math.Abs(ratio - (vertical ? 2.0 / 3 : 1.5)) > .06 ||
                Math.Abs(xMin + xMax - width) > 6 || Math.Abs(yMin + yMax - height) > 6)
                throw new Exception($"Frame {name}: circle {count}, edges {xMin} {xMax} {yMin} {yMax}, {width}x{height}");
            return sum / count;
        }
        Check(w.Surface.Welcome.IsVisible && !w.Surface.PlayButton.IsEnabled, "open entry");
        w.Open(Fixture);
        await Until(() => w.Surface.PlayButton.IsEnabled);
        var still = Circle("poster");
        Check(w.Surface.Poster.IsVisible, "poster and framing");
        Check(Math.Abs(w.Surface.MotionArea.Width / w.Surface.MotionArea.Height - 1.5) < .01 &&
            w.Surface.MotionArea.Height < w.Surface.Canvas.ActualHeight, "hover area excludes letterbox");
        Click();
        double first = Circle("first");
        for (int i = 0; i < 10; i++) { await Task.Delay(28); Circle(); }
        double later = Circle("later");
        Check(!w.Surface.Cover.IsVisible && later > first + 15, $"moving video, no blank samples: {first:F0} -> {later:F0}");
        Click();
        await Until(() => w.Surface.PlayButton.IsEnabled);
        Check(w.Surface.Cover.IsVisible && Math.Abs(Circle() - still) < 1, "stop restores poster");
        Click();
        for (int i = 0; i < 5; i++) { Circle(); await Task.Delay(22); }
        Check(Circle() < later, "replay from beginning");
        var loop = (MediaElement)w.Surface.MovieHost.Children[0];
        w.Surface.SwitchMotion();
        await Task.Delay(100);
        var position = loop.Position;
        await Task.Delay(230);
        Check(!w.Surface.Cover.IsVisible && position.TotalMilliseconds > 40 &&
            Math.Abs((loop.Position - position).TotalMilliseconds) < 50, "pause holds video at current position");
        w.Surface.SwitchMotion();
        await Until(() => loop.Position.TotalSeconds > loop.NaturalDuration.TimeSpan.TotalSeconds * .65);
        await Until(() => loop.Position.TotalSeconds < loop.NaturalDuration.TimeSpan.TotalSeconds * .4);
        Check(!w.Surface.Cover.IsVisible && loop.Source != null, "natural end loops");
        w.Surface.SwitchMotion();
        Click();
        await Until(() => w.Surface.PlayButton.IsEnabled);
        Check(w.Surface.Cover.IsVisible, "stop while paused restores poster");
        w.Width = 440; w.Height = 720;
        await Task.Delay(120); Circle("tall");
        Click(); await Task.Delay(200); Circle();
        Check(true, "tall window framing");
        w.Width = 740; w.Height = 560;
        w.Open(Path.Combine(work, "sha.livepa"));
        await Until(() => w.Surface.Status.Text.Contains("SHA-256"));
        Check(w.Surface.Poster.IsVisible && w.Surface.Poster.Source != null && !w.Surface.PlayButton.IsEnabled, "corrupt originals: poster only");
        w.Open(Path.Combine(work, "future.livepa"));
        await Until(() => w.Surface.Status.Text.Contains("升级"));
        Check(w.Surface.Poster.Source == null && w.Surface.Welcome.IsVisible, "future version");
        var hugePoster = BitmapSource.Create(2049, 1, 96, 96, PixelFormats.Bgr24, null, new byte[2049 * 3], 2049 * 3);
        var jpg = new JpegBitmapEncoder();
        jpg.Frames.Add(BitmapFrame.Create(hugePoster));
        using var output = new MemoryStream();
        jpg.Save(output);
        w.Open(Repack("wide", poster: output.ToArray()));
        await Until(() => w.Surface.Status.Text.Contains("2048"));
        Check(w.Surface.Poster.Source == null && !w.Surface.PlayButton.IsEnabled, "oversized JPEG dimensions");
        var oversized = File.ReadAllBytes(Path.Combine(root, "mixed/clip.MOV"));
        int description = oversized.AsSpan().IndexOf("avc1"u8);
        if (description < 0) throw new Exception("no avc1 sample entry");
        oversized[description + 28] = 0x7f;
        w.Open(Repack("wideVideo", movie: oversized));
        await Until(() => w.Surface.Status.Text.Contains("视频尺寸"));
        Check(w.Surface.Poster.Source != null && !w.Surface.PlayButton.IsEnabled, "oversized MOV dimensions");
        w.Open(Repack("invalidMovie", movie: [1, 2, 3]));
        await Until(() => w.Surface.Status.Text.Contains("视频轨道"));
        Check(w.Surface.Poster.Source != null && !w.Surface.PlayButton.IsEnabled, "invalid MOV but valid hashes");
        for (int i = 0; i < 10; i++) { w.Open(Fixture); await Task.Delay(10); }
        w.Open(Fixture);
        await Until(() => w.Surface.PlayButton.IsEnabled);
        Check(w.Title.StartsWith("synthetic.livepa") && w.Surface.MovieHost.Children.Count == 1, "rapid switching");
        if (media != null)
        {
            foreach (var name in new[] { "hevc", "pq10", "rotate", "audio", "unsupported" })
            {
                w.Open(Repack(name, movie: File.ReadAllBytes(Path.Combine(media, name + ".mov"))));
                if (name == "unsupported")
                {
                    await Until(() => w.Surface.Status.Text.Contains("解码器"));
                    Check(w.Surface.Poster.Source != null && !w.Surface.PlayButton.IsEnabled, "decoder fallback");
                    continue;
                }
                await Until(() => w.Surface.PlayButton.IsEnabled);
                var player = (MediaElement)w.Surface.MovieHost.Children[0];
                player.IsMuted = true;
                Click(); await Task.Delay(120);
                if (name == "pq10")
                {
                    var frame = Capture(name);
                    await Task.Delay(450);
                    Check(!player.HasAudio && !frame.SequenceEqual(Capture()), "10-bit PQ-tagged HEVC produces changing frames");
                    continue;
                }
                var before = Circle(name, name == "rotate");
                await Task.Delay(450);
                var after = Circle(null, name == "rotate");
                Check(player.HasAudio == (name != "hevc") && (name == "rotate" ? before > after : after > before), name + " frames and audio track");
            }
        }
        w.Open(Fixture);
        await Until(() => w.Surface.PlayButton.IsEnabled);
        var last = ((MediaElement)w.Surface.MovieHost.Children[0]).Source.LocalPath;
        Click(); w.Close();
        await Until(() => !w.IsVisible);
        Check(!Directory.Exists(Path.GetDirectoryName(last)), "close while playing releases private directory");
    }
}
