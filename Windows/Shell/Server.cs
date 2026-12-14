using System.Runtime.InteropServices;

namespace LivePhotoArchive.Shell;

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class Server : IClassFactory
{
    public static readonly Guid Thumbnail = new("2318BAD5-9332-4A66-89C9-01E6C671A650");
    public static readonly Guid Preview = new("3654A7AC-5304-4DCC-B330-D6787140B978");
    private readonly Control dispatcher;
    private Server(Control dispatcher) => this.dispatcher = dispatcher;
    private readonly List<WeakReference<CoverHandler>> clients = [];
    private int locks;
    internal static long LastUse = LivePhotoArchive.Core.Compatibility.Milliseconds;

    internal static nint Query(object value, Guid id)
    {
        nint unknown = Marshal.GetIUnknownForObject(value);
        try
        {
#if NETFRAMEWORK
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, ref id, out var result));
#else
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in id, out var result));
#endif
            return result;
        }
        finally { Marshal.Release(unknown); }
    }
    public int CreateInstance(nint outer, ref Guid id, out nint result)
    {
        result = 0;
        if (outer != 0) return unchecked((int)0x80040110);
        try
        {
            LastUse = LivePhotoArchive.Core.Compatibility.Milliseconds;
            var client = new CoverHandler(dispatcher);
            result = Query(client, id);
            lock (clients) clients.Add(new(client));
            return 0;
        }
        catch (Exception e) { return e.HResult; }
    }
    public int LockServer(int locked) { Interlocked.Add(ref locks, locked != 0 ? 1 : -1); return 0; }

    [DllImport("ole32.dll")] private static extern int CoRegisterClassObject(ref Guid id,
        [MarshalAs(UnmanagedType.IUnknown)] object factory, uint context, uint flags, out uint cookie);
    [DllImport("ole32.dll")] private static extern int CoRevokeClassObject(uint cookie);
    [DllImport("ole32.dll")] private static extern int CoSuspendClassObjects();

    [STAThread]
    private static int Main(string[] args)
    {
        // Check the actual x64 desktop apphost without registering COM.
        if (args is ["--check-runtime"]) return 42;
        if (!args.Contains("-Embedding", StringComparer.OrdinalIgnoreCase)) return 2;
        Application.OleRequired();
        using var dispatcher = new Control();
        _ = dispatcher.Handle;
        var factory = new Server(dispatcher);
        var id = new Guid("E650586E-51CE-4301-8744-E78647F0F905");
        // CLSCTX_LOCAL_SERVER, REGCLS_MULTIPLEUSE
        Marshal.ThrowExceptionForHR(CoRegisterClassObject(ref id, factory, 4, 1, out uint cookie));
        try
        {
            using var idle = new System.Windows.Forms.Timer { Interval = 15000 };
            idle.Tick += (_, _) =>
            {
                GC.Collect();
                lock (factory.clients)
                {
                    factory.clients.RemoveAll(w => !w.TryGetTarget(out _));
                    // Clients that exit without COM teardown can leave stale proxies for minutes.
                    if (factory.locks > 0 || factory.clients.Any(w => w.TryGetTarget(out var c) && c.HasWindow)) return;
                    if (factory.clients.Count != 0 && LivePhotoArchive.Core.Compatibility.Milliseconds - LastUse < 30000) return;
                    CoSuspendClassObjects();
                }
                Application.ExitThread();
            };
            idle.Start();
            Application.Run();
            return 0;
        }
        finally { CoRevokeClassObject(cookie); }
    }
}
