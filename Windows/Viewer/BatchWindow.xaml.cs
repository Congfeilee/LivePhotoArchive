using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using LivePhotoArchive.Core;

namespace LivePhotoArchive.Viewer;

public partial class BatchWindow : Window
{
    private CancellationTokenSource? operation;
    private ScanResult? scan;
    private string? reportPath;
    private bool closePending;

    private async void ScanClick(object sender, RoutedEventArgs e) => await ExecuteAsync(scanOnly: true);
    private void ChooseOutput(object sender, RoutedEventArgs e)
    {
        if (operation != null || closing) return;
        string? output = PickOutput != null ? PickOutput() : Folder("选择输出位置，已有文件和原片均保留", lastOutput);
        if (output == null) return;
        OutputBox.Text = output;
        DestinationHint.Visibility = Visibility.Collapsed;
        ResetOutput();
        SetBusy(false);
    }
    private async void RunClick(object sender, RoutedEventArgs e)
    {
        if (operation == null && !closing && RunButton.IsEnabled) await ExecuteAsync(false, OutputBox.Text);
    }

    private async Task ExecuteAsync(bool scanOnly, string output = "")
    {
        if (operation != null) return;
        // Only the dispatcher thread may read WPF controls. Keep one snapshot for
        // validation, automatic scan, processing and the operation report.
        string input = InputBox.Text;
        bool includeChildFolders = IncludeChildFolders.IsChecked == true;
        string mode = ModeBox.SelectedIndex == 0 ? "pack" : "restore";
        var layout = LayoutBox.SelectedIndex == 1 ? RestoreLayout.Camera : RestoreLayout.Flat;
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        operation = cancellation;
        SetBusy(true);
        bool processing = false;
        try
        {
            if (string.IsNullOrWhiteSpace(input) || (!scanOnly && string.IsNullOrWhiteSpace(output)))
            {
                SetStatus("请选择输入和输出文件夹。");
                return;
            }
            input = Path.GetFullPath(input);
            if (!scanOnly)
            {
                output = Path.GetFullPath(output);
                if (!ValidateFolders(input, output, out string message)) { SetStatus(message); return; }
            }
            ResetOutput();
            if (scanOnly || scan == null || !string.Equals(scan.Root, input, StringComparison.OrdinalIgnoreCase))
            {
                scan = null;
                rows.Clear();
                FilterRows();
                Warnings.Visibility = Visibility.Collapsed;
                EmptyHint.Text = "正在扫描…";
                SetStatus("正在扫描并读取媒体元数据…");
                var result = await Task.Run(() => BatchEngine.Scan(input, token, includeChildFolders), token);
                token.ThrowIfCancellationRequested();
                scan = result;
                ShowResults(result);
            }
            if (scanOnly || scan.Files.Count == 0) return;

            processing = true;
            SetStatus("正在处理文件…");
            var current = scan;
            var started = DateTimeOffset.UtcNow;
            var entries = new List<OperationEntry>();
            var dispatcher = Dispatcher;
            void ReportProgress(int done, int total) => dispatcher.Invoke(() =>
            {
                Progress.IsIndeterminate = false;
                Progress.Value = done * 100d / total;
                SetStatus($"已处理 {done}/{total} 个文件");
            });
            try
            {
                await Task.Run(() => RunOperation(current, output, mode, layout, token, entries, ReportProgress), token);
                int kept = entries.Count(x => x.Action == "preserved");
                string notice = kept == 0 ? "" : $"{kept} 项原样保留，原因见操作记录。";
                SetStatus($"处理结束，{entries.Count(x => x.Error == null)} 项成功，{entries.Count(x => x.Action == "failed")} 项失败。" + notice + FolderSummary(current));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { entries.Add(new([], [], "failed", ex.Message)); throw; }
            finally
            {
                var report = new OperationReport(1, started, mode, input, output,
                    current.Warnings.ToArray(), entries.ToArray(), token.IsCancellationRequested);
                reportPath = BatchEngine.SaveReport(report);
                if (!string.IsNullOrEmpty(reportPath)) ReportButton.Visibility = Visibility.Visible;
                if (Directory.Exists(output)) { lastOutput = output; OutputButton.Visibility = Visibility.Visible; }
            }
        }
        catch (OperationCanceledException) { SetStatus(processing ? "操作已取消，已完成的文件保持完整。" : "扫描已取消。"); }
        catch (Exception ex) { SetStatus((processing ? "操作失败  " : "扫描失败  ") + ex.Message); }
        finally
        {
            if (processing && string.IsNullOrEmpty(reportPath)) SetStatus(StatusText.Text + "  ·  报告无法写入本机应用数据目录。");
            if (scan == null) FilterRows();
            operation = null;
            SetBusy(false);
            if (closePending) Close();
        }
    }

    private static string FolderSummary(ScanResult scan) => scan.SkippedFolders == 0
        ? "" : $" 未进入 {scan.SkippedFolders} 个子文件夹。";

    internal static void RunOperation(ScanResult current, string output, string mode, RestoreLayout layout,
        CancellationToken token, List<OperationEntry> entries, Action<int, int> reportProgress,
        Func<string, CancellationToken, byte[]>? livpPoster = null)
    {
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(output);
        var paired = current.Pairs.SelectMany(p => new[] { p.Photo.Path, p.Video.Path }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int total = Math.Max(1, current.Files.Count); int done = 0;
        if (mode == "pack")
        {
            foreach (var pair in current.Pairs)
            {
                token.ThrowIfCancellationRequested(); var outputs = new List<string>();
                try
                {
                    byte[] poster = CreatePoster(pair.Photo.Path, token);
                    outputs.Add(ArchiveWriter.Create(pair, output, poster, token));
                    entries.Add(new([pair.Photo.RelativePath, pair.Video.RelativePath], [Path.GetFileName(outputs[0])], "packed", null));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    foreach (var file in outputs) try { File.Delete(file); } catch { }
                    var preserved = new List<string>();
                    try
                    {
                        preserved.Add(CopyUnique(pair.Photo.Path, output, token));
                        preserved.Add(CopyUnique(pair.Video.Path, output, token));
                        entries.Add(new([pair.Photo.RelativePath, pair.Video.RelativePath], preserved.Select(Path.GetFileName).ToArray()!, "preserved", "归档未生成，已保留原片。" + ex.Message));
                    }
                    catch (Exception copyError)
                    {
                        foreach (var file in preserved) try { File.Delete(file); } catch { }
                        if (copyError is OperationCanceledException) throw;
                        entries.Add(new([pair.Photo.RelativePath, pair.Video.RelativePath], [], "failed", ex.Message + " 原片复制也失败：" + copyError.Message));
                    }
                }
                done += 2; reportProgress(done, total);
            }
        }
        foreach (var item in current.Files)
        {
            if (mode == "pack" && paired.Contains(item.Path)) continue;
            token.ThrowIfCancellationRequested();
            try
            {
                if (LivpReader.IsLivp(item.Path))
                {
                    ProcessLivp(item, output, mode, layout, token, entries, livpPoster ?? CreatePoster);
                }
                else if (mode == "restore" && IsArchive(item.Path))
                {
                    string[] made;
                    try { made = ArchiveRestorer.Restore(item.Path, output, layout, token); }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        string copy = CopyUnique(item.Path, Path.Combine(output, "Preserved"), token);
                        entries.Add(new([item.RelativePath], [BatchEngine.Relative(copy, output)], "preserved", ex.Message));
                        made = [];
                    }
                    if (made.Length > 0)
                        entries.Add(new([item.RelativePath], made.Select(p => BatchEngine.Relative(p, output)).ToArray(), "restored", null));
                }
                else
                {
                    string copied;
                    if (mode == "restore" && layout == RestoreLayout.Camera && item.Kind is "photo" or "video")
                        copied = ArchiveRestorer.RestoreStandalone(item.Path, ArchiveRestorer.NormalizeCameraRoot(output, RestoreLayout.Camera), token);
                    else
                    {
                        var copyRoot = mode == "restore" && layout == RestoreLayout.Camera ? Path.Combine(output, "Preserved") : output;
                        copied = CopyUnique(item.Path, copyRoot, token);
                    }
                    entries.Add(new([item.RelativePath], [BatchEngine.Relative(copied, output)], "copied", null));
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { entries.Add(new([item.RelativePath], [], "failed", ex.Message)); }
            done++; reportProgress(done, total);
        }
    }

    private static void ProcessLivp(MediaCandidate item, string output, string mode, RestoreLayout layout,
        CancellationToken token, List<OperationEntry> entries, Func<string, CancellationToken, byte[]> createPoster)
    {
        bool camera = mode == "restore" && layout == RestoreLayout.Camera;
        void Preserve(string reason)
        {
            string copy = CopyUnique(item.Path, camera ? Path.Combine(output, "Preserved") : output, token);
            entries.Add(new([item.RelativePath], [BatchEngine.Relative(copy, output)], "preserved", reason));
        }
        if (item.Livp == null) { Preserve(item.Note); return; }
        // Re-open and compare the entire container. A changed source must not produce any output.
        using var pair = LivpReader.Validate(item.Path, token, item.Livp);
        string[] made;
        if (mode == "pack")
        {
            byte[] poster;
            try { poster = createPoster(pair.Media.Photo.Path, token); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Preserve("无法生成 LIVP 封面，已保留原包。请检查 HEIF 图像扩展。" + ex.Message);
                return;
            }
            made = [ArchiveWriter.ConvertLivp(pair, item.Path, output, poster, token)];
        }
        else made = ArchiveRestorer.RestoreLivp(pair, output, layout, token);
        entries.Add(new([item.RelativePath], made.Select(p => BatchEngine.Relative(p, output)).ToArray(),
            mode == "pack" ? "packed" : "restored", null, "LIVP 元数据验证通过"));
    }

    private static string CopyUnique(string source, string output, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(output);
        string name = Path.GetFileName(source), stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name);
        string target = Path.Combine(output, name); int n = 2;
        while (File.Exists(target) || Directory.Exists(target)) target = Path.Combine(output, $"{stem} ({n++}){ext}");
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.SequentialScan);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var destination = new FileStream(target, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 131072, FileOptions.SequentialScan);
        try
        {
            using (destination)
            {
                byte[] buffer = new byte[131072];
                byte[] Digest(Stream stream, Stream? copyTo = null)
                {
                    int read;
                    while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        copyTo?.Write(buffer, 0, read);
                        sha.AppendData(buffer, 0, read);
                    }
                    token.ThrowIfCancellationRequested();
                    return sha.GetHashAndReset();
                }
                var expected = Digest(input, destination);
                destination.Flush(true);
                destination.Position = 0;
                if (!Compatibility.DigestEquals(expected, Digest(destination)))
                    throw new IOException("复制后的文件 SHA-256 校验失败。");
            }
            return target;
        }
        catch { try { File.Delete(target); } catch { } throw; }
    }

    internal static BitmapSource ReadStill(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Imaging.StillImage.Decode(stream, token);
    }

    internal static byte[] CreatePoster(string path, CancellationToken token)
    {
        var image = ReadStill(path, token);
        var encoder = new JpegBitmapEncoder { QualityLevel = 90 }; encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = new MemoryStream(); encoder.Save(output); return output.ToArray();
    }

    private static bool IsArchive(string path) => Path.GetExtension(path).ToLowerInvariant() is ".livepa";

    private static bool ValidateFolders(string input, string output, out string error)
    {
        error = "";
        if (!Directory.Exists(input)) { error = "请选择存在的输入文件夹。"; return false; }
        input = input.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        output = output.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (input.StartsWith(output, StringComparison.OrdinalIgnoreCase) || output.StartsWith(input, StringComparison.OrdinalIgnoreCase))
        { error = "输入和输出文件夹不能相同，也不能互相包含。"; return false; }
        return true;
    }

    private void CancelClick(object sender, RoutedEventArgs e) => operation?.Cancel();
    private void OpenReport(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(BatchEngine.ReportDirectory);
            if (!string.IsNullOrWhiteSpace(reportPath) && File.Exists(reportPath)) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{reportPath}\"") { UseShellExecute = true });
            else Process.Start(new ProcessStartInfo("explorer.exe", BatchEngine.ReportDirectory) { UseShellExecute = true });
        }
        catch (Exception ex) { System.Windows.MessageBox.Show(this, ex.Message, "LivePhotoArchive"); }
    }
    private void SetStatus(string value) => StatusText.Text = value;
    private void SetBusy(bool busy)
    {
        InputRow.IsEnabled = ChooseButton.IsEnabled = OptionsRow.IsEnabled = !busy;
        ScanButton.IsEnabled = !busy && InputBox.Text.Length > 0;
        RunButton.IsEnabled = ScanButton.IsEnabled && OutputBox.Text.Length > 0;
        CancelButton.IsEnabled = busy;
        Progress.Visibility = CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Progress.IsIndeterminate = busy;
        Progress.Value = 0;
    }
}
