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

    /// <summary>
    /// The first field that is not as it should be, or null when all are. Only the expected fields are looked at. An expected null is
    /// met by a field that is null, empty text or left out: that is how Discord writes a setting that is not set.
    /// </summary>
    /// <param name="actual">Discord's answer.</param>
    /// <param name="expected">The fields to look at, with their values.</param>
    /// <param name="path">Where in the answer this is; empty at the top.</param>
    /// <returns>For example <c>user_limit is 0, not 5</c>, or null.</returns>
    public static string? Difference(JsonNode? actual, JsonNode? expected, string path = "")
    {
        switch (expected)
        {
            case null:
                return actual is null || (actual is JsonValue value && value.TryGetValue<string>(out var text) && text.Length == 0) ? null : Differs();
            case JsonObject fields:
                if (actual is not JsonObject given)
                {
                    return Differs();
                }

                foreach (var (name, wanted) in fields)
                {
                    if (Difference(given[name], wanted, path.Length == 0 ? name : $"{path}.{name}") is { } difference)
                    {
                        return difference;
                    }
                }

                return null;
            case JsonArray items:
                if (actual is not JsonArray list || list.Count != items.Count)
                {
                    return Differs();
                }

                for (var i = 0; i < items.Count; i++)
                {
                    if (Difference(list[i], items[i], $"{path}[{i}]") is { } difference)
                    {
                        return difference;
                    }
                }

                return null;
            default:
                return JsonNode.DeepEquals(actual, expected) ? null : Differs();
        }

        string Differs() => $"{(path.Length == 0 ? "the answer" : path)} is {actual?.ToJsonString() ?? "null"}, not {expected?.ToJsonString() ?? "null"}";
    }
}
