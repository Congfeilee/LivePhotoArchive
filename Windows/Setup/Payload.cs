using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Collections.Generic;

namespace LivePhotoArchive.Setup
{
    internal static class Payload
    {
        internal const string Name = "LivePhotoArchive Lite 0.6.1";
        internal static string Install(string parent)
        {
            if (Prerequisites.Runtime(Prerequisites.RuntimeRoot()) != Status.Available)
                throw new InvalidOperationException("尚未检测到 .NET 10 桌面运行时 (x64)，请先安装并重新检测。");
            string destination = Path.Combine(parent, Name);
            if (Directory.Exists(destination) || File.Exists(destination))
                throw new IOException("该位置已有同名文件或文件夹。请改选其他位置，现有文件将保持不变。");
            Directory.CreateDirectory(parent);
            string staging = Path.Combine(parent, ".LivePA-" + Guid.NewGuid().ToString("N"));
            var created = new List<string>();
            Directory.CreateDirectory(staging);
            try
            {
                using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.zip"))
                using (var zip = new ZipArchive(source, ZipArchiveMode.Read))
                {
                    foreach (var item in zip.Entries)
                    {
                        if (item.Name != item.FullName || item.Name != Path.GetFileName(item.Name) ||
                            item.Name == "." || item.Name == ".." || item.Name.Contains(":")) throw new InvalidDataException();
                        string target = Path.Combine(staging, item.Name);
                        using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write))
                        {
                            created.Add(target);
                            using (var input = item.Open()) input.CopyTo(output);
                            if (output.Length != item.Length) throw new InvalidDataException("安装文件不完整。");
                        }
                    }
                }
                Directory.Move(staging, destination);
                return destination;
            }
            catch
            {
                foreach (string file in created)
                {
                    try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
                try { Directory.Delete(staging, false); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
        }
    }
}
