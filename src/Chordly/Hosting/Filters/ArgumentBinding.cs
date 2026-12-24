using System.Reflection;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using ModelContextProtocol;

namespace Chordly.Hosting.Filters;

/// <summary>
/// Says which argument stopped a call. The SDK reads each argument into its parameter before the tool runs; a value that does not
/// fit throws a <see cref="JsonException"/> and a required argument that is missing throws an <see cref="ArgumentException"/>, and
/// the SDK answers either with only "An error occurred invoking 'tool'.", leaving the model nothing to act on. When that happens
/// this filter goes through the arguments again to find the one at fault and throws an <see cref="McpException"/> naming it. The
/// value itself is never repeated. Every other exception, one of those two types from inside a tool included, passes through
/// untouched. A call that succeeds costs nothing but the filter's own step.
/// </summary>
internal static class ArgumentBinding
{
    private const string Missing = "is required but was not sent";

    /// <summary>Adds the filter. Add it last, so it is closest to the tool and the other filters see its message as a refusal.</summary>
    /// <param name="builder">The MCP server builder.</param>
    /// <returns>The same builder.</returns>
    public static IMcpServerBuilder WithDiscordBindingMessages(this IMcpServerBuilder builder)
        => builder.WithRequestFilters(filters => filters.AddCallToolFilter(next => async (context, cancellationToken) =>
        {
            try
            {
                return await next(context, cancellationToken);
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException && context.MatchedPrimitive is McpServerTool tool)
            {
                if (Explain(tool, context.Params?.Arguments) is { } message)
                {
                    throw new McpException(message);
                }

                throw;
            }
        }));

    /// <summary>The message for the first argument that is required and missing, or cannot be read into its parameter.</summary>
    /// <param name="tool">The tool that was called.</param>
    /// <param name="arguments">The arguments the client sent, or null.</param>
    /// <returns>The message, or null when nothing is wrong with the arguments, so the failure was something else.</returns>
    internal static string? Explain(McpServerTool tool, IDictionary<string, JsonElement>? arguments)
    {
        if (tool.Metadata is not [MethodInfo method, ..] || !tool.ProtocolTool.InputSchema.TryGetProperty("properties", out var properties))
        {
            return null;
        }

        // In the order the SDK reads them, so the argument named is the one that stopped the call. Parameters the schema does not
        // list (the cancellation token, injected services) are not the client's to send.
        foreach (var parameter in method.GetParameters())
        {
            if (parameter.Name is not { } name || !properties.TryGetProperty(name, out var schema))
            {
                continue;
            }

            if (arguments is null || !arguments.TryGetValue(name, out var value))
            {
                if (parameter.HasDefaultValue)
                {
                    continue;
                }

                return Refusal(name, Missing, "Add it", schema);
            }

            try
            {
                // The options the SDK binds with, as long as the tools are registered without their own.
                JsonSerializer.Deserialize(value, McpJsonUtilities.DefaultOptions.GetTypeInfo(parameter.ParameterType));
            }
            catch (JsonException ex)
            {
                return Describe(name, schema, value, ex.Path);
            }
        }

        return null;
    }

    /// <summary>Words the refusal for one argument, pointing inside it when the fault is in an array item or an object property.</summary>
    /// <param name="name">The argument's name.</param>
    /// <param name="schema">The argument's part of the tool's input schema.</param>
    /// <param name="value">What was sent; only its kind is used.</param>
    /// <param name="path">Where in the value reading failed, as <see cref="JsonException.Path"/> gives it.</param>
    /// <returns>The text the model reads.</returns>
    private static string Describe(string name, JsonElement schema, JsonElement value, string? path)
    {
        var (where, expected, sent) = (name, schema, value);
        if (path is ['$', .. var steps] && !TryFollow(steps, ref where, ref expected, ref sent))
        {
            (where, expected, sent) = (name, schema, value);
        }

        var type = TypeOf(expected);
        var problem = type switch
        {
            null => "does not match the input schema",
            _ when !Fits(type, sent.ValueKind) => $"must be {Named(type, expected)}, but {Named(sent.ValueKind)} was sent",
            "integer" => "must be a whole number that is not too large",
            _ => "does not match the input schema",
        };
        return type == "object" && sent.ValueKind == JsonValueKind.Object && TryFindMissing(expected, sent, out var missing)
            ? Refusal($"{where}.{missing.Name}", Missing, "Add it", missing.Value)
            : Refusal(where, problem, "Correct it", expected);
    }

    /// <summary>The text of a refusal: what is wrong, that nothing ran, what to do, and what the argument is for.</summary>
    /// <param name="where">The argument, or the place inside it.</param>
    /// <param name="problem">What is wrong with it.</param>
    /// <param name="fix">What to do about it.</param>
    /// <param name="schema">Its part of the input schema, for the description.</param>
    /// <returns>The text the model reads.</returns>
    private static string Refusal(string where, string problem, string fix, JsonElement schema)
    {
        var about = schema.TryGetProperty("description", out var description) ? $" '{where}': {description.GetString()}" : string.Empty;
        return $"The argument '{where}' {problem}, so the tool was not run. {fix} and call the tool again.{about}";
    }

    /// <summary>
    /// Walks the schema and the value along a path such as <c>[0].color</c>. Only names the schema lists are followed, and they
    /// are written as the schema spells them, so nothing the client made up (a dictionary key, its own casing) is repeated back.
    /// </summary>
    /// <param name="steps">The path without its leading <c>$</c>.</param>
    /// <param name="where">The argument's name; each step followed is added to it.</param>
    /// <param name="schema">The schema to start at; left at the end of the path.</param>
    /// <param name="value">The value to start at; left at the end of the path.</param>
    /// <returns>True when the whole path was followed.</returns>
    private static bool TryFollow(ReadOnlySpan<char> steps, ref string where, ref JsonElement schema, ref JsonElement value)
    {
        while (steps.Length > 0)
        {
            if (steps[0] == '.' && value.ValueKind == JsonValueKind.Object)
            {
                steps = steps[1..];
                var end = steps.IndexOfAny('.', '[');
                var property = end < 0 ? steps : steps[..end];
                steps = steps[property.Length..];
                if (!schema.TryGetProperty("properties", out var properties) || !TryFind(properties, property, out var declared) || !value.TryGetProperty(property, out value))
                {
                    return false;
                }

                (where, schema) = ($"{where}.{declared.Name}", declared.Value);
            }
            else if (steps[0] == '[' && value.ValueKind == JsonValueKind.Array)
            {
                var end = steps.IndexOf(']');
                if (end < 0 || !int.TryParse(steps[1..end], out var index) || index >= value.GetArrayLength() || !schema.TryGetProperty("items", out schema))
                {
                    return false;
                }

                value = value[index];
                where = $"{where}[{index}]";
                steps = steps[(end + 1)..];
            }
            else
            {
                return false;
            }
        }

        return schema.ValueKind == JsonValueKind.Object;
    }

    /// <summary>The first property an object schema requires that the object sent does not have.</summary>
    /// <param name="schema">The object's schema.</param>
    /// <param name="value">The object sent.</param>
    /// <param name="missing">The property's name and schema.</param>
    /// <returns>True when one is missing.</returns>
    private static bool TryFindMissing(JsonElement schema, JsonElement value, out JsonProperty missing)
    {
        missing = default;
        if (!schema.TryGetProperty("required", out var required) || !schema.TryGetProperty("properties", out var properties))
        {
            return false;
        }

        foreach (var entry in required.EnumerateArray())
        {
            var name = entry.GetString();
            if (!TryFind(value, name, out _) && TryFind(properties, name, out missing))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The property a name means, matched without regard to case, as the arguments are read.</summary>
    /// <param name="container">The JSON object to look in.</param>
    /// <param name="name">The name.</param>
    /// <param name="found">The property, spelled as the object has it.</param>
    /// <returns>True when there is one.</returns>
    private static bool TryFind(JsonElement container, ReadOnlySpan<char> name, out JsonProperty found)
    {
        foreach (var property in container.EnumerateObject())
        {
            if (name.Equals(property.Name, StringComparison.OrdinalIgnoreCase))
            {
                found = property;
                return true;
            }
        }

        found = default;
        return false;
    }

    /// <summary>The type a schema asks for, leaving out the <c>null</c> an optional argument also allows.</summary>
    /// <param name="schema">The schema.</param>
    /// <returns>The JSON Schema type name, or null when the schema names none.</returns>
    private static string? TypeOf(JsonElement schema)
    {
        if (!schema.TryGetProperty("type", out var type))
        {
            return null;
        }

        if (type.ValueKind == JsonValueKind.Array)
        {
            foreach (var one in type.EnumerateArray())
            {
                if (!one.ValueEquals("null"))
                {
                    return one.GetString();
                }
            }

            return null;
        }

        return type.GetString();
    }

    /// <summary>Whether a value of this kind is of a schema type.</summary>
    /// <param name="type">The JSON Schema type name.</param>
    /// <param name="kind">The kind of value sent.</param>
    /// <returns>True when the kind is right, so the fault is something else.</returns>
    private static bool Fits(string type, JsonValueKind kind) => kind switch
    {
        JsonValueKind.String => type == "string",
        JsonValueKind.Number => type is "integer" or "number",
        JsonValueKind.True or JsonValueKind.False => type == "boolean",
        JsonValueKind.Array => type == "array",
        JsonValueKind.Object => type == "object",
        _ => false,
    };

    /// <summary>A schema type in words.</summary>
    /// <param name="type">The JSON Schema type name.</param>
    /// <param name="schema">The schema, for the type of an array's items.</param>
    /// <returns>The words, with their article.</returns>
    private static string Named(string type, JsonElement schema) => type switch
    {
        "string" => "a string",
        "integer" => "an integer",
        "number" => "a number",
        "boolean" => "a boolean (true or false)",
        "object" => "an object",
        "array" when schema.TryGetProperty("items", out var items) && TypeOf(items) is { } item => $"an array of {item}s",
        "array" => "an array",
        _ => type,
    };

    /// <summary>The kind of a sent value in words.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The words, with their article.</returns>
    private static string Named(JsonValueKind kind) => kind switch
    {
        JsonValueKind.String => "a string",
        JsonValueKind.Number => "a number",
        JsonValueKind.True or JsonValueKind.False => "a boolean",
        JsonValueKind.Array => "an array",
        JsonValueKind.Object => "an object",
        _ => "null",
    };
}
