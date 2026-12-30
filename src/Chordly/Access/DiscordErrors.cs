using System.Runtime.CompilerServices;
using System.Text;
using ModelContextProtocol;
using NetCord;
using NetCord.Rest;

namespace Chordly.Access;

/// <summary>Runs Discord calls and turns REST failures into actionable tool errors.</summary>
internal static class DiscordErrors
{
    /// <summary>
    /// What a 50001 from listing, creating or syncing a server template also means: Discord refuses all three to a bot with a
    /// channel hidden from it, whatever else it may do (finding F-044).
    /// </summary>
    internal const string TemplateAccessNote = " Listing, creating and syncing templates also need the bot to view every channel of the server, private ones included.";

    /// <summary>What a 50001 from listing a server's members also means: the bot's Server Members intent is off (finding F-041).</summary>
    internal const string MembersIntentNote = " Listing members also needs the Server Members intent switched on for the bot in the Developer Portal.";

    /// <summary>What a 50001 from the server-wide search also means: the bot's Message Content intent is off (finding F-016).</summary>
    internal const string SearchIntentNote = " The server-wide search also needs the Message Content intent switched on for the bot in the Developer Portal; a search with channelId does not.";

    /// <summary>Runs a Discord call and turns a failed one into an <see cref="McpException"/> that says what went wrong and, for a permission error, which permissions the tool needs.</summary>
    /// <param name="call">The Discord call.</param>
    /// <param name="method">The calling tool method (filled in automatically); used to name the missing permission on a 403.</param>
    /// <param name="refusedNote">A sentence added when Discord answers 50001, for what this call needs beyond the tool's permissions.</param>
    /// <typeparam name="T">The result type of the call.</typeparam>
    /// <returns>What the call returned.</returns>
    public static async Task<T> RunAsync<T>(Func<Task<T>> call, [CallerMemberName] string method = "", string refusedNote = "")
    {
        try
        {
            return await call();
        }
        catch (RestException ex)
        {
            throw new McpException(Describe(ex, method, refusedNote), ex);
        }
    }

    /// <summary>Like the other <c>RunAsync</c>, for a call that returns nothing.</summary>
    /// <param name="call">The call to make.</param>
    /// <param name="method">The calling tool's method name, filled in by the compiler.</param>
    public static async Task RunAsync(Func<Task> call, [CallerMemberName] string method = "")
    {
        try
        {
            await call();
        }
        catch (RestException ex)
        {
            throw new McpException(Describe(ex, method), ex);
        }
    }

    /// <summary>The message for a failed Discord request: Discord's own error, plus a hint for the usual causes.</summary>
    /// <param name="ex">The failed request.</param>
    /// <param name="method">The calling tool's method name, used to look up the permissions it needs.</param>
    /// <param name="refusedNote">A sentence added when Discord answers 50001.</param>
    /// <returns>The message text.</returns>
    internal static string Describe(RestException ex, string method = "", string refusedNote = "")
    {
        var detail = ex.Error is { } error ? $"{error.Message} (Discord error {error.Code}){FieldProblems(error.Error)}" : ex.ReasonPhrase ?? "request failed";

        var hint = (ex.Error?.Code, ex.StatusCode) switch
        {
            // Whatever its permissions, a bot is not shown an invite that is for other people (finding F-062).
            (50013, _) when method == "GetInvite" => " Discord shows an invite that is for some people only to them and to whoever made it. If this is one of the server's, get_invites without inviteCode lists it.",
            (50013, _) => MissingPermissionHint(method),
            (50001, _) => " Discord refused access. If this is about a channel, check that the bot can view it. Otherwise check that the bot is in the server; the server may also lack the feature this needs." + MissingAccessPermissionNote(method) + refusedNote,
            (50007, _) => " Discord refused to deliver a direct message: the user has DMs from server members turned off, or shares no server with the bot.",
            (50278, _) => " Discord reports that the bot and the user share no server it will deliver DMs for. The user may have turned off direct messages from members of the server they share with the bot (Server menu, Privacy Settings, Direct Messages), or may not be in a server with the bot.",
            (40115, _) => " Discord is still processing the invite's user list; try again in a few seconds.",
            (40032, _) => " The user is not connected to a voice channel.",
            (10003, _) => " No channel with that ID exists (or the bot cannot see it).",
            (10004, _) => " No server with that ID exists, or the bot is not a member of it.",
            // Discord says so too of an invite that is there and that the bot may not delete (finding F-055).
            (10006, _) when method == "DeleteInvite" => " No such invite, or it has run out." + MissingAccessPermissionNote(method),
            (10007, _) or (10013, _) => " No such member or user.",
            (10008, _) => " No message with that ID exists in that channel.",
            (50101, _) => " The server needs a higher boost level for this (role pictures and emoji need level 2).",
            (670006, _) => " The server lacks the feature this needs (gradient role colors need the enhanced role colors perk).",
            (_, System.Net.HttpStatusCode.Unauthorized) => " Discord rejected the bot token. Reset it in the Developer Portal.",
            (_, System.Net.HttpStatusCode.TooManyRequests) => " Rate limited by Discord; retry shortly.",
            _ => string.Empty,
        };

        return $"Discord API error {(int)ex.StatusCode}: {detail}.{hint}";
    }

    /// <summary>Lists which fields Discord refused and why, so "Invalid Form Body" says what to fix.</summary>
    /// <param name="group">The error tree Discord sent, or null.</param>
    /// <returns>Text such as <c>: scheduled_end_time: Cannot schedule event to end before starting.</c>, or empty text.</returns>
    private static string FieldProblems(IRestErrorGroup? group)
    {
        var problems = new List<string>();
        Collect(group, string.Empty, problems);
        return problems.Count == 0 ? string.Empty : ": " + string.Join("; ", problems.Take(5));
    }

    /// <summary>Walks Discord's error tree and adds one line per problem, named by the path of the field.</summary>
    /// <param name="group">The node to walk.</param>
    /// <param name="path">The path of the field so far.</param>
    /// <param name="problems">Where the lines are added.</param>
    private static void Collect(IRestErrorGroup? group, string path, List<string> problems)
    {
        switch (group)
        {
            case RestErrorDetailGroup details:
                var text = new StringBuilder();
                text.AppendJoin(", ", details.Errors.Select(e => e.Message.TrimEnd((char)46)));
                problems.Add(path.Length == 0 ? text.ToString() : $"{path}: {text}");
                break;
            case RestErrorGroup nested:
                foreach (var (key, child) in nested.Errors)
                {
                    Collect(child, path.Length == 0 ? key : $"{path}.{key}", problems);
                }

                break;
        }
    }

    /// <summary>Discord answers some permission failures (role changes, event edits, locked threads) with 50001 instead of 50013, so name the permissions the tool needs here too.</summary>
    /// <param name="method">The calling tool's method name.</param>
    /// <returns>A sentence naming the permissions the tool needs, or empty text.</returns>
    private static string MissingAccessPermissionNote(string method)
    {
        if (PermissionCatalog.ForMethod(method) is { Declared: true } tool)
        {
            if (tool.Required != 0)
            {
                return $" Discord also uses this error when a permission is missing; this tool needs: {string.Join(", ", PermissionCatalog.Labels(tool.Required))}{AlsoInSomeCases(tool.Optional)}. See docs/PERMISSIONS.md.";
            }

            // A tool whose permission depends on the fields given (edit_member) lists the ones it may need.
            if (tool.Optional != 0)
            {
                return $" Discord also uses this error when a permission is missing; depending on the options used this tool may need: {string.Join(", ", PermissionCatalog.Labels(tool.Optional))}. See docs/PERMISSIONS.md.";
            }
        }

        return string.Empty;
    }

    /// <summary>The permissions a tool needs only for some of its options, as a remark in brackets.</summary>
    /// <param name="optional">Those permissions.</param>
    /// <returns>The remark, with a space in front, or empty text when there are none.</returns>
    private static string AlsoInSomeCases(Permissions optional)
        => optional == 0 ? string.Empty : $" (also {string.Join(", ", PermissionCatalog.Labels(optional))} in some cases)";

    /// <summary>The hint added to a "Missing Permissions" error.</summary>
    /// <param name="method">The calling tool's method name.</param>
    /// <returns>The sentence to append.</returns>
    private static string MissingPermissionHint(string method)
    {
        const string General = " Also check the channel's permission overwrites and that the bot's role is above the role or member it acts on.";
        if (PermissionCatalog.ForMethod(method) is { Declared: true } tool && (tool.Required | tool.Optional) != 0)
        {
            var required = PermissionCatalog.Labels(tool.Required);
            var needs = required.Count > 0 ? string.Join(", ", required) : "no server-wide permission";
            return $" The bot lacks a permission. This tool needs: {needs}{AlsoInSomeCases(tool.Optional)}.{General} See docs/PERMISSIONS.md.";
        }

        return $" The bot lacks the required permission.{General} See docs/PERMISSIONS.md.";
    }
}
