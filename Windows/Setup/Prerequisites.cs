using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace LivePhotoArchive.Setup
{
    internal enum Status { Available, Missing, Unknown }
    internal static class Prerequisites
    {
        internal static readonly string[] Links = {
            "https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0",
            "https://apps.microsoft.com/detail/9pmmsr1cgpwg?hl=zh-CN",
            "https://apps.microsoft.com/detail/9nmzlz57r3t7?hl=zh-CN"
        };
        internal static readonly string[] Names = { ".NET 10 桌面运行时 (x64)", "HEIF 图像扩展", "HEVC 视频扩展" };
        internal static string RuntimeRoot()
        {
            foreach (var name in new[] { "DOTNET_ROOT_X64", "DOTNET_ROOT" })
            {
                var path = Environment.GetEnvironmentVariable(name);
                if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path)) return path;
            }
            using (var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
            using (var key = hive.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\x64"))
            {
                string location = key == null ? null : key.GetValue("InstallLocation") as string;
                return string.IsNullOrWhiteSpace(location) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet") : location;
            }
        }
        private static bool HasFramework(string path, string native, params string[] files)
        {
            if (!Directory.Exists(path)) return false;
            foreach (string folder in Directory.GetDirectories(path, "10.0.*"))
            {
                Version version;
                if (!Version.TryParse(Path.GetFileName(folder), out version) || version.Major != 10 || version.Minor != 0 || version.Build < 0 || version.Revision >= 0) continue;
                if (Array.TrueForAll(files, name => File.Exists(Path.Combine(folder, name))) &&
                    IsX64(Path.Combine(folder, native))) return true;
            }
            return false;
        }
        // Check the machine field without loading any code from the runtime installation.
        private static bool IsX64(string path)
        {
            if (!File.Exists(path)) return false;
            using (var file = File.OpenRead(path))
            using (var reader = new BinaryReader(file))
            {
                if (file.Length < 64 || reader.ReadUInt16() != 0x5a4d) return false;
                file.Position = 60;
                uint offset = reader.ReadUInt32();
                if (offset > file.Length - 6) return false;
                file.Position = offset;
                return reader.ReadUInt32() == 0x4550 && reader.ReadUInt16() == 0x8664;
            }
        }
        private static bool HasHost(string root)
        {
            string fxr = Path.Combine(root, "host", "fxr");
            if (!Directory.Exists(fxr)) return false;
            foreach (string dir in Directory.GetDirectories(fxr))
            {
                Version version;
                if (Version.TryParse(Path.GetFileName(dir), out version) && version.Major >= 10 && IsX64(Path.Combine(dir, "hostfxr.dll"))) return true;
            }
            return false;
        }
        internal static Status Runtime(string root)
        {
            return HasFramework(Path.Combine(root, "shared", "Microsoft.WindowsDesktop.App"), "wpfgfx_cor3.dll", "PresentationFramework.dll", "System.Windows.Forms.dll", "PresentationCore.dll", "Microsoft.WindowsDesktop.App.runtimeconfig.json", "Microsoft.WindowsDesktop.App.deps.json") &&
                HasFramework(Path.Combine(root, "shared", "Microsoft.NETCore.App"), "coreclr.dll", "System.Private.CoreLib.dll", "hostpolicy.dll", "Microsoft.NETCore.App.deps.json") &&
                HasHost(root) ? Status.Available : Status.Missing;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetPackagesByPackageFamily(string family, ref uint count,
            IntPtr names, ref uint bufferSize, IntPtr buffer);
        internal static Status Package(string name)
        {
            // A missing package API must not prevent installation of the viewer.
            try { return QueryPackage(name); }
            catch (EntryPointNotFoundException) { return Status.Unknown; }
            catch (DllNotFoundException) { return Status.Unknown; }
            catch (System.Security.SecurityException) { return Status.Unknown; }
        }
        private static Status QueryPackage(string name)
        {
            uint count = 0, size = 0;
            int result = GetPackagesByPackageFamily(name + "_8wekyb3d8bbwe", ref count, IntPtr.Zero, ref size, IntPtr.Zero);
            if (result == 122 && count > 0) return Status.Available;
            if (result == 0 && count == 0) return Status.Missing;
            return Status.Unknown;
        }
        internal static Status[] Detect()
        {
            Status runtime;
            try { runtime = Runtime(RuntimeRoot()); }
            catch (UnauthorizedAccessException) { runtime = Status.Unknown; }
            catch (System.Security.SecurityException) { runtime = Status.Unknown; }
            catch (IOException) { runtime = Status.Unknown; }
            return new[] { runtime, Package("Microsoft.HEIFImageExtension"), Package("Microsoft.HEVCVideoExtension") };
        }
    }
}
