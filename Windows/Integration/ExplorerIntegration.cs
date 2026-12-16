using Microsoft.Win32;
using System.IO;
using System.Runtime.InteropServices;

namespace LivePhotoArchive.Integration;

// Only the current user's opt-in handlers and Open With candidate. No default verb on an extension.
internal sealed class ExplorerIntegration(string folder, string extension = ".livepa", string livp = ".livp")
{
    private const string Thumb = "{2318BAD5-9332-4A66-89C9-01E6C671A650}";
    private const string Preview = "{3654A7AC-5304-4DCC-B330-D6787140B978}";
    private const string Backend = "{E650586E-51CE-4301-8744-E78647F0F905}";
    private const string ProgId = "LivePhotoArchive.Document.1";
    private const string Classes = @"Software\Classes\";
    private const string State = @"Software\LivePhotoArchive\Explorer";
    private const string Previews = @"Software\Microsoft\Windows\CurrentVersion\PreviewHandlers";
    private const string ThumbKey = @"\ShellEx\{E357FCCD-A995-4576-B01F-234630154E96}";
    private const string PreviewKey = @"\ShellEx\{8895B1C6-B41F-4C1C-A562-0D564250836F}";
    private static readonly RegistryKey User = Registry.CurrentUser;
    [DllImport("shell32.dll")] private static extern void SHChangeNotify(uint change, uint flags, nint first, nint second);
    private static string? Read(string path, string name)
    {
        using var key = User.OpenSubKey(path);
        return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }
    internal string? Location => Read(State, "Location");
    internal bool Here => string.Equals(Location, folder, StringComparison.OrdinalIgnoreCase);
    internal bool LivpConflict { get; private set; }
    private record Value(string Path, string Name, string Text);
    private List<Value> Plan(string root)
    {
        string exe = Path.Combine(root, "LivePhotoArchive.exe");
        string bridge = Path.Combine(root, "LivePhotoArchive.Bridge.dll");
        string host = Path.Combine(root, "LivePhotoArchive.Shell.exe");
        var plan = new List<Value>
        {
            new(Classes + $@"CLSID\{Backend}\LocalServer32", "", $"\"{host}\" -Embedding"),
            new(Classes + $@"CLSID\{Preview}", "AppID", "{6D2B5079-2F0B-48DD-AB7F-97CEC514D30B}"),
            new(Previews, Preview, "LivePhotoArchive Preview"),
            new(Classes + ProgId, "", "LivePhotoArchive"),
            new(Classes + ProgId + @"\shell\open\command", "", $"\"{exe}\" \"%1\""),
            new(Classes + extension + @"\OpenWithProgids", ProgId, ""),
        };
        foreach (var id in new[] { Thumb, Preview })
        {
            var key = Classes + $@"CLSID\{id}\InprocServer32";
            plan.Add(new(key, "", bridge));
            plan.Add(new(key, "ThreadingModel", "Apartment"));
        }
        foreach (string association in new[] { extension, ProgId })
        {
            plan.Add(new(Classes + association + @"\DefaultIcon", "", $"\"{exe}\",0"));
            plan.Add(new(Classes + association + ThumbKey, "", Thumb));
            plan.Add(new(Classes + association + PreviewKey, "", Preview));
        }
        plan.Add(new(Classes + livp + @"\OpenWithProgids", ProgId, ""));
        plan.Add(new(Classes + livp + @"\DefaultIcon", "", $"\"{exe}\",0"));
        plan.Add(new(Classes + livp + ThumbKey, "", Thumb));
        plan.Add(new(Classes + livp + PreviewKey, "", Preview));
        plan.Add(new(State, "Location", root));
        return plan;
    }
    internal void Apply(bool enable)
    {
        using var mutex = new Mutex(false, @"Local\LivePhotoArchive.Explorer.Setup");
        if (!mutex.WaitOne(0)) throw new IOException("另一个窗口正在设置资源管理器集成。");
        try { Change(enable); }
        finally { mutex.ReleaseMutex(); }
    }
    private void Change(bool enable)
    {
        LivpConflict = false;
        string? old = Location;
        if (!enable && old == null) return;
        if (!enable && !Here) throw new IOException("请从已启用集成的版本中移除。");
        if (enable)
        {
            foreach (var name in new[] { "LivePhotoArchive.exe", "LivePhotoArchive.Bridge.dll", "LivePhotoArchive.Shell.exe" })
                if (!File.Exists(Path.Combine(folder, name))) throw new IOException("请使用完整的 Windows x64 便携包，缺少 " + name);
        }
        var expected = Plan(old ?? folder);
        var desired = Plan(folder);
        var rollback = new Stack<Action>();
        try
        {
            for (int i = 0; i < desired.Count; i++)
            {
                var item = desired[i];
                using var existing = User.OpenSubKey(item.Path);
                object? value = existing?.GetValue(item.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                bool owned = old != null && Equals(value, expected[i].Text) && existing?.GetValueKind(item.Name) == RegistryValueKind.String;
                if (enable && !owned)
                {
                    using var merged = item.Path.StartsWith(Classes) ? Registry.ClassesRoot.OpenSubKey(item.Path[Classes.Length..]) : null;
                    if (value != null || merged?.GetValue(item.Name) != null)
                    {
                        // A third-party LIVP icon/handler must not block independent LivePA registration.
                        if (item.Path.StartsWith(Classes + livp + "\\", StringComparison.OrdinalIgnoreCase))
                        {
                            LivpConflict = true;
                            continue;
                        }
                        throw new IOException("已存在其他应用的注册信息，未覆盖。\n" + item.Path);
                    }
                }
                if (!enable && !owned) continue;
                if (enable && Equals(value, item.Text)) continue;
                string? previous = value as string;
                rollback.Push(() => Write(item, previous));
                Write(item, enable ? item.Text : null);
            }
        }
        catch { while (rollback.Count > 0) rollback.Pop()(); throw; }
        SHChangeNotify(0x08000000, 0, 0, 0);
    }
    private static void Write(Value item, string? text)
    {
        if (text != null)
        {
            using var key = User.CreateSubKey(item.Path);
            key.SetValue(item.Name, text, RegistryValueKind.String);
            return;
        }
        using (var key = User.OpenSubKey(item.Path, true)) key?.DeleteValue(item.Name, false);
        string path = item.Path;
        while (path != Previews && path != @"Software\Classes" && path != @"Software\Classes\CLSID" && path != "Software")
        {
            using (var key = User.OpenSubKey(path))
                if (key == null || key.ValueCount != 0 || key.SubKeyCount != 0) break;
            User.DeleteSubKey(path, false);
            path = path[..path.LastIndexOf('\\')];
        }
    }
}
