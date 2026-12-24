using System.Net;
using Chordly.Common;
using NetCord;
using NetCord.Gateway;
using NetCord.Rest;

namespace Chordly.Members;

/// <summary>Looking members up: one by ID, several by name, or a page of the member list.</summary>
internal static class MemberLookup
{
    /// <summary>The most members one page or search returns.</summary>
    public const int MaxMembers = 1000;

    /// <summary>Describes one member, or a user who has left from their account, optionally with their voice state.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="user">ID of the user.</param>
    /// <param name="includeVoiceState">Whether to add the voice state; a user who has left has none.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text.</returns>
    public static async Task<string> DescribeAsync(RestClient rest, GuildId guild, UserId user, bool includeVoiceState, CancellationToken cancellationToken)
    {
        GuildUser member;
        try
        {
            member = await rest.GetGuildUserAsync(guild.Value, user.Value, cancellationToken: cancellationToken);
        }
        catch (RestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            var account = await rest.GetUserAsync(user.Value, cancellationToken: cancellationToken);
            var left = StringBuilders.Rent();
            MemberText.DescribeAccount(left, account);
            return StringBuilders.ToStringAndReturn(left);
        }

        var state = includeVoiceState ? await VoiceStateAsync(rest, guild, user, cancellationToken) : null;
        var sb = StringBuilders.Rent();
        MemberText.Describe(sb, member);
        if (includeVoiceState)
        {
            MemberText.DescribeVoice(sb, state);
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>Lists the members whose username or nickname starts with the text; text that is a member ID finds that member.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="text">The text to search for.</param>
    /// <param name="limit">How many members to return at most.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The members found, or a line saying that there are none.</returns>
    public static async Task<string> SearchAsync(RestClient rest, GuildId guild, string text, int limit, CancellationToken cancellationToken)
    {
        if (SnowflakeParser.TryParse(text, out var id))
        {
            try
            {
                return MemberText.List("members", [await rest.GetGuildUserAsync(guild.Value, id, cancellationToken: cancellationToken)]);
            }
            catch (RestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                // Not a member ID after all; fall through to a name search.
            }
        }

        var found = await rest.FindGuildUserAsync(guild.Value, text, Math.Min(limit, MaxMembers), cancellationToken: cancellationToken);
        return found.Count == 0
            ? $"No members found matching '{text}'. Search matches the start of a username or nickname."
            : MemberText.List("members", found);
    }

    /// <summary>Lists one page of members in order of ID.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="limit">How many members to return at most.</param>
    /// <param name="after">Only members with an ID after this one, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The members, or a line saying that there are none.</returns>
    public static async Task<string> PageAsync(RestClient rest, GuildId guild, int limit, UserId? after, CancellationToken cancellationToken)
    {
        var page = await Members(rest, guild, after, Math.Min(limit, MaxMembers)).Take(limit).ToListAsync(cancellationToken);
        return page.Count == 0 ? "No members found." : MemberText.List("members", page);
    }

    /// <summary>The member list in order of ID, fetched page by page as it is read.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="after">Only members with an ID after this one, or null.</param>
    /// <param name="batch">How many to ask Discord for at a time.</param>
    /// <returns>The members.</returns>
    internal static IAsyncEnumerable<GuildUser> Members(RestClient rest, GuildId guild, UserId? after, int batch)
        => rest.GetGuildUsersAsync(guild.Value, new PaginationProperties<ulong> { From = after?.Value, Direction = after is null ? null : PaginationDirection.After, BatchSize = batch });

    /// <summary>A member's voice state.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="user">ID of the member.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The state, or null when the member is not in voice.</returns>
    private static async Task<VoiceState?> VoiceStateAsync(RestClient rest, GuildId guild, UserId user, CancellationToken cancellationToken)
    {
        try
        {
            return await rest.GetGuildUserVoiceStateAsync(guild.Value, user.Value, cancellationToken: cancellationToken);
        }
        catch (RestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }
}
