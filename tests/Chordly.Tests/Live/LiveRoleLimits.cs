using System.Text.Json.Nodes;
using Chordly.Common;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// How many roles Discord still lets the test bot make and edit. It gives one new role back every 11.5 minutes, up to 250, and one
/// edit every 86 seconds, up to 1,000, so many runs in one day use them up.
/// </summary>
/// <param name="New">How many roles it can make, or null when Discord did not say.</param>
/// <param name="Edits">How many edits of roles it can make, or null when Discord did not say.</param>
internal readonly record struct LiveRoleLimits(int? New, int? Edits)
{
    /// <summary>How many roles the test bot makes in a run, after the one that asks. The rehearsals count those of the server and the members part.</summary>
    public const int NewNeeded = ServerNew + MembersNew + 4;

    /// <summary>How many edits of roles a run makes, after the one that asks, those that Discord refuses included.</summary>
    public const int EditsNeeded = ServerEdits + MembersEdits + 1;

    /// <summary>What the server steps make and edit.</summary>
    internal const int ServerNew = 2, ServerEdits = 10;

    /// <summary>What the steps with the member bot make and edit, as the test bot.</summary>
    internal const int MembersNew = 3, MembersEdits = 50;

    /// <summary>Why a run cannot start, or null when it can. Most parts need a role of their own.</summary>
    public string? NoRun => New < NewNeeded
        ? $"Discord lets the test bot make {New} more roles, and a run needs {NewNeeded}. It gives one back every 11.5 minutes, so try again later."
        : null;

    /// <summary>Why the steps that edit roles are left out, or null when they are not.</summary>
    public string? NoEdits => Edits < EditsNeeded
        ? $"Discord lets the test bot edit roles {Edits} more times, and a run needs {EditsNeeded}. It gives one back every 86 seconds"
        : null;

    /// <summary>Asks Discord, which only tells after a request of the kind: it makes a role, edits it and deletes it.</summary>
    /// <param name="rest">A client for the test bot that sends through <paramref name="limits"/>.</param>
    /// <param name="limits">Remembers what Discord says.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="name">What to call the role. A name of the run's own, so that the sweep finds it should the run be killed here.</param>
    /// <returns>What is left.</returns>
    public static async Task<LiveRoleLimits> AskAsync(RestClient rest, LiveLimits limits, string guild, string name)
    {
        string role;
        try
        {
            var made = await RawRest.SendAsync(rest, HttpMethod.Post, $"/guilds/{guild}/roles", new JsonObject { ["name"] = name, ["permissions"] = "0" }, null, LiveStop.Token);
            role = (string)made!["id"]!;
        }
        catch (RestRateLimitedException)
        {
            return new(0, null);
        }

        var left = limits.Left(HttpMethod.Post, "/roles");
        try
        {
            await RawRest.SendAsync(rest, HttpMethod.Patch, $"/guilds/{guild}/roles/{role}", new JsonObject { ["name"] = name }, null, LiveStop.Token);
            return new(left, limits.Left(HttpMethod.Patch, role));
        }
        catch (RestRateLimitedException)
        {
            return new(left, 0);
        }
        finally
        {
            await DeleteAsync(rest, guild, role);
        }
    }

    /// <summary>Deletes the role. When that fails the numbers still count: the sweep at the end of the run finds the role by its name.</summary>
    private static async Task DeleteAsync(RestClient rest, string guild, string role)
    {
        try
        {
            await RawRest.SendEmptyAsync(rest, HttpMethod.Delete, $"/guilds/{guild}/roles/{role}", null, CancellationToken.None);
        }
        catch (Exception e) when (LiveStop.IsFailedRequest(e))
        {
        }
    }
}
