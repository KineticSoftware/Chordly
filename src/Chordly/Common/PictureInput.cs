using System.Text.Json.Nodes;
using Chordly.Emojis;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Common;

/// <summary>A picture a tool was given: whether one was given, and the image (empty when the tool asked for it to be removed).</summary>
/// <param name="Given">False when the tool argument was left out, so the picture stays as it is.</param>
/// <param name="Image">The image; <see cref="ImageProperties.Empty"/> removes the picture.</param>
internal readonly record struct Picture(bool Given, ImageProperties Image)
{
    /// <summary>The picture as the value of a request body field: a data URI, or null to remove it.</summary>
    /// <returns>The JSON value.</returns>
    public JsonNode? ToJson()
        => Image.Data.IsEmpty ? null : JsonValue.Create($"data:{PictureInput.MimeType(Image.Format)};base64,{Convert.ToBase64String(Image.Data.Span)}");

    /// <summary>The image for NetCord's request objects, or null when the picture is to be left alone.</summary>
    public ImageProperties? ForNetCord => Given ? Image : null;
}

/// <summary>
/// Reads a picture a tool was given as one value: base64, a data URI or an https address. An empty value means "remove the picture".
/// The download goes through the same guarded client as emoji images.
/// </summary>
internal static class PictureInput
{
    /// <summary>The largest picture accepted (Discord's own request limit is about the same).</summary>
    internal const int MaxBytes = ImageLoader.MaxBytes;

    /// <summary>Loads a picture from a tool argument.</summary>
    /// <param name="value">Base64, a data URI, an https address, or empty text to remove the picture. Null means the picture is left alone.</param>
    /// <param name="name">The tool parameter the value came from, named in error messages.</param>
    /// <param name="what">What the picture is for, used in error messages (for example "server pictures").</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The picture.</returns>
    public static async Task<Picture> LoadAsync(string? value, string name, string what, CancellationToken cancellationToken)
    {
        if (value is null)
        {
            return default;
        }

        var text = value.Trim();
        if (text.Length == 0)
        {
            return new Picture(true, ImageProperties.Empty);
        }

        var isUrl = text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        var bytes = await EmojiImage.LoadBytesAsync(isUrl ? null : text, isUrl ? text : null, handler: null, MaxBytes, what, cancellationToken, name, name);
        try
        {
            return new Picture(true, new ImageProperties(ImageLoader.Detect(bytes, name), bytes));
        }
        catch (ArgumentException ex)
        {
            throw new McpException(ex.Message, ex);
        }
    }

    /// <summary>The MIME type of a detected image format.</summary>
    /// <param name="format">The format.</param>
    /// <returns>The MIME type.</returns>
    internal static string MimeType(ImageFormat format) => format switch
    {
        ImageFormat.Png => "image/png",
        ImageFormat.Jpeg => "image/jpeg",
        ImageFormat.Gif => "image/gif",
        ImageFormat.Webp => "image/webp",
        _ => "application/octet-stream",
    };
}
