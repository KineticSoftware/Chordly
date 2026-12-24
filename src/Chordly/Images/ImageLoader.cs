using Chordly.Configuration;
using NetCord.Rest;
using NetCord;

namespace Chordly.Images;

/// <summary>Loads an operator-configured avatar or banner. Only PNG, JPEG and GIF files up to 8 MB are accepted.</summary>
internal static class ImageLoader
{
    internal const int MaxBytes = 8 * 1024 * 1024;

    // Written as byte arrays: a "\x89"u8 literal would be UTF-8 encoded as two bytes.
    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static ReadOnlySpan<byte> JpegSignature => [0xFF, 0xD8, 0xFF];

    /// <summary>Reads an image file and checks it is a supported format of an allowed size.</summary>
    /// <param name="path">The file to read.</param>
    /// <returns>The image and its format.</returns>
    public static ImageProperties Load(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new FileNotFoundException(SettingText.CanShowPath(path) ? $"Image file not found: {path}" : "Image file not found (its name is not shown, in case it is a token).");
        }

        if (info.Length > MaxBytes)
        {
            throw new ArgumentException($"Image {path} is {info.Length} bytes; the limit is {MaxBytes}.");
        }

        var bytes = File.ReadAllBytes(path);
        return new ImageProperties(Detect(bytes, path), bytes);
    }

    /// <summary>Tells PNG, JPEG, GIF or WebP apart by its first bytes.</summary>
    /// <param name="bytes">The start of the image.</param>
    /// <param name="description">What the image is, used in the error message for an unknown format.</param>
    /// <returns>The format.</returns>
    internal static ImageFormat Detect(ReadOnlySpan<byte> bytes, string description)
    {
        if (bytes.StartsWith(PngSignature))
        {
            return ImageFormat.Png;
        }

        if (bytes.StartsWith(JpegSignature))
        {
            return ImageFormat.Jpeg;
        }

        if (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8))
        {
            return ImageFormat.Gif;
        }

        throw new ArgumentException($"{description} is not a PNG, JPEG or GIF image.");
    }
}
