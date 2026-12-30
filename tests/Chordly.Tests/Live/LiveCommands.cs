using System.Text;
using System.Text.Json.Nodes;
using Chordly.Common;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>The test bot's own slash commands, which the live run replaces for a moment and then puts back.</summary>
/// <param name="rest">A client for the test bot.</param>
/// <param name="application">ID of its application.</param>
internal sealed class LiveCommands(RestClient rest, ulong application)
{
    /// <summary>What Discord takes for a command. The rest of what it answers is its own, and it may refuse to be sent that.</summary>
    private static readonly string[] s_sent =
        ["id", "type", "name", "name_localizations", "description", "description_localizations", "options", "default_member_permissions", "contexts", "integration_types", "nsfw", "handler"];

    /// <summary>The commands as Discord has them, with every translation.</summary>
    /// <returns>The list.</returns>
    public async Task<JsonArray> ReadAsync()
        => await RawRest.GetAsync(rest, $"/applications/{application}/commands", CancellationToken.None, "?with_localizations=true") as JsonArray ?? [];

    /// <summary>Makes a list the bot's whole list. It does not stop when the run is cancelled, so that the old list still comes back.</summary>
    /// <param name="commands">The commands, as <see cref="ReadAsync"/> gives them.</param>
    public async Task WriteAsync(JsonArray commands)
    {
        using var content = new StringContent(ToSend(commands).ToJsonString(), Encoding.UTF8, "application/json");
        await using var answer = await rest.SendRequestAsync(HttpMethod.Put, content, $"/applications/{application}/commands", cancellationToken: CancellationToken.None);
    }

    /// <summary>The names in a list, in order, to compare two lists by.</summary>
    /// <param name="commands">The commands.</param>
    /// <returns>The names on one line.</returns>
    internal static string Names(JsonArray commands)
        => string.Join(", ", commands.Select(command => (string?)command?["name"]).Order(StringComparer.Ordinal));

    /// <summary>Commands as Discord takes them.</summary>
    /// <param name="commands">The commands as Discord gave them.</param>
    /// <returns>A new list.</returns>
    internal static JsonArray ToSend(JsonArray commands)
        => new([.. commands.OfType<JsonObject>().Select(command => new JsonObject(
            s_sent.Where(name => command[name] is not null).Select(name => KeyValuePair.Create(name, command[name]?.DeepClone()))))]);

    /// <summary>
    /// What is wrong with the registered <c>/botname</c>, or null. What it is held to is written out here, not taken from the code that
    /// registers it.
    /// </summary>
    /// <param name="commands">The bot's commands as Discord has them.</param>
    /// <returns>The first thing that is wrong, or null.</returns>
    internal static string? BotNameProblem(JsonArray commands)
    {
        if (commands is not [JsonObject command] || Text(command["name"]) != "botname")
        {
            return $"The bot's commands are \"{Names(commands)}\", not botname alone.";
        }

        // 32 is Manage Server. Context 0 is a server and installation 0 is into one, so the command is not in direct messages.
        (string Name, string Expected)[] settings = [("default_member_permissions", "32"), ("contexts", "[0]"), ("integration_types", "[0]")];
        foreach (var (name, expected) in settings)
        {
            if (Text(command[name]) != expected)
            {
                return $"{name} is {Text(command[name])}, not {expected}.";
            }
        }

        var options = Options(command);
        var names = string.Join(", ", options.Select(option => Text(option["name"])));
        if (names != "set, reset, show, bio")
        {
            return $"The sub-commands are {names}.";
        }

        return OptionProblem(options[0], "name", required: true, 32) ?? OptionProblem(options[3], "text", required: false, 190);
    }

    private static string? OptionProblem(JsonObject subcommand, string name, bool required, int longest)
        => Options(subcommand) is [var option] && Text(option["name"]) == name && ((bool?)option["required"] ?? false) == required && (int?)option["max_length"] == longest
            ? null
            : $"The option of {Text(subcommand["name"])} is not \"{name}\" as it was registered.";

    private static List<JsonObject> Options(JsonObject command) => [.. (command["options"] as JsonArray ?? []).OfType<JsonObject>()];

    private static string Text(JsonNode? node) => node is JsonArray list ? list.ToJsonString() : node?.ToString() ?? "missing";
}
