#if NETFRAMEWORK
using System.Text;

namespace LivePhotoArchive.Core;

// Framework's ZipArchive writes DEFLATE even with NoCompression. v1 requires
// STORE and final local headers. Seek back for the CRC and size after each entry.
public sealed class StoreWriter(Stream stream) : IDisposable
{
    private readonly BinaryWriter writer = new(stream, Encoding.UTF8, leaveOpen: true);
    private readonly List<(byte[] Name, uint Offset, uint Size, uint Crc)> entries = [];

    private void Header(byte[] name, uint size, uint crc)
    {
        writer.Write((ushort)20);
        writer.Write((ushort)0x800); // UTF-8
        writer.Write((ushort)0); // STORE
        writer.Write(0x00210000u); // DOS 1980-01-01
        writer.Write(crc);
        writer.Write(size);
        writer.Write(size);
        writer.Write(checked((ushort)name.Length));
        writer.Write((ushort)0);
    }

    public void Add(string name, Action<Stream> write)
    {
        var bytes = Encoding.UTF8.GetBytes(name);
        uint offset = checked((uint)stream.Position);
        writer.Write(0x04034b50u);
        Header(bytes, 0, 0);
        writer.Write(bytes);
        long start = stream.Position;
        using var content = new Content(stream);
        write(content);
        long end = stream.Position;
        uint size = checked((uint)(end - start));
        stream.Position = offset + 4L;
        Header(bytes, size, ~content.Crc);
        stream.Position = end;
        entries.Add((bytes, offset, size, ~content.Crc));
    }

    public void Dispose()
    {
        uint start = checked((uint)stream.Position);
        foreach (var entry in entries)
        {
            writer.Write(0x02014b50u);
            writer.Write((ushort)20);
            Header(entry.Name, entry.Size, entry.Crc);
            writer.Write(0u); // comment length and disk number
            writer.Write((ushort)0);
            writer.Write(0u);
            writer.Write(entry.Offset);
            writer.Write(entry.Name);
        }
        uint length = checked((uint)(stream.Position - start));
        writer.Write(0x06054b50u);
        writer.Write(0u);
        writer.Write(checked((ushort)entries.Count));
        writer.Write((ushort)entries.Count);
        writer.Write(length);
        writer.Write(start);
        writer.Write((ushort)0);
        writer.Dispose();
    }

    private sealed class Content(Stream target) : Stream
    {
        public uint Crc = uint.MaxValue;
        public override void Write(byte[] buffer, int offset, int count)
        {
            target.Write(buffer, offset, count);
            Crc = Archive.UpdateCrc(Crc, buffer.AsSpan(offset, count));
        }
        public override void Flush() => target.Flush();
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
#endif
