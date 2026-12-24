using System.ComponentModel;
using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Messages;

/// <summary>A simple embed. Every part is optional but at least one text part is needed.</summary>
public sealed record EmbedInput
{
    [Description("Embed title (max 256 characters)")] public string? Title { get; init; }

    [Description("Embed text (max 4096 characters)")] public string? Description { get; init; }

    [Description("Makes the title a link")] public string? Url { get; init; }

    [Description("Side-bar colour as an integer, e.g. 16711680 for red")] public int? Color { get; init; }

    [Description("Footer text (max 2048 characters)")] public string? Footer { get; init; }

    [Description("Large image address (https). Discord fetches it, this server does not")] public string? ImageUrl { get; init; }

    [Description("Small image address (https). Discord fetches it, this server does not")] public string? ThumbnailUrl { get; init; }

    [Description("Up to 25 name/value fields")] public IReadOnlyList<EmbedFieldInput>? Fields { get; init; }

    /// <summary>Turns the embed a tool was given into Discord's embed, refusing one with no title, description or field.</summary>
    /// <returns>The embed to send.</returns>
    internal EmbedProperties ToProperties()
    {
        if (Fields is not null)
        {
            ToolArguments.RequireEntries(Fields, "embed.fields", "a field with name and value");
        }

        if (string.IsNullOrWhiteSpace(Title) && string.IsNullOrWhiteSpace(Description) && (Fields is null || Fields.Count == 0))
        {
            throw new McpException("embed needs at least a title, a description or a field.");
        }

        if (Title is { Length: > 256 } || Description is { Length: > 4096 } || Footer is { Length: > 2048 } || Fields is { Count: > 25 })
        {
            throw new McpException("embed is too long: title 256, description 4096, footer 2048 characters, 25 fields at most.");
        }

        return new EmbedProperties
        {
            Title = Title,
            Description = Description,
            Url = HttpsOrNull(Url, "embed.url"),
            Color = Color is { } rgb ? new NetCord.Color(rgb & 0xFFFFFF) : default,
            Footer = string.IsNullOrWhiteSpace(Footer) ? null : new EmbedFooterProperties { Text = Footer },
            Image = HttpsOrNull(ImageUrl, "embed.imageUrl") is { } image ? new EmbedImageProperties(image) : null,
            Thumbnail = HttpsOrNull(ThumbnailUrl, "embed.thumbnailUrl") is { } thumbnail ? new EmbedThumbnailProperties(thumbnail) : null,
            Fields = Fields?.Select(f => new EmbedFieldProperties { Name = ToolArguments.RequireText(f.Name, "embed field name"), Value = ToolArguments.RequireText(f.Value, "embed field value"), Inline = f.Inline }).ToArray(),
        };
    }

    /// <summary>Accepts an https address only; empty text means none.</summary>
    /// <param name="value">The address text.</param>
    /// <param name="name">The tool parameter name for the error message.</param>
    /// <returns>The address, or null when none was given.</returns>
    internal static string? HttpsOrNull(string? value, string name)
        => string.IsNullOrWhiteSpace(value)
            ? null
            : Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
                ? uri.AbsoluteUri
                : throw new McpException($"{name} must be an https address.");
}

public sealed record EmbedFieldInput
{
    [Description("Field name")] public required string Name { get; init; }

    [Description("Field text")] public required string Value { get; init; }

    [Description("Show next to the previous field")] public bool Inline { get; init; }
}

/// <summary>A poll attached to a message.</summary>
public sealed record PollInput
{
    [Description("The question (max 300 characters)")] public required string Question { get; init; }

    [Description("2 to 10 answers (max 55 characters each)")] public required IReadOnlyList<string> Answers { get; init; }

    [Description("How long the poll runs, 1 to 768 hours (default 24)")] public int? DurationHours { get; init; }

    [Description("Let people pick more than one answer")] public bool AllowMultiselect { get; init; }

    /// <summary>Turns the poll a tool was given into Discord's poll, checking the question, answers and duration.</summary>
    /// <returns>The poll to send.</returns>
    internal MessagePollProperties ToProperties()
    {
        ToolArguments.RequireText(Question, "poll.question");
        if (Question.Length > 300)
        {
            throw new McpException("poll.question is at most 300 characters.");
        }

        if (Answers is null || Answers.Count is < 2 or > 10 || Answers.Any(a => string.IsNullOrWhiteSpace(a) || a.Length > 55))
        {
            throw new McpException("poll.answers needs 2 to 10 answers of 1 to 55 characters.");
        }

        return new MessagePollProperties(new MessagePollMediaProperties { Text = Question }, Answers.Select(a => new MessagePollAnswerProperties(new MessagePollMediaProperties { Text = a })).ToArray())
        {
            DurationInHours = ToolArguments.OptionalRange(DurationHours, 1, 768, "poll.durationHours"),
            AllowMultiselect = AllowMultiselect,
        };
    }
}
