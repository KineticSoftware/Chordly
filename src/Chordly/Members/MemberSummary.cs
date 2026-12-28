using System.Text.Json;
using Chordly.Common;

namespace Chordly.Members;

/// <summary>What a member's line in a list shows, for members read from Discord's JSON instead of as NetCord's objects.</summary>
/// <param name="Id">ID of the member.</param>
/// <param name="Username">The account's username.</param>
/// <param name="GlobalName">The account's display name, or null.</param>
/// <param name="Nickname">The name in this server, or null.</param>
/// <param name="IsBot">Whether the account is a bot.</param>
internal readonly record struct MemberSummary(UserId Id, string Username, string? GlobalName, string? Nickname, bool IsBot)
{
    /// <summary>Copies what the line shows out of a member's JSON, so it can be used after the JSON is gone.</summary>
    /// <param name="member">The member as Discord sent it.</param>
    /// <returns>The summary.</returns>
    public static MemberSummary Read(JsonElement member)
    {
        var user = member.GetProperty("user"u8);
        return new(
            new(user.GetProperty("id"u8).GetId()),
            user.GetProperty("username"u8).GetString()!,
            user.Field("global_name"u8).TextOrNull(),
            member.Field("nick"u8).TextOrNull(),
            user.Field("bot"u8).ValueKind == JsonValueKind.True);
    }
}
