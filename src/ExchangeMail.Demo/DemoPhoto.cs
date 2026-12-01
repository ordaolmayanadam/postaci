using System.IO.Compression;
using System.Text;

namespace ExchangeMail.Demo;

/// <summary>
/// Made-up directory photos for the demo: a light head-and-shoulders shape on a colour taken from the address. Only
/// some people have one, as in a real directory, so rows show both photos and initials.
/// </summary>
public static class DemoPhoto
{
    private const int Size = 64;

    public static byte[]? For(string address)
    {
        var hash = Hash(address);
        if (hash % 3 == 0) return null; // no photo in the directory
        var (r, g, b) = Colors[(int)(hash / 3 % (uint)Colors.Length)];

        var raw = new byte[Size * (1 + Size * 3)];
        for (var y = 0; y < Size; y++)
        {
            var row = y * (1 + Size * 3); // each row starts with filter type 0 (none)
            for (var x = 0; x < Size; x++)
            {
                var head = Square(x - 32) + Square(y - 25) < Square(12);
                var shoulders = y > 40 && Square(x - 32) / 520.0 + Square(y - 64) / 500.0 < 1;
                var light = head || shoulders;
                var i = row + 1 + x * 3;
                raw[i] = light ? Lighter(r) : r;
                raw[i + 1] = light ? Lighter(g) : g;
                raw[i + 2] = light ? Lighter(b) : b;
            }
        }

        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        WriteBigEndian(header, 0, Size);
        WriteBigEndian(header, 4, Size);
        header[8] = 8; // bits per channel
        header[9] = 2; // RGB
        Chunk(png, "IHDR", header);
        using (var data = new MemoryStream())
        {
            using (var zlib = new ZLibStream(data, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(raw);
            Chunk(png, "IDAT", data.ToArray());
        }
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static readonly (byte R, byte G, byte B)[] Colors =
        [(0x5B, 0x6E, 0x8C), (0x7A, 0x5C, 0x4A), (0x4F, 0x7A, 0x5E), (0x8C, 0x5B, 0x76), (0x6B, 0x62, 0x8F), (0x4A, 0x72, 0x80)];

    private static int Square(int v) => v * v;
    private static byte Lighter(byte c) => (byte)(c + (255 - c) * 3 / 5);

    private static uint Hash(string s)
    {
        var h = 2166136261u; // FNV-1a: the same photo for an address on every run
        foreach (var c in s.ToLowerInvariant()) h = (h ^ c) * 16777619u;
        return h;
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        var length = new byte[4];
        WriteBigEndian(length, 0, data.Length);
        png.Write(length);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        png.Write(typeBytes);
        png.Write(data);
        var crc = new byte[4];
        WriteBigEndian(crc, 0, (int)Crc(typeBytes, data));
        png.Write(crc);
    }

    private static void WriteBigEndian(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }

    private static uint Crc(byte[] type, byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in type.Concat(data))
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }
}
