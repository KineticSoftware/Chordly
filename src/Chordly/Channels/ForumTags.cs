using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Common;
using Chordly.Emojis;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Channels;

/// <summary>One entry of the <c>availableTags</c> argument of <c>save_channel</c>: a forum tag to add, change or delete.</summary>
public sealed record ForumTagInput(
    [property: Description("ID of the tag to change or delete. Leave out to add a new tag")] string? Id = null,
    [property: Description("Tag name (up to 20 characters; required for a new tag)")] string? Name = null,
    [property: Description("Whether only moderators can use the tag")] bool? Moderated = null,
    [property: Description("The tag's emoji: a Unicode character, or name:id for a custom emoji. An empty string removes it")] string? Emoji = null,
    [property: Description("true deletes the tag (give its id)")] bool? Delete = null)
{
    /// <summary>The most tags a forum can have.</summary>
    internal const int MaxTags = 20;

    /// <summary>The longest tag name.</summary>
    internal const int MaxNameLength = 20;

    /// <summary>Parses a comma-separated list of forum tag IDs.</summary>
    /// <param name="tagIds">The comma-separated IDs, or null.</param>
    /// <returns>The tag IDs.</returns>
    internal static List<ulong> ParseIds(string? tagIds)
    {
        List<ulong> tags = [];
        foreach (var word in ToolArguments.EnumerateWords(tagIds))
        {
            tags.Add(SnowflakeParser.Require(word, "tagIds"));
        }

        return tags;
    }

    /// <summary>Refuses tag IDs the forum does not have.</summary>
    /// <param name="forum">The forum channel.</param>
    /// <param name="tags">The tag IDs.</param>
    internal static void RequireKnown(ForumGuildChannel forum, IEnumerable<ulong> tags)
    {
        var unknown = tags.Where(t => forum.AvailableTags.All(a => a.Id != t)).ToList();
        if (unknown.Count > 0)
        {
            throw new McpException($"Unknown tag ID(s) for forum {forum.Name}: {string.Join(", ", unknown)}. get_channel on the forum lists its tags.");
        }
    }

    /// <summary>Checks the entries before anything is looked up or sent.</summary>
    /// <param name="tags">The entries, or null.</param>
    internal static void Check(List<ForumTagInput>? tags)
    {
        if (tags is null)
        {
            return;
        }

        if (tags.Count == 0)
        {
            throw new McpException("availableTags is empty: give the tags to add or change, or leave it out.");
        }

        ToolArguments.RequireEntries(tags, "availableTags", "a tag");
        foreach (var tag in tags)
        {
            if (tag.Name is not null && (tag.Name.Trim().Length == 0 || tag.Name.Trim().Length > MaxNameLength))
            {
                throw new McpException($"A tag name must be 1 to {MaxNameLength} characters.");
            }

            if (tag.Delete == true && string.IsNullOrWhiteSpace(tag.Id))
            {
                throw new McpException("To delete a tag give its id.");
            }

            if (string.IsNullOrWhiteSpace(tag.Id) && string.IsNullOrWhiteSpace(tag.Name))
            {
                throw new McpException("A new tag (no id) needs a name.");
            }

            _ = SnowflakeParser.Optional(tag.Id, "availableTags id");
        }
    }

    /// <summary>The tags a new forum starts with.</summary>
    /// <param name="tags">The entries; each is a new tag.</param>
    /// <returns>The tags in NetCord's form.</returns>
    internal static List<ForumTagProperties> ForCreate(List<ForumTagInput> tags)
    {
        var made = new List<ForumTagProperties>(tags.Count);
        foreach (var tag in tags)
        {
            if (!string.IsNullOrWhiteSpace(tag.Id) || tag.Delete == true)
            {
                throw new McpException("A forum that is being created has no tags yet: leave out id and delete.");
            }

            var properties = new ForumTagProperties(ToolArguments.RequireText(tag.Name, "availableTags name").Trim()) { Moderated = tag.Moderated };
            if (!string.IsNullOrWhiteSpace(tag.Emoji))
            {
                var emoji = EmojiParser.Parse(tag.Emoji, "availableTags emoji");
                properties.EmojiId = emoji.Id;
                properties.EmojiName = emoji.Id is null ? emoji.Name : null;
            }

            made.Add(properties);
        }

        if (made.Count > MaxTags)
        {
            throw new McpException($"A forum can have at most {MaxTags} tags.");
        }

        return made;
    }

    /// <summary>Applies the entries to a forum's current tags: changes, additions and deletions, keeping the tags not mentioned.</summary>
    /// <param name="forum">The forum being edited.</param>
    /// <param name="changes">The entries.</param>
    /// <returns>The full tag list to send, because Discord replaces the whole list.</returns>
    internal static JsonArray Merge(ForumGuildChannel forum, List<ForumTagInput> changes)
    {
        var list = new List<JsonObject>();
        foreach (var current in forum.AvailableTags)
        {
            list.Add(new JsonObject
            {
                ["id"] = current.Id.ToString(CultureInfo.InvariantCulture),
                ["name"] = current.Name,
                ["moderated"] = current.Moderated,
                ["emoji_id"] = current.EmojiId?.ToString(CultureInfo.InvariantCulture),
                ["emoji_name"] = current.EmojiName,
            });
        }

        foreach (var change in changes)
        {
            var id = SnowflakeParser.Optional(change.Id, "availableTags id");
            JsonObject? existing = null;
            if (id is { } wanted)
            {
                // A tag added earlier in this call has no ID yet.
                var key = wanted.ToString(CultureInfo.InvariantCulture);
                existing = list.Find(t => t["id"]?.GetValue<string>() == key)
                    ?? throw new McpException($"Forum {forum.Name} has no tag {id}. get_channel on the forum lists its tags.");
            }

            if (change.Delete == true)
            {
                list.Remove(existing ?? throw new McpException("To delete a tag give its id."));
                continue;
            }

            var target = existing ?? new JsonObject { ["name"] = ToolArguments.RequireText(change.Name, "availableTags name").Trim(), ["moderated"] = false, ["emoji_id"] = null, ["emoji_name"] = null };
            if (existing is null)
            {
                list.Add(target);
            }

            if (change.Name is not null)
            {
                target["name"] = change.Name.Trim();
            }

            if (change.Moderated is { } moderated)
            {
                target["moderated"] = moderated;
            }

            if (change.Emoji is not null)
            {
                if (string.IsNullOrWhiteSpace(change.Emoji))
                {
                    target["emoji_id"] = null;
                    target["emoji_name"] = null;
                }
                else
                {
                    var emoji = EmojiParser.Parse(change.Emoji, "availableTags emoji");
                    target["emoji_id"] = emoji.Id?.ToString(CultureInfo.InvariantCulture);
                    target["emoji_name"] = emoji.Id is null ? emoji.Name : null;
                }
            }
        }

        if (list.Count > MaxTags)
        {
            throw new McpException($"A forum can have at most {MaxTags} tags; this would make {list.Count}.");
        }

        return new JsonArray([.. list.Select(t => (JsonNode)t)]);
    }
}
