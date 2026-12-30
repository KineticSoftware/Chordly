using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Chordly.Tests.Live;

/// <summary>Reads fields of Discord's own answers, where the live run checks what no tool shows.</summary>
internal static class LiveJson
{
    /// <summary>One field of an answer.</summary>
    /// <param name="node">The answer.</param>
    /// <param name="path">Names and list positions with dots between them, such as <c>actions.0.type</c>.</param>
    /// <returns>The field, or null when it is missing or <c>null</c>.</returns>
    public static JsonNode? At(JsonNode? node, string path)
    {
        foreach (var part in path.Split('.'))
        {
            node = node switch
            {
                JsonObject fields => fields[part],
                JsonArray list when int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < list.Count => list[index],
                _ => null,
            };
        }

        return node;
    }

    /// <summary>A field as text: a string as it is, anything else as JSON.</summary>
    /// <param name="node">The answer.</param>
    /// <param name="path">The field, as for <see cref="At"/>.</param>
    /// <returns>The text, or null when the field is missing or <c>null</c>.</returns>
    public static string? Text(JsonNode? node, string path)
        => At(node, path) is not { } found ? null : found.GetValueKind() == JsonValueKind.String ? found.GetValue<string>() : found.ToJsonString();

    /// <summary>Says which field is not as it should be. A text is not repeated, as the report is public.</summary>
    /// <param name="node">The answer.</param>
    /// <param name="fields">Fields by path, with the text each must have, or null for none.</param>
    /// <returns>The first wrong field, or null.</returns>
    public static string? Differs(JsonNode? node, (string Path, string? Value)[] fields)
    {
        foreach (var (path, value) in fields)
        {
            var found = At(node, path);
            if (!string.Equals(Text(node, path), value, StringComparison.Ordinal))
            {
                var instead = found?.GetValueKind() switch
                {
                    null => "nothing",
                    JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => found.ToJsonString(),
                    _ => "something else",
                };
                return $"Discord has {instead} for {path}.";
            }
        }

        return null;
    }

    /// <summary>The item of a list with an ID.</summary>
    /// <param name="list">The list.</param>
    /// <param name="id">The ID.</param>
    /// <returns>The item, or null.</returns>
    public static JsonNode? WithId(JsonNode? list, string id)
        => (list as JsonArray)?.FirstOrDefault(item => Text(item, "id") == id);
}
