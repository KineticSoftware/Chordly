using Chordly.Common;
using ModelContextProtocol;
using NetCord;

namespace Chordly.Channels;

/// <summary>The arguments of <c>set_stage_instance</c>.</summary>
internal static class StageSettings
{
    private const int MaxTopicLength = 120;

    /// <summary>Reads the privacy word.</summary>
    /// <param name="privacy">guild_only or public, or null.</param>
    /// <returns>The privacy level, or null when none was given.</returns>
    public static StageInstancePrivacyLevel? ParsePrivacy(string? privacy)
        => privacy is null ? null : (privacy.Trim().ToLowerInvariant() switch
        {
            "guild_only" or "guild" => StageInstancePrivacyLevel.GuildOnly,
            "public" => StageInstancePrivacyLevel.Public,
            _ => throw new McpException("privacy must be 'guild_only' or 'public'."),
        });

    /// <summary>Refuses a topic that is empty or too long; a topic that was not given passes.</summary>
    /// <param name="topic">The topic, or null.</param>
    public static void CheckTopic(string? topic)
    {
        if (topic is not null)
        {
            ToolArguments.RequireText(topic, nameof(topic));
            if (topic.Trim().Length > MaxTopicLength)
            {
                throw new McpException($"topic is {topic.Trim().Length} characters; Discord allows at most {MaxTopicLength}.");
            }
        }
    }
}
