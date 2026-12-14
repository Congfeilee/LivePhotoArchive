using System.IO;
using System.Windows;
using System.Windows.Controls;
using LivePhotoArchive.Core;
using LivePhotoArchive.Viewer;

internal static partial class Tests
{
    static void Snapshot(BatchWindow window, string name)
    {
        string? directory = Environment.GetEnvironmentVariable("LIVEPA_CAPTURE");
        if (string.IsNullOrEmpty(directory)) return;
        window.UpdateLayout();
        var grid = (Grid)window.Content;
        var frame = new System.Windows.Media.Imaging.RenderTargetBitmap((int)grid.ActualWidth, (int)grid.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        frame.Render(grid);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(frame));
        using var dest = File.Create(Path.Combine(directory, name + ".png"));
        encoder.Save(dest);
    }
    static async Task BatchWindowFlow()
    {
        var window = new BatchWindow { ShowActivated = false };
        string outputSelection = "";
        window.PickOutput = () => outputSelection;
        window.Show();
        Snapshot(window, "empty");
        Check(!window.ScanButton.IsEnabled && !window.LayoutRow.IsVisible && window.EmptyPreview.IsVisible, "empty workspace");
        async Task ClickAndWait(Button button)
        {
            if (!button.IsEnabled) throw new Exception("Disabled: " + button.Content);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            long deadline = LivePhotoArchive.Core.Compatibility.Milliseconds + 15000;
            while (!window.ScanButton.IsEnabled && LivePhotoArchive.Core.Compatibility.Milliseconds < deadline) await Task.Delay(20);
            if (!window.ScanButton.IsEnabled || window.StatusText.Text.Contains("失败  "))
                throw new Exception(window.StatusText.Text);
        }

        try
        {
            string mixed = FlatSample("窗口样本");
            string packed = Path.Combine(work, "窗口归档");
            string flat = Path.Combine(work, "窗口平铺");
            string camera = Path.Combine(work, "窗口相机");
            window.InputBox.Text = mixed;
            outputSelection = packed;
            window.ScanButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!window.ScanButton.IsEnabled && !window.ModeBox.IsEnabled && !window.IncludeChildFolders.IsEnabled && !window.ChooseButton.IsEnabled && window.CancelButton.IsEnabled,
                  "WPF scan locks selections and blocks overlapping operations");
            await ClickAndWait(window.CancelButton);
            Check(window.StatusText.Text.Contains("已取消") && window.ScanButton.IsEnabled && !Directory.Exists(packed),
                  "WPF scan cancellation releases controls without creating output");
            await ClickAndWait(window.ScanButton);
            Check(window.StatusText.Text.StartsWith("扫描完成") && window.Results.Items.Count == 2,
                "WPF scan button finds pair and standalone file");
            long deadline = Compatibility.Milliseconds + 10000;
            while (!window.Surface.PlayButton.IsEnabled && Compatibility.Milliseconds < deadline) await Task.Delay(35);
            Check(window.Details.IsVisible && window.Surface.Poster.Source != null && window.Surface.PlayButton.IsEnabled && window.Paths.Text.Contains("clip.MOV"), "paired source preview and video ready");
            Snapshot(window, "workspace");
            window.Surface.SwitchMotion();
            Check(!window.Surface.Cover.IsVisible, "inline video plays");
            window.Search.Text = "clip.MOV";
            Check(!window.Surface.Cover.IsVisible, "filter by paired video keeps active preview");
            Check(!window.RunButton.IsEnabled && window.OutputPreview.Text.Contains("TEST_001.livepa"), "preview name before choosing output");
            window.DestinationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(window.OutputBox.Text == packed && !Directory.Exists(packed), "choosing output does not start processing");
            window.Search.Text = "solo";
            Check(window.Results.Items.Count == 1 && window.Surface.MovieHost.Children.Count == 0, "filter releases previous movie");
            window.Search.Text = "nothing-matches";
            Check(window.Results.Items.Count == 0 && window.EmptyPreview.IsVisible, "empty search clears preview");
            window.Search.Text = "实况照片";
            Check(window.Results.Items.Count == 1 && window.Identifier.Text.Length == 36, "filter by kind and show identifier");
            await ClickAndWait(window.RunButton);
            Check(window.ReportButton.IsVisible && window.OutputButton.IsVisible, "result buttons available");
            using (var archive = Archive.Open(Path.Combine(packed, "TEST_001.livepa")))
                archive.VerifyOriginals(Stream.Null, Stream.Null);
            bool Matches(string path, string relative) => File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(Path.Combine(mixed, relative)));
            Check(Matches(Path.Combine(packed, "solo.jpg"), "solo.jpg"), "WPF pack after manual scan writes archive and JPEG");

            string nested = Directory.CreateDirectory(Path.Combine(packed, "其他归档")).FullName;
            File.Copy(Fixture, Path.Combine(nested, "nested.livepa"));
            window.ModeBox.SelectedIndex = 1;
            Check(window.LayoutRow.IsVisible && window.Results.Items.Count == 1 && window.RunButton.Content.ToString() == "开始还原", "switching mode keeps filtered results");
            window.LoadFolder(packed);
            while (!window.ScanButton.IsEnabled && Compatibility.Milliseconds < deadline + 10000) await Task.Delay(20);
            Check(window.Search.Text == "" && window.Results.Items.Count == 2 && window.Results.Items.Cast<BatchWindow.Row>().Any(x => x.Kind == "存档"), "folder selection auto scans without an output path");
            window.Search.Text = "存档";
            deadline = Compatibility.Milliseconds + 10000;
            while (!window.Surface.PlayButton.IsEnabled && Compatibility.Milliseconds < deadline) await Task.Delay(30);
            Check(window.Surface.PlayButton.IsEnabled && window.Surface.Status.Text.Contains("校验通过"), "inline archive verified");
            window.Width = 930; window.Height = 655;
            window.LayoutBox.SelectedIndex = 1; window.UpdateLayout();
            Check(window.CameraNote.IsVisible && window.Surface.Canvas.ActualHeight > 120, "compact camera workspace");
            Snapshot(window, "restore");
            window.LayoutBox.SelectedIndex = 0;
            outputSelection = flat;
            window.DestinationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await ClickAndWait(window.RunButton);
            Check(Matches(Path.Combine(flat, "TEST_001.HEIC"), "TEST_001.HEIC") &&
                  Matches(Path.Combine(flat, "TEST_001.MOV"), "clip.MOV") && Matches(Path.Combine(flat, "solo.jpg"), "solo.jpg"),
                  "WPF direct run auto-scans and restores flat");
            Check(Directory.GetFiles(flat).Length == 3, "default automatic restore ignores valid nested archives");
            outputSelection = camera;
            window.DestinationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.LayoutBox.SelectedIndex = 1;
            await ClickAndWait(window.RunButton);
            var media = Path.Combine(camera, "DCIM", "100CANON");
            var photo = Directory.GetFiles(media, "*.HEIC").Single();
            Check(Matches(photo, "TEST_001.HEIC") && Matches(Path.ChangeExtension(photo, ".MOV"), "clip.MOV") &&
                  Matches(Directory.GetFiles(media, "*.jpg").Single(), "solo.jpg"), "WPF camera layout restores pair and standalone JPEG");

            var input = Directory.CreateDirectory(Path.Combine(work, "混合桌面")).FullName;
            var sub = Directory.CreateDirectory(Path.Combine(input, "其他图片")).FullName;
            var output = Path.Combine(work, "混合输出");
            File.Copy(Path.Combine(mixed, "TEST_001.HEIC"), Path.Combine(input, "photo.HEIC"));
            File.Copy(Path.Combine(mixed, "clip.MOV"), Path.Combine(input, "photo.MOV"));
            File.WriteAllText(Path.Combine(sub, "invalid.jpg"), "This file is not an image.");
            File.WriteAllBytes(Path.Combine(sub, "empty.mov"), []);
            File.WriteAllText(Path.Combine(sub, "notes.txt"), "not selected");
            File.Copy(Path.Combine(mixed, "TEST_001.HEIC"), Path.Combine(sub, "duplicate.HEIC"));
            window.ModeBox.SelectedIndex = 0;
            window.InputBox.Text = input;
            outputSelection = output;
            window.DestinationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await ClickAndWait(window.ScanButton);
            Check(window.IncludeChildFolders.IsChecked == false && window.Results.Items.Count == 1 &&
                  window.Results.Items[0].ToString()!.Contains("photo.HEIC"),
                  "default scan excludes child files, duplicate IDs and warnings");
            await ClickAndWait(window.RunButton);
            Check(Directory.GetFiles(output).Length == 1 && File.Exists(Path.Combine(output, "photo.livepa")),
                  "default pack does not copy any child files");

            foreach (var name in new[] { "invalid.jpg", "empty.mov" })
                File.Copy(Path.Combine(sub, name), Path.Combine(input, name));
            output = Path.Combine(work, "格式异常输出");
            outputSelection = output;
            window.DestinationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await ClickAndWait(window.ScanButton);
            var rows = window.Results.Items.Cast<BatchWindow.Row>().Select(r => r.ToString()).ToArray();
            Check(rows.Any(r => r.Contains("实况照片") && r.Contains("photo.HEIC")) &&
                  rows.Any(r => r.Contains("invalid.jpg") && r.Contains("无法识别")) &&
                  rows.Any(r => r.Contains("empty.mov")) && !rows.Any(r => r.Contains("File format could not be determined") || r.Contains("其他图片/")),
                  "unrecognized top-level formats produce localized warnings without stopping the scan");
            await ClickAndWait(window.RunButton);
            using var verified = Archive.Open(Path.Combine(output, "photo.livepa"));
            verified.VerifyOriginals(Stream.Null, Stream.Null);
            Check(File.ReadAllBytes(Path.Combine(output, "invalid.jpg")).SequenceEqual(File.ReadAllBytes(Path.Combine(input, "invalid.jpg"))) &&
                  new FileInfo(Path.Combine(output, "empty.mov")).Length == 0 && Directory.GetFiles(output).Length == 3,
                  "WPF pack preserves unrecognized files byte-for-byte alongside a verified live pair");

            string airDrop = Directory.CreateDirectory(Path.Combine(work, "隔空投送")).FullName;
            foreach (string folder in new[] { "A", "B", "B/更深层" })
            {
                string group = Directory.CreateDirectory(Path.Combine(airDrop, folder)).FullName;
                File.Copy(Path.Combine(mixed, "TEST_001.HEIC"), Path.Combine(group, "IMG.HEIC"));
                File.Copy(Path.Combine(mixed, "clip.MOV"), Path.Combine(group, "IMG.MOV"));
                File.WriteAllBytes(Path.Combine(group, "._IMG.MOV"), [0, 5, 22, 7, 1]);
            }
            string archives = Path.Combine(work, "隔空投送归档");
            window.InputBox.Text = airDrop;
            outputSelection = archives;
            window.DestinationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await ClickAndWait(window.RunButton);
            Check(!Directory.Exists(archives) && window.StatusText.Text.Contains("未进入 2 个子文件夹"),
                  "only subfolders present: show skipped count and do not report a successful empty pack");
            window.IncludeChildFolders.IsChecked = true;
            await ClickAndWait(window.ScanButton);
            Check(window.Results.Items.Count == 2 && window.StatusText.Text.Contains("未进入 1 个子文件夹"),
                  "opt-in includes both direct AirDrop groups but excludes grandchildren and AppleDouble");
            window.IncludeChildFolders.IsChecked = false;
            Check(window.Results.Items.Count == 0, "changing depth clears the preview");
            await ClickAndWait(window.RunButton);
            Check(!Directory.Exists(archives), "unchecking depth invalidates cached pairs before direct run");
            window.IncludeChildFolders.IsChecked = true;
            await ClickAndWait(window.RunButton);
            var sources = new List<string>();
            foreach (var path in Directory.GetFiles(archives, "*.livepa"))
            {
                using var item = Archive.Open(path);
                item.VerifyOriginals(Stream.Null, Stream.Null);
                sources.Add(item.Photo.OriginalRelativePath + "+" + item.Video.OriginalRelativePath);
            }
            Check(Directory.GetFiles(archives).Length == 2 && sources.OrderBy(x => x).SequenceEqual(new[] { "A/IMG.HEIC+A/IMG.MOV", "B/IMG.HEIC+B/IMG.MOV" }),
                  "automatic AirDrop pack isolates duplicate IDs and filenames and preserves source paths");
            window.ModeBox.SelectedIndex = 1;
            window.LayoutBox.SelectedIndex = 0;
            window.InputBox.Text = packed;
            Check(window.IncludeChildFolders.IsChecked == false, "changing input resets child-folder opt-in");
            window.IncludeChildFolders.IsChecked = true;
            string restored = Path.Combine(work, "含子目录还原");
            outputSelection = restored;
            window.DestinationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await ClickAndWait(window.RunButton);
            Check(Directory.GetFiles(restored).Length == 5 && Matches(Path.Combine(restored, "TEST_001 (2).MOV"), "clip.MOV"),
                  "opt-in automatic restore includes archives in immediate children");
        }
        finally { window.Close(); }
    }
}
