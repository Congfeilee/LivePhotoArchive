using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Windows;
using System.Text;

namespace LivePhotoArchive.Viewer;

public partial class App : System.Windows.Application
{
    private readonly CancellationTokenSource lifetime = new();
    private Mutex? instance;
    private bool owner;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Check before forwarding a file to another running instance.
        if (e.Args is ["--check-runtime"]) { Shutdown(42); return; }
        if (e.Args is ["--register-explorer"])
        {
            try
            {
                var integration = new Integration.ExplorerIntegration(AppContext.BaseDirectory);
                integration.Apply(true);
                Shutdown(integration.LivpConflict ? 2 : 0);
            }
            catch (Exception) { Shutdown(1); }
            return;
        }
        using var user = WindowsIdentity.GetCurrent();
        string channel = $"LivePhotoArchive.Workspace.{Environment.Version.Major}.{user.User}.{System.Diagnostics.Process.GetCurrentProcess().SessionId}";
        string path = e.Args.Length > 0 ? e.Args[0] : "";
        try { if (path.Length > 0) path = Path.GetFullPath(path); }
        catch (Exception ex) { System.Windows.MessageBox.Show(ex.Message); Shutdown(1); return; }
        instance = new Mutex(true, channel, out owner);
        if (!owner)
        {
            try
            {
#if NETFRAMEWORK
                using var client = new NamedPipeClientStream(".", channel, PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Identification);
#else
                using var client = new NamedPipeClientStream(".", channel, PipeDirection.Out, PipeOptions.CurrentUserOnly);
#endif
                client.Connect(2000);
#if NETFRAMEWORK
                if (!user.User!.Equals(client.GetAccessControl().GetOwner(typeof(SecurityIdentifier))))
                    throw new IOException("窗口所属用户不一致。");
#endif
                var message = Encoding.UTF8.GetBytes(path);
                client.Write(message, 0, message.Length);
                Shutdown();
                return;
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException) { /* open independently */ }
        }
        Route(path);
        if (owner) _ = Listen(channel, lifetime.Token);
    }

    private static void Route(string path)
    {
        if (path.Length == 0) ShowWorkspace();
        else if (Directory.Exists(path)) ShowWorkspace().LoadFolder(path);
        else ShowPreview(path);
    }
    internal static BatchWindow ShowWorkspace()
    {
        var window = Current.Windows.OfType<BatchWindow>().FirstOrDefault() ?? new BatchWindow();
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
        return window;
    }
    internal static void ShowPreview(string path, string? paired = null)
    {
        var window = new MainWindow();
        window.Show();
        window.Open(path, paired);
    }

    private static async Task Listen(string channel, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
#if NETFRAMEWORK
                using var identity = WindowsIdentity.GetCurrent();
                var security = new PipeSecurity();
                security.SetAccessRuleProtection(true, false);
                security.SetOwner(identity.User!);
                security.AddAccessRule(new PipeAccessRule(identity.User!, PipeAccessRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
                using var server = new NamedPipeServerStream(channel, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
#else
                using var server = new NamedPipeServerStream(channel, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
#endif
                await server.WaitForConnectionAsync(token);
                using var buffer = new MemoryStream();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(2000);
                byte[] block = new byte[4096];
                int n;
                while ((n = await server.ReadAsync(block, 0, block.Length, timeout.Token)) > 0)
                {
                    if (buffer.Length + n > 128 * 1024) throw new InvalidDataException();
                    buffer.Write(block, 0, n);
                }
                string path = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
                if (token.IsCancellationRequested || path.Contains('\0')) continue;
                Route(path);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException) { }
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        lifetime.Cancel();
        if (owner) instance?.ReleaseMutex();
        instance?.Dispose();
        base.OnExit(e);
    }
}
