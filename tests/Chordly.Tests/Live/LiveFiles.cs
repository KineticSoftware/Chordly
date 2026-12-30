using System.Buffers.Binary;
using System.IO.Compression;

namespace Chordly.Tests.Live;

/// <summary>Small files made in code, so a live run uploads nothing from the machine and downloads nothing.</summary>
internal static class LiveFiles
{
    private static ReadOnlySpan<byte> PngSignature => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>A plain square PNG of one colour, as a data URI.</summary>
    /// <param name="size">The width and height in pixels.</param>
    public static string Png(int size)
    {
        using var file = new MemoryStream();
        file.Write(PngSignature);
        Chunk(file, "IHDR"u8, PngHeader(size));
        Chunk(file, "IDAT"u8, PngPixels(size, 0x58, 0x65, 0xF2));
        Chunk(file, "IEND"u8, []);
        return DataUri("image/png", file.ToArray());
    }

    /// <summary>A square PNG that changes colour every half second (an APNG), as a data URI.</summary>
    /// <param name="size">The width and height in pixels.</param>
    public static string AnimatedPng(int size)
    {
        using var file = new MemoryStream();
        file.Write(PngSignature);
        Chunk(file, "IHDR"u8, PngHeader(size));
        Chunk(file, "acTL"u8, [0, 0, 0, 2, 0, 0, 0, 0]); // two frames, repeated for ever
        Chunk(file, "fcTL"u8, FrameControl(0, size));
        Chunk(file, "IDAT"u8, PngPixels(size, 0x58, 0x65, 0xF2));
        Chunk(file, "fcTL"u8, FrameControl(1, size));
        Chunk(file, "fdAT"u8, [0, 0, 0, 2, .. PngPixels(size, 0xEB, 0x45, 0x9E)]);
        Chunk(file, "IEND"u8, []);
        return DataUri("image/png", file.ToArray());
    }

    /// <summary>A square GIF that changes colour every half second, as a data URI.</summary>
    /// <param name="size">The width and height in pixels.</param>
    public static string AnimatedGif(int size)
    {
        byte[] side = [(byte)size, (byte)(size >> 8)];
        using var file = new MemoryStream();
        file.Write("GIF89a"u8);
        file.Write([.. side, .. side, 0xF0, 0, 0]); // a table of two colours follows
        file.Write([0x58, 0x65, 0xF2, 0xEB, 0x45, 0x9E]);
        file.Write([0x21, 0xFF, 11, .. "NETSCAPE2.0"u8, 3, 1, 0, 0, 0]); // repeated for ever
        for (var colour = 0; colour < 2; colour++)
        {
            file.Write([0x21, 0xF9, 4, 0, 50, 0, 0, 0]); // shown for 50 hundredths of a second
            file.Write([0x2C, 0, 0, 0, 0, .. side, .. side, 0]);
            file.WriteByte(2); // the code size, for codes of three bits
            foreach (var block in GifPixels(size * size, colour).Chunk(255))
            {
                file.WriteByte((byte)block.Length);
                file.Write(block);
            }

            file.WriteByte(0);
        }

        file.WriteByte(0x3B);
        return DataUri("image/gif", file.ToArray());
    }

    /// <summary>A plain grey square JPEG, as a data URI.</summary>
    /// <param name="size">The width and height in pixels, a multiple of 16.</param>
    public static string Jpeg(int size)
    {
        byte[] side = [(byte)(size >> 8), (byte)size];
        using var file = new MemoryStream();
        file.Write([0xFF, 0xD8]);
        file.Write([0xFF, 0xE0, 0, 16, .. "JFIF\0"u8, 1, 1, 0, 0, 1, 0, 1, 0, 0]);
        file.Write([0xFF, 0xDB, 0, 67, 0, .. Enumerable.Repeat((byte)1, 64)]);
        file.Write([0xFF, 0xC0, 0, 11, 8, .. side, .. side, 1, 1, 0x11, 0]);
        foreach (var table in (ReadOnlySpan<byte>)[0x00, 0x10])
        {
            // One code, the single bit 0: "no difference" in the first table and "the rest is nothing" in the second.
            file.Write([0xFF, 0xC4, 0, 20, table, 1, .. new byte[15], 0]);
        }

        file.Write([0xFF, 0xDA, 0, 8, 1, 1, 0, 0, 63, 0]);
        file.Write(new byte[size / 8 * (size / 8) / 4]); // a grey block of 8 by 8 is two such codes
        file.Write([0xFF, 0xD9]);
        return DataUri("image/jpeg", file.ToArray());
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

        return DataUri("audio/mpeg", file);
    }

    /// <summary>A second of silence as an OGG file (Opus), as a data URI.</summary>
    public static string Ogg()
    {
        using var file = new MemoryStream();
        OggPage(file, 0, 2, 0, [[.. "OpusHead"u8, 1, 1, 0x38, 0x01, 0x80, 0xBB, 0, 0, 0, 0, 0]]);
        OggPage(file, 1, 0, 0, [[.. "OpusTags"u8, 7, 0, 0, 0, .. "chordly"u8, 0, 0, 0, 0]]);
        byte[][] silence = [.. Enumerable.Repeat((byte[])[0xF8, 0xFF, 0xFE], 50)]; // a packet is 20 ms, or 960 samples
        OggPage(file, 2, 4, 50 * 960, silence);
        return DataUri("audio/ogg", file.ToArray());
    }

    private static string DataUri(string type, byte[] file) => "data:" + type + ";base64," + Convert.ToBase64String(file);

    /// <summary>What a PNG says of itself: its size, and that a pixel is three bytes.</summary>
    private static byte[] PngHeader(int size)
    {
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, size);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), size);
        header[8] = 8;
        header[9] = 2;
        return header;
    }

    private static byte[] PngPixels(int size, byte red, byte green, byte blue)
    {
        var rows = new byte[size * (1 + (size * 3))];
        for (var y = 0; y < size; y++)
        {
            var row = rows.AsSpan(y * (1 + (size * 3)) + 1, size * 3);
            for (var x = 0; x < size; x++)
            {
                (row[x * 3], row[(x * 3) + 1], row[(x * 3) + 2]) = (red, green, blue);
            }
        }

        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(rows);
        }

        return packed.ToArray();
    }

    /// <summary>What comes before a frame of an animated PNG: it covers the whole picture and is shown for half a second.</summary>
    private static byte[] FrameControl(int number, int size)
    {
        var control = new byte[26];
        BinaryPrimitives.WriteInt32BigEndian(control, number);
        BinaryPrimitives.WriteInt32BigEndian(control.AsSpan(4), size);
        BinaryPrimitives.WriteInt32BigEndian(control.AsSpan(8), size);
        control[21] = 1;
        control[23] = 2;
        return control;
    }

    /// <summary>Pixels of one colour as GIF codes. The table is cleared before every second pixel, so a code stays three bits.</summary>
    private static byte[] GifPixels(int count, int colour)
    {
        const int Clear = 4, End = 5;
        List<byte> packed = [];
        int bits = 0, held = 0;
        for (var i = 0; i < count; i++)
        {
            if (i % 2 == 0)
            {
                Add(Clear);
            }

            Add(colour);
        }

        Add(End);
        if (held > 0)
        {
            packed.Add((byte)bits);
        }

        return [.. packed];

        void Add(int code)
        {
            bits |= code << held;
            held += 3;
            if (held >= 8)
            {
                packed.Add((byte)bits);
                bits >>= 8;
                held -= 8;
            }
        }
    }

    private static void OggPage(MemoryStream file, int number, byte flags, long samples, byte[][] packets)
    {
        var page = new byte[27];
        "OggS"u8.CopyTo(page);
        page[5] = flags;
        BinaryPrimitives.WriteInt64LittleEndian(page.AsSpan(6), samples);
        BinaryPrimitives.WriteInt32LittleEndian(page.AsSpan(14), 1);
        BinaryPrimitives.WriteInt32LittleEndian(page.AsSpan(18), number);
        page[26] = (byte)packets.Length;
        page = [.. page, .. packets.Select(packet => (byte)packet.Length), .. packets.SelectMany(packet => packet)];
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(22), OggCrc(page));
        file.Write(page);
    }

    /// <summary>The checksum of an OGG page whose own checksum is still zero. It is not the one PNG uses.</summary>
    internal static uint OggCrc(ReadOnlySpan<byte> page)
    {
        uint crc = 0;
        foreach (var value in page)
        {
            crc ^= (uint)value << 24;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04C11DB7 : crc << 1;
            }
        }

        return crc;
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
