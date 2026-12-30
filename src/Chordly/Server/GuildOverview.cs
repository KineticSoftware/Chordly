using System.Text.Json;
using Chordly.Common;
using NetCord;

namespace Chordly.Server;

/// <summary>
/// What <c>get_server</c> shows of the server itself, copied out of Discord's answer so that the answer's buffer can go back to the
/// pool before the channel list, which is larger, is read.
/// </summary>
/// <param name="Id">ID of the server.</param>
/// <param name="Name">Its name.</param>
/// <param name="OwnerId">ID of its owner.</param>
/// <param name="Members">The approximate member count, or null when Discord leaves it out.</param>
/// <param name="Boosts">The number of boosts, or null when Discord leaves it out.</param>
/// <param name="Tier">The boost tier.</param>
/// <param name="Verification">The verification level.</param>
/// <param name="Notifications">The default notification setting.</param>
/// <param name="ContentFilter">The explicit content filter.</param>
/// <param name="Locale">The preferred locale.</param>
/// <param name="Description">The description, or null.</param>
internal readonly record struct GuildOverview(
    ulong Id, string? Name, ulong OwnerId, int? Members, int? Boosts, int Tier, VerificationLevel Verification,
    DefaultMessageNotificationLevel Notifications, ContentFilter ContentFilter, string? Locale, string? Description)
{
    /// <summary>Copies what is shown out of the server's JSON, so it can be used after the JSON is gone.</summary>
    /// <param name="guild">The server as Discord sent it, asked for with its counts.</param>
    /// <returns>The overview.</returns>
    public static GuildOverview Read(JsonElement guild)
        => new(
            guild.GetProperty("id"u8).GetId(),
            guild.GetProperty("name"u8).GetString(),
            guild.GetProperty("owner_id"u8).GetId(),
            Number(guild.Field("approximate_member_count"u8)),
            Number(guild.Field("premium_subscription_count"u8)),
            guild.GetProperty("premium_tier"u8).GetInt32(),
            (VerificationLevel)guild.GetProperty("verification_level"u8).GetInt32(),
            (DefaultMessageNotificationLevel)guild.GetProperty("default_message_notifications"u8).GetInt32(),
            (ContentFilter)guild.GetProperty("explicit_content_filter"u8).GetInt32(),
            guild.GetProperty("preferred_locale"u8).GetString(),
            guild.Field("description"u8).TextOrNull());

    /// <summary>A count Discord may leave out, or send as <c>null</c>.</summary>
    /// <param name="count">The field.</param>
    /// <returns>The count, or null, which is written as nothing.</returns>
    private static int? Number(JsonElement count) => count.HasValue() ? count.GetInt32() : null;
}
