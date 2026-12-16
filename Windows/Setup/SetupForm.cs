using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using System.Reflection;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("LivePhotoArchive.SetupTests")]
[assembly: AssemblyTitle("LivePhotoArchive 精简版安装程序")]
[assembly: AssemblyProduct("LivePhotoArchive")]
[assembly: AssemblyVersion("0.6.1.0")]

namespace LivePhotoArchive.Setup
{
    internal sealed class SetupForm : Form
    {
        internal readonly Button InstallButton = new Button();
        internal readonly Button Retry = new Button();
        internal readonly TextBox LocationBox = new TextBox();
        internal readonly Label Hint = new Label();
        internal readonly Button[] Download = new Button[3];
        private readonly Label[] states = new Label[3];
        private readonly Label locationNote;
        private readonly Button browse = new Button();
        private readonly Action<string> openPage;
        private readonly Func<Status[]> detect;
        private readonly Color teal = Color.FromArgb(0, 101, 92);
        private readonly Color gray = Color.FromArgb(74, 87, 105);
        internal readonly CheckBox Explorer = new CheckBox { Checked = true, Text = "注册 LivePA / LIVP 缩略图、预览窗格和打开方式（保留默认应用）" };
        internal Func<string, bool> Register;
        private bool RegisterExplorer(string folder)
        {
            using (var process = Process.Start(new ProcessStartInfo(Path.Combine(folder, "LivePhotoArchive.exe"), "--register-explorer") { UseShellExecute = false }))
            {
                if (!process.WaitForExit(30000)) return false;
                livpConflict = process.ExitCode == 2;
                return process.ExitCode == 0 || livpConflict;
            }
        }
        private bool livpConflict;
        private bool installed;
        private readonly Func<string, bool> confirm;
        private bool offered;

        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm(Prerequisites.Detect, null));
        }
        private Label TextAt(string text, int x, int y, int width, int height, float size, Color color)
        {
            var label = new Label { Text = text, AutoSize = false, ForeColor = color,
                Font = new Font(Font.FontFamily, size), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
            label.SetBounds(x, y, width, height);
            Controls.Add(label);
            return label;
        }
        private void PlaceButton(Button button, string caption, int x, int y, int width, EventHandler action)
        {
            button.Text = caption;
            button.SetBounds(x, y, width, 36);
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = Color.FromArgb(197, 207, 216);
            button.BackColor = Color.White;
            button.ForeColor = teal;
            button.Click += action;
            Controls.Add(button);
        }
        internal SetupForm(Func<Status[]> check, Action<string> launch, Func<string, bool> ask = null)
        {
            detect = check;
            confirm = ask ?? (message => MessageBox.Show(this, message, Text, MessageBoxButtons.YesNo,
                MessageBoxIcon.Information) == DialogResult.Yes);
            openPage = launch ?? (url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }));
            SuspendLayout();
            Register = RegisterExplorer;
            Text = "LivePhotoArchive  ·  精简版安装";
            Font = new Font("Microsoft YaHei UI", 9.5f);
            BackColor = Color.White;
            ForeColor = Color.FromArgb(24, 37, 55);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(594, 544);
            TextAt("安装 LivePhotoArchive", 22, 14, 365, 44, 17, ForeColor);
            TextAt("精简版  0.6.1   /   Windows x64", 365, 18, 214, 36, 9, gray);
            TextAt("运行环境", 24, 66, 136, 28, 11, teal);
            var tips = new[] { "必需 · 查看器和资源管理器集成都需要", "可选 · 归档 HEIC 照片时读取图像", "可选 · 解码部分 HEIC 和 MOV，商店可能收费" };
            for (int i = 0; i < 3; i++)
            {
                int row = i, y = 102 + i * 60;
                TextAt(Prerequisites.Names[i], 24, y, 305, 24, 10.5f, ForeColor);
                TextAt(tips[i], 24, y + 24, 306, 22, 9, gray);
                states[i] = TextAt("正在检测", 336, y + 5, 120, 34, 9.5f, gray);
                Download[i] = new Button();
                PlaceButton(Download[i], "微软官网", 469, y + 5, 100, delegate { Visit(row); });
            }
            Hint.SetBounds(24, 284, 546, 52);
            Hint.BackColor = Color.FromArgb(239, 247, 247);
            Hint.Padding = new Padding(8, 0, 6, 0);
            Hint.TextAlign = ContentAlignment.MiddleLeft;
            Hint.UseMnemonic = false;
            Controls.Add(Hint);
            TextAt("安装位置", 24, 346, 104, 27, 10, ForeColor);
            locationNote = TextAt("将在此位置新建 “LivePhotoArchive Lite 0.6.1” 文件夹", 112, 346, 458, 27, 9, gray);
            LocationBox.SetBounds(26, 384, 433, 30);
            LocationBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
            LocationBox.ReadOnly = true;
            Controls.Add(LocationBox);
            PlaceButton(browse, "更改…", 469, 379, 100, delegate {
                using (var dialog = new FolderBrowserDialog { SelectedPath = LocationBox.Text, Description = "选择安装位置" })
                    if (dialog.ShowDialog(this) == DialogResult.OK) LocationBox.Text = dialog.SelectedPath;
            });
            Explorer.SetBounds(26, 424, 548, 34);
            Controls.Add(Explorer);
            PlaceButton(Retry, "重新检测", 25, 485, 140, delegate {
                if (!installed) { RefreshStatus(false); return; }
                try { Process.Start(new ProcessStartInfo(LocationBox.Text) { UseShellExecute = true }); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            });
            PlaceButton(InstallButton, "安装", 414, 485, 155, Install);
            InstallButton.FlatAppearance.BorderSize = 0;
            InstallButton.EnabledChanged += delegate { InstallButton.BackColor = InstallButton.Enabled ? teal : Color.FromArgb(230, 235, 240); };
            InstallButton.ForeColor = Color.White;
            InstallButton.Enabled = false;
            Shown += delegate { RefreshStatus(true); };
            ResumeLayout(true);
        }
        private void Visit(int index)
        {
            try { openPage(Prerequisites.Links[index]); }
            catch (Exception)
            {
                using (var popup = new Form { Text = "浏览器无法打开，请复制地址", Width = 584, Height = 110,
                    StartPosition = FormStartPosition.CenterParent })
                {
                    popup.Controls.Add(new TextBox { Dock = DockStyle.Top, ReadOnly = true, Text = Prerequisites.Links[index] });
                    popup.ShowDialog(this);
                }
            }
        }
        internal void RefreshStatus(bool initial)
        {
            InstallButton.Enabled = false;
            Status[] status;
            try { status = detect(); }
            catch (Exception ex) { Hint.Text = "检测失败，请重试。" + ex.Message; return; }
            for (int i = 0; i < status.Length; i++)
            {
                bool ok = status[i] == Status.Available;
                states[i].Text = ok ? "已安装" : status[i] == Status.Unknown ? "无法确认" : "未检测到";
                states[i].ForeColor = ok ? teal : Color.FromArgb(161, 78, 12);
                Download[i].Visible = !ok;
                Download[i].Enabled = !ok;
            }
            InstallButton.Enabled = status[0] == Status.Available;
            if (!InstallButton.Enabled)
            {
                Hint.Text = status[0] == Status.Unknown ? "无法确认 .NET 10 桌面运行时，请检查安装目录的读取权限后重新检测。" :
                    "请在微软页面选择 “.NET 桌面运行时 10.0” 下的 Windows x64。\n安装完成后回到这里点击“重新检测”。无需下载 SDK。";
                if (initial && status[0] == Status.Missing)
                {
                    Update();
                    if (confirm("未检测到必需的 .NET 10 桌面运行时 (x64)。\n\n现在用浏览器打开微软官方下载页吗？请选择“.NET 桌面运行时”下的 Windows x64。")) Visit(0);
                }
            }
            else Hint.Text = status[1] == Status.Available && status[2] == Status.Available
                ? "运行环境已就绪。可在下方选择是否注册资源管理器预览。"
                : "可以继续安装。若无法处理 HEIC 或播放 HEVC，请点击对应的“微软官网”按钮获取扩展。";
            if (InstallButton.Enabled && !offered)
            {
                offered = true;
                string missing = "";
                for (int i = 1; i < status.Length; i++)
                    if (status[i] == Status.Missing) missing += "\n• " + Prerequisites.Names[i];
                if (missing != "" && confirm("未检测到以下可选扩展：" + missing +
                    "\n\n已有其他解码器时可以跳过。HEVC 扩展可能收费。是否打开对应的微软商店网页？"))
                    for (int i = 1; i < status.Length; i++)
                        if (status[i] == Status.Missing) Visit(i);
            }
        }
        private void Install(object sender, EventArgs args)
        {
            try
            {
                if (installed) { Close(); return; }
                RefreshStatus(false);
                if (!InstallButton.Enabled) return;
                string folder = Payload.Install(LocationBox.Text);
                installed = true;
                Explorer.Enabled = false;
                InstallButton.Text = "完成";
                locationNote.Text = "已安装到以下文件夹";
                LocationBox.Text = folder;
                LocationBox.SelectionStart = folder.Length;
                LocationBox.ScrollToCaret();
                browse.Enabled = false;
                Retry.Text = "打开安装目录";
                Hint.Text = "安装完成。点击“打开安装目录”，双击 LivePhotoArchive.exe 启动查看器。";
                if (Explorer.Checked)
                {
                    bool ok;
                    try { ok = Register(folder); } catch (Exception) { ok = false; }
                    Hint.Text = livpConflict ? "安装完成。已保留其他应用的 LIVP 注册项，部分预览可能由其他应用提供。" : ok ? "安装完成。已启用预览，请重新打开资源管理器窗口。" : "安装完成，但预览注册失败。请启动应用，点击“资源管理器集成…”重试并查看原因。";
                }
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
    }
}
