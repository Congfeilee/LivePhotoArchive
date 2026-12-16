using System.IO;
using System.Runtime.InteropServices.ComTypes;

namespace LivePhotoArchive.Shell;

// Reduce cross-process reads to blocks and never copy a MOV to disk for an Explorer preview.
internal sealed class ReadOnlyStream(IStream source) : Stream
{
    private readonly byte[] block = new byte[65536];
    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length { get { source.Stat(out var stat, 1); return stat.cbSize; } }
    public override long Position { get => Seek(0, SeekOrigin.Current); set => Seek(value, SeekOrigin.Begin); }
    public override unsafe long Seek(long offset, SeekOrigin origin)
    {
        long result = 0;
        source.Seek(offset, (int)origin, (nint)(&result));
        return result;
    }
    public override unsafe int Read(byte[] buffer, int offset, int count)
    {
        var destination = buffer.AsSpan(offset, count);
        int read = 0;
        source.Read(block, Math.Min(block.Length, count), (nint)(&read));
        block.AsSpan(0, read).CopyTo(destination);
        return read;
    }
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
