using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows.Forms;

namespace LivePhotoArchive.Setup
{
    internal static class SetupTests
    {
        private static readonly string output = AppDomain.CurrentDomain.BaseDirectory;
        private static int passed;
        private static void Verify(bool condition, string description)
        {
            if (!condition) throw new Exception(description);
            Console.WriteLine("PASS " + description);
            passed++;
        }
        private static SetupForm Show(Func<Status[]> check, List<string> links, List<string> prompts, bool accept)
        {
            var form = new SetupForm(check, links.Add, message => { prompts.Add(message); return accept; });
            form.Show();
            Application.DoEvents();
            return form;
        }
        private static void Capture(SetupForm form, string name)
        {
            using (var image = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                image.Save(Path.Combine(output, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        private static void TestPrompts()
        {
            var links = new List<string>();
            var prompts = new List<string>();
            var state = new[] { Status.Missing, Status.Available, Status.Available };
            using (var form = Show(() => state, links, prompts, true))
            {
                Capture(form, "setup-missing");
                Verify(!form.InstallButton.Enabled && form.Download[0].Enabled && !form.Download[1].Enabled && !form.Download[2].Enabled, "Required runtime blocks installation");
                Verify(links.Single() == "https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0", "Desktop runtime page");
                form.Retry.PerformClick();
                Verify(links.Count == 1 && prompts.Count == 1, "Retry does not reopen .NET page");
                state = new[] { Status.Available, Status.Missing, Status.Missing };
                form.Retry.PerformClick();
                Verify(form.InstallButton.Enabled && !form.Download[0].Enabled && prompts.Count == 2 && prompts[1].Contains("收费"), "Extensions optional, cost warning shown");
                Verify(links.Count == 3 && links[1] == "https://apps.microsoft.com/detail/9pmmsr1cgpwg?hl=zh-CN" && links[2] == "https://apps.microsoft.com/detail/9nmzlz57r3t7?hl=zh-CN", "Both Store pages");
                form.Retry.PerformClick();
                Verify(prompts.Count == 2 && links.Count == 3, "Retry does not duplicate Store prompts");
            }
            links.Clear(); prompts.Clear();
            using (var form = Show(() => new[] { Status.Missing, Status.Available, Status.Available }, links, prompts, false))
            {
                Verify(links.Count == 0 && prompts.Count == 1, "Declining leaves browser alone");
                form.Download[0].PerformClick();
                Verify(links.Single() == Prerequisites.Links[0], "Manual download after declining");
            }
            for (int i = 1; i <= 2; i++)
            {
                links.Clear(); prompts.Clear();
                state = new[] { Status.Available, Status.Available, Status.Available };
                state[i] = Status.Missing;
                using (var form = Show(() => state, links, prompts, true))
                    Verify(form.InstallButton.Enabled && links.Single() == Prerequisites.Links[i], "Only missing package: " + i);
                links.Clear(); prompts.Clear();
                using (var form = Show(() => state, links, prompts, false))
                    Verify(form.InstallButton.Enabled && links.Count == 0 && prompts.Count == 1, "Skip package: " + i);
            }
            links.Clear(); prompts.Clear();
            state = new[] { Status.Unknown, Status.Unknown, Status.Unknown };
            using (var form = Show(() => state, links, prompts, true))
            {
                Verify(!form.InstallButton.Enabled && links.Count == 0 && prompts.Count == 0, "Unknown runtime not treated as installed");
                state[0] = Status.Available;
                form.Retry.PerformClick();
                Verify(form.InstallButton.Enabled && links.Count == 0 && prompts.Count == 0, "Unknown extension checks are nonblocking");
            }
        }
        private static string Hash(string file)
        {
            using (var stream = File.OpenRead(file))
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream));
        }
        private static void TestInstall(string runtime, string parent)
        {
            Console.WriteLine("Host: " + string.Join(", ", Prerequisites.Detect()));
            Verify(Prerequisites.Package("Microsoft.NonexistentPackageForTest") == Status.Missing, "Absent package");
            Environment.SetEnvironmentVariable("DOTNET_ROOT_X64", parent);
            Verify(Prerequisites.Detect()[0] == Status.Missing, "Empty runtime root");
            bool rejected = false;
            try { Payload.Install(parent); } catch (InvalidOperationException) { rejected = true; }
            Verify(rejected && !Directory.EnumerateFileSystemEntries(parent).Any(), "No files installed without a runtime");
            Environment.SetEnvironmentVariable("DOTNET_ROOT_X64", runtime);
            Verify(Prerequisites.Detect()[0] == Status.Available, "Real .NET 10 Desktop runtime");
            var links = new List<string>();
            var prompts = new List<string>();
            var folder = Path.Combine(parent, Payload.Name);
            using (var form = Show(() => new[] { Prerequisites.Detect()[0], Status.Available, Status.Available }, links, prompts, true))
            {
                Verify(form.InstallButton.Enabled && links.Count == 0 && prompts.Count == 0, "No prompts when ready");
                form.LocationBox.Text = parent;
                string registered = null;
                form.Register = path => { registered = path; return true; };
                form.InstallButton.PerformClick();
                Verify(registered == folder && !form.Explorer.Enabled, "Registered installed location by default");
                Verify(form.LocationBox.Text == folder && form.InstallButton.Text == "完成" && Directory.Exists(folder), "Install from dialog into a new folder");
                Capture(form, "setup-complete");
            }
            var files = Directory.GetFiles(folder);
            Verify(files.Length == 14 && files.All(file => Hash(file) == Hash(Path.Combine(output, Path.GetFileName(file)))), "All 14 installed files match build SHA-256");
            rejected = false;
            try { Payload.Install(parent); } catch (IOException) { rejected = true; }
            Verify(rejected && files.All(file => Hash(file) == Hash(Path.Combine(output, Path.GetFileName(file)))), "Repeat installation preserves existing files");
            foreach (bool optIn in new[] { false, true })
            using (var form = Show(() => new[] { Status.Available, Status.Available, Status.Available }, links, prompts, true))
            {
                form.LocationBox.Text = Path.Combine(parent, optIn ? "registration-failure" : "opt-out");
                form.Explorer.Checked = optIn;
                bool called = false;
                form.Register = path => { called = true; return false; };
                form.InstallButton.PerformClick();
                Verify(called == optIn && form.Hint.Text.Contains("注册失败") == optIn && Directory.Exists(form.LocationBox.Text),
                    optIn ? "Registration failure offers recovery" : "Opt-out skips registration");
            }
            // This machine is discarded after the build. Local tests must preserve the user's associations.
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" &&
                Environment.GetEnvironmentVariable("LIVEPA_CLEAN_VM") == "1")
            {
                using (var form = Show(() => new[] { Status.Available, Status.Available, Status.Available }, links, prompts, true))
                {
                    form.LocationBox.Text = Path.Combine(parent, "fresh-profile");
                    form.InstallButton.PerformClick();
                    var location = Microsoft.Win32.Registry.GetValue(
                        @"HKEY_CURRENT_USER\Software\LivePhotoArchive\Explorer", "Location", null) as string;
                    Verify(location != null && location.TrimEnd('\\') == form.LocationBox.Text, "Automatic Explorer registration in a clean VM");
                    foreach (var suffix in new[] { ".livepa", ".livp" })
                    using (var extension = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + suffix))
                    {
                        Verify(extension.OpenSubKey("DefaultIcon").GetValue("").ToString() ==
                            "\"" + Path.Combine(location, "LivePhotoArchive.exe") + "\",0", "Installed document icon");
                        foreach (var key in new[] { "{E357FCCD-A995-4576-B01F-234630154E96}", "{8895B1C6-B41F-4C1C-A562-0D564250836F}" })
                            Verify(extension.OpenSubKey(@"ShellEx\" + key).GetValue("") != null, "Installed Shell handler " + key);
                    }
                }
            }
            Console.WriteLine("Installed to " + folder);
        }
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                TestPrompts();
                var temp = Directory.CreateDirectory(Path.Combine(output, "安装测试 " + Guid.NewGuid().ToString("N")));
                TestInstall(args[0], temp.FullName);
                Console.WriteLine("Passed: " + passed);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
