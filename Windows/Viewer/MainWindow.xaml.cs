using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;

namespace LivePhotoArchive.Viewer;

public partial class MainWindow : Window
{
    private bool closing, cleaned;
    public MainWindow() => InitializeComponent();

    internal static string? PickFile(Window owner)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "打开文件",
            Filter = "照片、视频与存档|*.livepa;*.livp;*.heic;*.heif;*.jpg;*.jpeg;*.png;*.tif;*.tiff;*.dng;*.mov;*.mp4;*.m4v|所有文件|*.*",
            CheckFileExists = true
        };
        return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
    }
    private void Browse(object sender, RoutedEventArgs e)
    {
        if (!closing && PickFile(this) is string path) Open(path);
    }
    internal void Open(string path, string? paired = null)
    {
        if (closing) return;
        Title = Path.GetFileName(path) + " — 实况照片预览";
        Surface.Open(path, paired);
    }
    private void OnDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] { Length: > 0 } paths)
        {
            if (Directory.Exists(paths[0])) App.ShowWorkspace().LoadFolder(paths[0]);
            else Open(paths[0]);
        }
    }

    private void OnKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Space)
        {
            e.Handled = true;
            if (!e.IsRepeat) Surface.SwitchMotion();
        }
        else if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            if (!e.IsRepeat) Browse(sender, e);
        }
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (cleaned) return;
        e.Cancel = true;
        if (closing) return;
        closing = true;
        await Surface.FinishAsync(this);
        cleaned = true;
        Close();
    }
}
