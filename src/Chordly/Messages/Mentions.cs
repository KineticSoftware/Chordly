using NetCord.Rest;

namespace Chordly.Messages;

/// <summary>
/// The mentions every message the bot sends is allowed to make. Text given to a tool can come from an agent that has just read
/// hostile channel content, so <c>@everyone</c>, <c>@here</c> and role pings are switched off; an explicit <c>&lt;@id&gt;</c> user
/// mention (what <c>get_members</c> hands out) still works. A webhook can otherwise ping @everyone whatever the bot's own
/// permissions are.
/// </summary>
internal static class Mentions
{
    /// <summary>A new instance each time, because the properties object is mutable.</summary>
    /// <returns>Mentions that notify named users but never @everyone, @here or a role.</returns>
    public static AllowedMentionsProperties UsersOnly() => new() { Everyone = false, AllowedRoles = [] };
}
