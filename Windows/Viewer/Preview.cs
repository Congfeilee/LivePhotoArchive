using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows.Media.Imaging;
using LivePhotoArchive.Core;

namespace LivePhotoArchive.Viewer;

internal sealed class Preview : IAsyncDisposable
{
    private DirectoryInfo? folder;
    private string movieExtension = ".mov";
    public string MoviePath => Path.Combine(folder!.FullName, "motion" + movieExtension);
    public int Rotation { get; private set; }

    private static BitmapSource Decode(byte[] jpeg)
    {
        using var stream = new MemoryStream(jpeg, writable: false);
        var decoder = new JpegBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile,
                                             BitmapCacheOption.OnDemand);
        var source = decoder.Frames[0];
        if (source.PixelWidth is < 1 or > 2048 || source.PixelHeight is < 1 or > 2048)
            throw new InvalidDataException("封面尺寸超过 2048 像素限制。");
        var bitmap = new WriteableBitmap(source);
        bitmap.Freeze();
        return bitmap;
    }

    public void Prepare(string path, Action<BitmapSource> display, CancellationToken token)
    {
        using var input = LivpReader.IsLivp(path) ? File.OpenRead(path) : null;
        using var archive = input == null ? Archive.Open(path, token) : null;
        var livp = input != null ? new LivpReader(input) : null;
        if (livp != null)
        {
            movieExtension = livp.MovieExtension;
            using var photo = new MemoryStream(livp.ReadPhoto(token), writable: false);
            display(Imaging.StillImage.Decode(photo, token));
        }
        else display(Decode(archive!.PosterBytes));
        token.ThrowIfCancellationRequested();
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(true, false);
        using var user = WindowsIdentity.GetCurrent();
        security.AddAccessRule(new FileSystemAccessRule(user.User!, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        var dir = new DirectoryInfo(Path.Combine(Path.GetTempPath(), $"LivePA-{Guid.NewGuid():N}"));
        dir.Create(security);
        folder = dir;
        using var movie = File.Open(MoviePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        if (livp != null) livp.ReadMovie(movie, token);
        else archive!.VerifyOriginals(Stream.Null, movie, token);
        token.ThrowIfCancellationRequested();
        Rotation = new MovieInfo(movie).ReadRotation();
    }

    public async ValueTask DisposeAsync()
    {
        if (folder is not { } dir) return;
        for (int i = 0; ; i++)
        {
            try
            {
                File.Delete(MoviePath);
                dir.Delete();
                folder = null;
                return;
            }
            catch (Exception ex) when (i < 10 && ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(100); // WPF can release the file after Close returns.
            }
        }
    }
}
