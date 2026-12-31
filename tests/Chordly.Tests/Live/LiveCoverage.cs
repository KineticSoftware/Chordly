using System.Collections.Concurrent;
using System.Text.Json;

namespace Chordly.Tests.Live;

/// <summary>
/// Which tool parameters a live run has used. A parameter counts once a call that passed it was answered without an error, so one
/// that was only previewed or refused does not. Those that a live run cannot use are named here, each with the reason.
/// </summary>
internal sealed class LiveCoverage
{
    private readonly ConcurrentDictionary<string, bool> _used = new(StringComparer.Ordinal); // parts of a run can call tools at the same time
    private readonly ConcurrentDictionary<string, bool> _leftOut = new(StringComparer.Ordinal);
    private const string AboutDirectMessages = "A bot can write only to a person, not to another bot, and no person should get messages from every run.";
    private const string AboutBoosts = "The test server has no boosts. A run checks the refusal; gradients were tried by hand on a boosted server (finding F-039).";
    private const string AboutMentionRule = "A server can have one mention rule, and the test server has the one Discord makes, which a bot cannot change (finding F-059).";
    private const string AboutPurchases = "It needs the ID of something that is sold, and the test bot's application sells nothing.";

    /// <summary>
    /// What no run can use, by tool or by parameter, and why. An entry that a run does use is an error too, so that the list cannot
    /// go on excusing what is covered by now.
    /// </summary>
    internal static readonly Dictionary<string, string> Exceptions = new(StringComparer.Ordinal)
    {
        ["consume_entitlement"] = "It uses up a purchase, and the test bot's application sells nothing.",
        ["delete_message.userId"] = AboutDirectMessages,
        ["edit_message.userId"] = AboutDirectMessages,
        ["get_monetization.entitlementId"] = AboutPurchases,
        ["get_monetization.skuId"] = AboutPurchases,
        ["get_monetization.subscriptionId"] = AboutPurchases,
        ["kick_member"] = "Only a person can add a bot again, so the member bot would be gone from every later run.",
        ["leave_server"] = "Only a person can add a bot again, so the test bot would be gone from every later run.",
        ["prune_members.reason"] = "It is only sent when members are removed, and the count of who would be is all a run asks for.",
        ["read_messages.userId"] = AboutDirectMessages,
        ["remove_integration"] = "It would remove one of the server's bots, and only a person can add it again.",
        ["review_join_request"] = "It needs a person who asks to join the test server.",
        ["save_automod_rule.mentionLimit"] = AboutMentionRule,
        ["save_automod_rule.mentionRaidProtection"] = AboutMentionRule,
        ["save_role.icon"] = AboutBoosts,
        ["save_role.iconUrl"] = AboutBoosts,
        ["save_role.secondaryColor"] = AboutBoosts,
        ["save_role.tertiaryColor"] = AboutBoosts,
        ["save_role.unicodeEmoji"] = AboutBoosts,
        ["send_message.userId"] = AboutDirectMessages,
    };

    /// <summary>Keeps the parameters of a call that was answered without an error.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="arguments">The arguments it was called with. One with no value was not used.</param>
    public void Used(string tool, IEnumerable<(string Name, object? Value)> arguments)
    {
        _used.TryAdd(tool, true);
        foreach (var (name, value) in arguments)
        {
            Add($"{tool}.{name}", JsonSerializer.SerializeToElement(value));
        }
    }

    /// <summary>Says that this run had to leave out the steps on a parameter, which the report has a line for. Not using it is then no problem.</summary>
    /// <param name="path">The parameter, as "tool.parameter"; what is inside it is left out too.</param>
    public void LeaveOut(string path) => _leftOut.TryAdd(path, true);

    /// <summary>Whether a call that passed a parameter was answered without an error.</summary>
    /// <param name="path">The parameter, as "tool.parameter".</param>
    /// <returns>True when one was.</returns>
    public bool IsUsed(string path) => _used.ContainsKey(path);

    /// <summary>What is wrong with a run's use of the parameters, by parameter: not used and not excused, or excused and used.</summary>
    /// <param name="tools">The name and input schema of every tool.</param>
    /// <param name="exceptions">What need not be used, by tool or by parameter, and why.</param>
    /// <returns>The parameters and what is wrong, in order; none when every parameter is accounted for.</returns>
    public IReadOnlyList<(string Path, string Problem)> Problems(IEnumerable<(string Name, JsonElement Schema)> tools, IReadOnlyDictionary<string, string> exceptions)
    {
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, schema) in tools)
        {
            known.Add(name);
            known.UnionWith(Parameters(name, schema));
        }

        var unused = known
            .Where(path => !_used.ContainsKey(path) && !Excused(path, exceptions) && !_leftOut.Keys.Any(left => path == left || path.StartsWith(left + ".", StringComparison.Ordinal) || path.StartsWith(left + "[]", StringComparison.Ordinal)))
            .Select(path => (path, "No call that worked used it."));
        var stale = exceptions.Keys
            .Where(path => _used.ContainsKey(path) || !known.Contains(path))
            .Select(path => (path, known.Contains(path) ? "It is used, so it needs no exception." : "It has an exception and does not exist."));
        return [.. unused.Concat(stale).OrderBy(problem => problem.path, StringComparer.Ordinal)];
    }

    /// <summary>The parameters in a schema, as "tool.parameter", with "[]" for what is inside a list: "save_channel.tags[].name".</summary>
    /// <param name="path">The tool's name, or the parameter the schema is of.</param>
    /// <param name="schema">The JSON schema.</param>
    /// <returns>The parameters.</returns>
    internal static IEnumerable<string> Parameters(string path, JsonElement schema)
    {
        if (schema.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        if (schema.TryGetProperty("properties", out var properties))
        {
            foreach (var property in properties.EnumerateObject())
            {
                var inner = $"{path}.{property.Name}";
                yield return inner;
                foreach (var nested in Parameters(inner, property.Value))
                {
                    yield return nested;
                }
            }
        }

        if (schema.TryGetProperty("items", out var items))
        {
            foreach (var nested in Parameters(path + "[]", items))
            {
                yield return nested;
            }
        }
    }

    private void Add(string path, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Null or JsonValueKind.Undefined:
                return;

            case JsonValueKind.Object:
                foreach (var property in value.EnumerateObject())
                {
                    Add($"{path}.{property.Name}", property.Value);
                }

                break;

            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray())
                {
                    Add(path + "[]", item);
                }

                break;
        }

        _used.TryAdd(path, true);
    }

    /// <summary>Whether a parameter, or the tool or parameter it belongs to, has an exception.</summary>
    private static bool Excused(string path, IReadOnlyDictionary<string, string> exceptions)
        => exceptions.Keys.Any(excused => path.StartsWith(excused, StringComparison.Ordinal)
            && (path.Length == excused.Length || path[excused.Length] is '.' or '['));
}
