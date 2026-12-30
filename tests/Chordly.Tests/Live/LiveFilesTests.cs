using System.Buffers.Binary;
using System.Text;
using Chordly.Emojis;
using Chordly.Images;
using NetCord;

namespace Chordly.Tests.Live;

/// <summary>The files the live run sends are what they say they are, as far as that can be told without Discord.</summary>
public class LiveFilesTests
{
    private static byte[] Bytes(string uri) => RemoteImage.Decode(uri, 512 * 1024, "the live run");

    [Fact]
    public void Each_picture_is_the_format_its_type_says()
    {
        Assert.Equal(ImageFormat.Png, ImageLoader.Detect(Bytes(LiveFiles.Png(64)), "png"));
        Assert.Equal(ImageFormat.Png, ImageLoader.Detect(Bytes(LiveFiles.AnimatedPng(64)), "apng"));
        Assert.Equal(ImageFormat.Gif, ImageLoader.Detect(Bytes(LiveFiles.AnimatedGif(64)), "gif"));
        Assert.Equal(ImageFormat.Jpeg, ImageLoader.Detect(Bytes(LiveFiles.Jpeg(64)), "jpeg"));
    }

    [Fact]
    public void An_animated_PNG_has_two_frames_before_its_end()
    {
        var file = Bytes(LiveFiles.AnimatedPng(320));
        List<string> chunks = [];
        for (var at = 8; at < file.Length;)
        {
            chunks.Add(Encoding.ASCII.GetString(file, at + 4, 4));
            at += 12 + BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
        }

        Assert.Equal(["IHDR", "acTL", "fcTL", "IDAT", "fcTL", "fdAT", "IEND"], chunks);
    }

    [Theory]
    [InlineData(64)]
    [InlineData(320)]
    public void A_GIF_has_two_frames_of_every_pixel(int size)
    {
        var file = Bytes(LiveFiles.AnimatedGif(size));
        var at = 13 + 6 + 19; // the header, two colours and how often it repeats
        for (var frame = 0; frame < 2; frame++)
        {
            Assert.Equal([0x21, 0xF9], file[at..(at + 2)]);
            Assert.Equal(0x2C, file[at + 8]);
            Assert.Equal(2, file[at + 18]);
            at += 19;
            List<byte> codes = [];
            while (file[at] != 0)
            {
                codes.AddRange(file[(at + 1)..(at + 1 + file[at])]);
                at += 1 + file[at];
            }

            at++;
            Assert.Equal(size * size, Pixels(codes, frame));
        }

        Assert.Equal(0x3B, file[at]);
        Assert.Equal(at + 1, file.Length);
    }

    /// <summary>How many pixels of a colour the three-bit codes hold before the one that ends them.</summary>
    private static int Pixels(List<byte> codes, int colour)
    {
        var pixels = 0;
        for (var bit = 0; ; bit += 3)
        {
            var pair = codes[bit / 8] | ((bit / 8) + 1 < codes.Count ? codes[(bit / 8) + 1] << 8 : 0);
            var code = (pair >> (bit % 8)) & 7;
            if (code == 5)
            {
                return pixels;
            }

            Assert.True(code == 4 || code == colour);
            pixels += code == colour ? 1 : 0;
        }
    }

    [Fact]
    public void A_JPEG_has_every_block_and_an_end()
    {
        var file = Bytes(LiveFiles.Jpeg(64));

        Assert.Equal([0xFF, 0xD9], file[^2..]);
        Assert.Equal(new byte[16], file[^18..^2]); // 64 blocks of two bits
        Assert.Equal([0xFF, 0xDA], file[^28..^26]);
    }

    [Fact]
    public void Each_OGG_page_has_its_own_checksum_and_the_sound_type_is_seen()
    {
        var file = Bytes(LiveFiles.Ogg());
        var pages = 0;
        for (var at = 0; at < file.Length; pages++)
        {
            var segments = file[at + 26];
            var length = 27 + segments + file.AsSpan(at + 27, segments).ToArray().Sum(size => size);
            var page = file[at..(at + length)];
            var crc = BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(22));
            page.AsSpan(22, 4).Clear();
            Assert.Equal(LiveFiles.OggCrc(page), crc);
            at += length;
        }

        Assert.Equal(3, pages);
        Assert.StartsWith("data:audio/ogg;base64,", Soundboard.DataUri(file), StringComparison.Ordinal);
        Assert.StartsWith("data:audio/mpeg;base64,", Soundboard.DataUri(Bytes(LiveFiles.Mp3())), StringComparison.Ordinal);
    }

    [Fact]
    public void The_OGG_checksum_is_the_one_the_format_uses()
    {
        // The published check value of CRC-32 with this polynomial, starting from zero and not turned round.
        Assert.Equal(0x89A1897Fu, LiveFiles.OggCrc("123456789"u8));
    }
}
