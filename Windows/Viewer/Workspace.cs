using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LivePhotoArchive.Core;
using Forms = System.Windows.Forms;

namespace LivePhotoArchive.Viewer;

public partial class BatchWindow
{
    internal sealed record Row(MediaCandidate File, MediaCandidate? Video = null)
    {
        public string Name => File.RelativePath;
        public string Kind => Video != null ? "实况照片" : IsArchive(File.Path) ? "存档" :
            File.Kind switch { "livp" => "LIVP", "photo" => "照片", "video" => "视频", _ => "其他文件" };
        public string Glyph => Kind switch { "实况照片" or "LIVP" => "\uE7B3", "存档" => "\uE7B8", "照片" => "\uEB9F", "视频" => "\uE714", _ => "\uE8A5" };
        public string Ink => Video != null || File.Livp != null ? "#0877E6" : "#687788";
        public string Note => Video != null ? "唯一标识配对 · " + Video.RelativePath :
            IsArchive(File.Path) ? "实况照片归档" : string.IsNullOrEmpty(File.Note) ? "保留原件" : File.Note;
        public string Summary => Kind + " · " + Note;
        public override string ToString() => Name + " · " + Summary;
    }

    private readonly List<Row> rows = [];
    private string? lastOutput;
    private bool closing, cleaned;
    private string previousFolder = "";
    internal Func<string?>? PickOutput { get; set; }

    public BatchWindow()
    {
        InitializeComponent();
#if NETFRAMEWORK
        Title += "   ·   .NET Framework 4.8";
#else
        Title += "   ·   .NET 10";
#endif
        IncludeChildFolders.Checked += ScopeChanged;
        IncludeChildFolders.Unchecked += ScopeChanged;
        SetBusy(false);
    }

    private string? Folder(string title, string? initial = null)
    {
#if NETFRAMEWORK
        using var dialog = new Forms.FolderBrowserDialog { Description = title, ShowNewFolderButton = true };
        if (Directory.Exists(initial)) dialog.SelectedPath = initial;
        return dialog.ShowDialog(new DialogOwner(this)) == Forms.DialogResult.OK ? dialog.SelectedPath : null;
#else
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = title, InitialDirectory = initial ?? "" };
        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
#endif
    }
#if NETFRAMEWORK
    private sealed class DialogOwner(Window window) : Forms.IWin32Window
    {
        public IntPtr Handle => new System.Windows.Interop.WindowInteropHelper(window).Handle;
    }
#endif

    private void ChooseInput(object sender, RoutedEventArgs e)
    {
        if (Folder("选择待扫描的文件夹", InputBox.Text) is string folder) LoadFolder(folder);
    }
    internal void LoadFolder(string folder)
    {
        if (operation != null || closing) return;
        InputBox.Text = folder;
        ScanClick(this, new RoutedEventArgs());
    }
    private void InputChanged(object sender, TextChangedEventArgs e)
    {
        if (InputRow == null || IncludeChildFolders == null) return;
        if (previousFolder.Length > 0 && !string.Equals(previousFolder, InputBox.Text, StringComparison.OrdinalIgnoreCase))
            IncludeChildFolders.IsChecked = false;
        previousFolder = InputBox.Text;
        SourceHint.Visibility = InputBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        InvalidateScan();
    }
    private void ScopeChanged(object sender, RoutedEventArgs e) => InvalidateScan();
    private void InvalidateScan()
    {
        scan = null;
        rows.Clear();
        Search.Clear();
        FilterRows();
        Warnings.Visibility = Visibility.Collapsed;
        Warnings.IsExpanded = false;
        ResetOutput();
        SetBusy(false);
        SetStatus((IncludeChildFolders.IsChecked == true ? "含一级子文件夹，各目录独立配对。" : "只扫描当前文件夹。") + "点击“重新扫描”更新列表。范围内的其他文件也会复制。");
    }
    private void ResetOutput()
    {
        reportPath = lastOutput = null;
        ReportButton.Visibility = OutputButton.Visibility = Visibility.Collapsed;
    }
    private void ModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CameraNote == null) return;
        bool restore = ModeBox.SelectedIndex == 1;
        LayoutRow.Visibility = restore ? Visibility.Visible : Visibility.Collapsed;
        CameraNote.Visibility = restore && LayoutBox.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        RunButton.Content = restore ? "开始还原" : "开始归档";
        UpdateOutputPreview();
    }
    private void ShowResults(ScanResult result)
    {
        var paired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in result.Pairs)
        {
            paired.Add(pair.Photo.Path);
            paired.Add(pair.Video.Path);
            rows.Add(new Row(pair.Photo, pair.Video));
        }
        foreach (var file in result.Files.Where(f => !paired.Contains(f.Path))) rows.Add(new Row(file));
        Warnings.Visibility = result.Warnings.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        Warnings.Header = $"{result.Warnings.Count} 条检查提示，无法确定的文件按原件保留";
        WarningText.Text = string.Join(Environment.NewLine, result.Warnings);
        FilterRows();
        SetStatus($"扫描完成，{result.Files.Count} 个文件，{result.Pairs.Count + result.Files.Count(f => f.Livp != null)} 组实况照片，忽略 {result.IgnoredCount} 项辅助文件或链接。" + FolderSummary(result) + " 其他普通文件也会复制。");
    }
    private void FilterChanged(object sender, TextChangedEventArgs e) => FilterRows();
    private void FilterRows()
    {
        string query = Search.Text.Trim();
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var current = Results.SelectedItem as Row;
        var visible = rows.Where(r => query.Length == 0 || r.ToString().IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
        // Keep the current player mounted while narrowing a search that still includes this item.
        bool preserve = current != null && visible.Contains(current);
        if (preserve) Results.SelectionChanged -= Selected;
        Results.ItemsSource = visible;
        ListTitle.Text = $"扫描结果   {visible.Count} 项";
        ListEmpty.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyHint.Text = query.Length > 0 ? "没有匹配的文件" : scan != null ? "该范围内没有可处理的文件" : InputBox.Text.Length > 0 ? "请重新扫描" : "选择或拖入文件夹开始扫描";
        Results.SelectedItem = preserve ? current : visible.FirstOrDefault();
        if (preserve) Results.SelectionChanged += Selected;
    }
    private void Selected(object sender, SelectionChangedEventArgs e)
    {
        if (Results.SelectedItem is not Row row)
        {
            Surface.Clear();
            Details.Visibility = Visibility.Collapsed;
            EmptyPreview.Visibility = Visibility.Visible;
            return;
        }
        EmptyPreview.Visibility = Visibility.Collapsed;
        Details.Visibility = Visibility.Visible;
        ItemName.Text = row.Name;
        Note.Text = row.Note;
        Identifier.Text = row.File.ContentIdentifier ?? "";
        Identifier.Visibility = Identifier.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Paths.Text = row.File.Path + (row.Video == null ? "" : Environment.NewLine + row.Video.Path);
        UpdateOutputPreview();
        Surface.Open(row.File.Path, row.Video?.Path);
    }
    private void UpdateOutputPreview()
    {
        if (Results.SelectedItem is not Row row) return;
        bool restore = ModeBox.SelectedIndex == 1;
        string name = Path.GetFileName(row.Name);
        string result = !restore && row.Video != null ? Path.ChangeExtension(name, ".livepa") :
            restore && LayoutBox.SelectedIndex == 1 && (IsArchive(name) || row.File.Kind is "photo" or "video") ? "DCIM/100CANON/IMG_####" :
            restore && IsArchive(name) ? "同名照片 + 视频（按归档记录）" :
            restore && row.Video != null ? name + " + " + Path.GetFileName(row.Video.Path) : name;
        if (row.File.Livp is { } info)
        {
            string stem = ArchiveRestorer.FlatStem(info.PhotoName, info.VideoName);
            result = !restore ? Path.ChangeExtension(name, ".livepa") : LayoutBox.SelectedIndex == 1 ? "DCIM/100CANON/IMG_####" :
                stem + Path.GetExtension(info.PhotoName) + " + " + stem + Path.GetExtension(info.VideoName);
        }
        else if (restore && LayoutBox.SelectedIndex == 1 && LivpReader.IsLivp(name)) result = "Preserved/" + name;
        OutputPreview.Text = "输出预览    " + result;
    }

    private static readonly SemaphoreSlim ThumbnailSlots = new(2);
    private void ThumbnailChanged(object sender, DependencyPropertyChangedEventArgs e) => LoadThumbnail(sender, new RoutedEventArgs());
    private async void LoadThumbnail(object sender, RoutedEventArgs e)
    {
        var view = (System.Windows.Controls.Image)sender;
        view.Source = null;
        if (!view.IsLoaded || view.DataContext is not Row row || (row.File.Kind != "photo" && !IsArchive(row.Name) && !LivpReader.IsLivp(row.Name))) return;
        await ThumbnailSlots.WaitAsync();
        try
        {
            if (!view.IsLoaded || !ReferenceEquals(view.DataContext, row)) return;
            var bitmap = await Task.Run(() =>
            {
                using var file = File.OpenRead(row.File.Path);
                if (LivpReader.IsLivp(row.Name))
                {
                    using var photo = new MemoryStream(new LivpReader(file).ReadPhoto(default), writable: false);
                    return Imaging.StillImage.Decode(photo, default, 132);
                }
                using Stream source = IsArchive(row.Name) ? new MemoryStream(Archive.ReadPoster(file)) : file;
                var image = new System.Windows.Media.Imaging.BitmapImage();
                image.BeginInit();
                image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 112;
                image.StreamSource = source;
                image.EndInit();
                image.Freeze();
                return image;
            });
            if (ReferenceEquals(view.DataContext, row)) view.Source = bitmap;
        }
        catch (Exception) { /* Keep the type glyph if the image cannot be decoded. */ }
        finally { ThumbnailSlots.Release(); }
    }
    private void DropFiles(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is not string[] { Length: > 0 } paths) return;
        if (Directory.Exists(paths[0])) LoadFolder(paths[0]);
        else App.ShowPreview(paths[0]);
    }
    private void OpenFile(object sender, RoutedEventArgs e)
    {
        if (MainWindow.PickFile(this) is string file) { Surface.StopMotion(); App.ShowPreview(file); }
    }
    private void SeparatePreview(object sender, RoutedEventArgs e)
    {
        if (Results.SelectedItem is Row row)
        {
            Surface.StopMotion();
            App.ShowPreview(row.File.Path, row.Video?.Path);
        }
    }
    private void WorkspaceKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            if (!e.IsRepeat) OpenFile(this, e);
        }
        else if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None && Surface.PlayButton.IsEnabled &&
                 Keyboard.FocusedElement is not (System.Windows.Controls.TextBox or System.Windows.Controls.CheckBox or System.Windows.Controls.ComboBox or System.Windows.Controls.Button))
        {
            e.Handled = true;
            if (!e.IsRepeat) Surface.SwitchMotion();
        }
    }
    private void Reveal(object sender, RoutedEventArgs e)
    {
        if (Results.SelectedItem is Row row) Explorer("/select,\"" + row.File.Path + "\"");
    }
    private void OpenOutput(object sender, RoutedEventArgs e)
    {
        if (lastOutput != null) Explorer("\"" + lastOutput + "\"");
    }
    private void Explorer(string arguments)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", arguments) { UseShellExecute = true }); }
        catch (Exception ex) { SetStatus(ex.Message); }
    }
    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (cleaned) return;
        e.Cancel = true;
        if (operation != null) { closePending = true; operation.Cancel(); return; }
        if (closing) return;
        closing = true;
        IsEnabled = false;
        await Surface.FinishAsync(this);
        cleaned = true;
        Close();
    }
    private void ConfigureExplorer(object sender, RoutedEventArgs e)
    {
        const string title = "资源管理器集成";
        try
        {
            var integration = new Integration.ExplorerIntegration(AppContext.BaseDirectory);
            bool enable = !integration.Here;
            string prompt = enable
                ? "为当前用户启用 .livepa 和 .livp 缩略图、预览窗格（Alt+P）和“打开方式”选项？\n\n保留默认应用。启用后请保留此程序文件夹。"
                : "当前版本已启用集成。要移除 .livepa 和 .livp 缩略图、预览窗格和“打开方式”选项吗？\n\n归档、原件和查看器都会保留。";
            if (enable && integration.Location is { } old) prompt += "\n\n将替换旧版本的集成位置：\n" + old;
            if (System.Windows.MessageBox.Show(this, prompt, title, MessageBoxButton.YesNo, MessageBoxImage.Question,
                    MessageBoxResult.No) != MessageBoxResult.Yes) return;
            integration.Apply(enable);
            string notice = integration.LivpConflict ? "保留了其他应用的 LIVP 注册项，部分预览可能由其他应用提供。" : "";
            System.Windows.MessageBox.Show(this, (enable ? "已启用。" : "已移除。") + notice + "请重新打开资源管理器窗口。已缓存的缩略图可能暂时保留。", title);
        }
        catch (Exception ex) { System.Windows.MessageBox.Show(this, ex.Message, title); }
    }

}
