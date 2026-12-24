using System.Buffers.Binary;
using System.IO.Compression;

namespace Chordly.Tests.Live;

/// <summary>Small files made in code, so a live run uploads nothing from the machine and downloads nothing.</summary>
internal static class LiveFiles
{
    /// <summary>A plain square PNG of one colour, as a data URI.</summary>
    /// <param name="size">The width and height in pixels.</param>
    public static string Png(int size)
    {
        var rows = new byte[size * (1 + (size * 3))];
        for (var y = 0; y < size; y++)
        {
            var row = rows.AsSpan(y * (1 + (size * 3)) + 1, size * 3);
            for (var x = 0; x < size; x++)
            {
                (row[x * 3], row[(x * 3) + 1], row[(x * 3) + 2]) = (0x58, 0x65, 0xF2);
            }
        }

        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(rows);
        }

        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, size);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], size);
        header[8] = 8;
        header[9] = 2;
        header[10] = header[11] = header[12] = 0;

        using var file = new MemoryStream();
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(file, "IHDR"u8, header);
        Chunk(file, "IDAT"u8, packed.ToArray());
        Chunk(file, "IEND"u8, []);
        return "data:image/png;base64," + Convert.ToBase64String(file.ToArray());
    }

    /// <summary>About a second of silence as an MP3, as a data URI.</summary>
    public static string Mp3()
    {
        // One MPEG-1 Layer III frame at 128 kbit/s and 44.1 kHz is 417 bytes; a frame of zeros after its header is silent.
        var file = new byte[417 * 38];
        for (var frame = 0; frame < 38; frame++)
        {
            ((ReadOnlySpan<byte>)[0xFF, 0xFB, 0x90, 0x64]).CopyTo(file.AsSpan(frame * 417));
        }

        return "data:audio/mpeg;base64," + Convert.ToBase64String(file);
    }

    private static void Chunk(Stream file, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        file.Write(number);
        file.Write(type);
        file.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, ~Crc(Crc(0xFFFFFFFF, type), data));
        file.Write(number);
    }

    private static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }
        }

        return crc;
    }
}
