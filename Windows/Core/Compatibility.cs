using System.IO;

namespace LivePhotoArchive.Core;

public static class Compatibility
{
    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    public static long Milliseconds => Clock.ElapsedMilliseconds;

    public static string Hex(byte[] digest)
    {
#if NETFRAMEWORK
        return BitConverter.ToString(digest).Replace("-", "");
#else
        return Convert.ToHexString(digest);
#endif
    }
    public static bool DigestEquals(byte[] first, byte[] second)
    {
#if NETFRAMEWORK
        if (first.Length != second.Length) return false;
        int difference = 0;
        for (int i = 0; i < first.Length; i++) difference |= first[i] ^ second[i];
        return difference == 0;
#else
        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(first, second);
#endif
    }
#if NETFRAMEWORK
    public static void ReadExactly(this Stream input, byte[] bytes, int offset, int count)
    {
        while (count > 0)
        {
            int n = input.Read(bytes, offset, count);
            if (n == 0) throw new EndOfStreamException();
            count -= n;
            offset += n;
        }
    }
#endif
}
