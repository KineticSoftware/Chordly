using Chordly.Images;

namespace Chordly.Tests.Images;

/// <summary>Loading identity images from files.</summary>
public class ImageLoaderTests
{
    [Fact]
    public void Image_loader_only_accepts_png_jpeg_and_gif()
    {
        Assert.Equal(NetCord.ImageFormat.Png, ImageLoader.Detect([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], "x"));
        Assert.Equal(NetCord.ImageFormat.Jpeg, ImageLoader.Detect([0xFF, 0xD8, 0xFF, 0xE0], "x"));
        Assert.Equal(NetCord.ImageFormat.Gif, ImageLoader.Detect("GIF89a"u8, "x"));
        Assert.Throws<ArgumentException>(() => ImageLoader.Detect("MZ-not-an-image"u8, "x"));
    }

    [Theory]
    [InlineData("a-long-token-like-text-here", false)]
    [InlineData("no-such-picture.png", true)]
    public void A_missing_file_is_named_only_when_its_name_cannot_be_a_token(string path, bool named)
    {
        var refused = Assert.Throws<FileNotFoundException>(() => ImageLoader.Load(path));

        Assert.Equal(named, refused.Message.Contains(path, StringComparison.Ordinal));
    }
}
