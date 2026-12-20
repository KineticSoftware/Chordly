// Writes docs/api-fields.tsv: the query parameters and the top-level request body fields of each operation in
// docs/api-operations.tsv, as Discord's stable API spec describes them, or checks that file against the current spec.
//
// Usage:
//   dotnet scripts/gen-api-fields.cs [source]                      write the list
//   dotnet scripts/gen-api-fields.cs --check [--report file] [source]   compare the list with the spec
//
// source is a path or an https address of openapi.json; without one the current stable spec is downloaded from
// https://raw.githubusercontent.com/discord/discord-api-spec/main/specs/openapi.json.
// The list feeds docs/API-DEPTH.md, which says for each field whether a tool parameter covers it (R-099). Like the operation list it is
// small and pinned, so the tests that read it work offline. --check prints what changed and exits with 1 when anything did.
using System.Text;
using System.Text.Json.Nodes;

const string Base = "https://raw.githubusercontent.com/discord/discord-api-spec/main/specs/";
string[] methods = ["get", "post", "put", "patch", "delete"];

var check = args.Contains("--check");
var reportIndex = Array.IndexOf(args, "--report");
var reportPath = reportIndex >= 0 && reportIndex + 1 < args.Length ? args[reportIndex + 1] : null;
var source = args.Where((a, i) => !a.StartsWith("--", StringComparison.Ordinal) && (reportIndex < 0 || i != reportIndex + 1)).FirstOrDefault() ?? Base + "openapi.json";

var repository = new DirectoryInfo(Directory.GetCurrentDirectory());
while (repository is not null && !File.Exists(Path.Combine(repository.FullName, "Chordly.slnx")))
{
    repository = repository.Parent;
}

var docs = Path.Combine(repository?.FullName ?? throw new InvalidOperationException("Run this from inside the repository."), "docs");
var listPath = Path.Combine(docs, "api-fields.tsv");
var pinnedIds = (await File.ReadAllLinesAsync(Path.Combine(docs, "api-operations.tsv"))).Where(l => l.Length > 0).Select(l => l.Split('\t')[2]).ToHashSet(StringComparer.Ordinal);

var json = source.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? await new HttpClient().GetStringAsync(source) : await File.ReadAllTextAsync(source);
var spec = JsonNode.Parse(json)!.AsObject();
var schemas = spec["components"]!["schemas"]!.AsObject();

var rows = new List<string>();
foreach (var (path, item) in spec["paths"]!.AsObject().OrderBy(p => p.Key, StringComparer.Ordinal))
{
    foreach (var method in methods)
    {
        if (item?[method] is not JsonObject op || op["operationId"]?.GetValue<string>() is not { } id || !pinnedIds.Contains(id))
        {
            continue;
        }

        var found = new List<(string Where, string Name, bool Required)>();
        foreach (var parameter in op["parameters"]?.AsArray() ?? [])
        {
            if (parameter is JsonObject p && p["in"]?.GetValue<string>() == "query" && p["name"]?.GetValue<string>() is { } name)
            {
                found.Add(("query", name, p["required"]?.GetValue<bool>() ?? false));
            }
        }

        var content = op["requestBody"]?["content"]?.AsObject();
        var schema = (content?["application/json"] ?? content?.FirstOrDefault().Value)?["schema"];
        if (schema is not null)
        {
            found.AddRange(Properties(schema, 0).Select(f => ("body", f.Name, f.Required)));
        }

        rows.AddRange(found.DistinctBy(f => (f.Where, f.Name)).OrderBy(f => f.Where, StringComparer.Ordinal).ThenBy(f => f.Name, StringComparer.Ordinal)
            .Select(f => $"{id}\t{f.Where}\t{f.Name}\t{(f.Required ? 1 : 0)}"));
    }
}

if (!check)
{
    await File.WriteAllTextAsync(listPath, string.Join('\n', rows) + "\n");
    Console.WriteLine($"{rows.Count} fields written to {listPath}");
    return 0;
}

var was = (await File.ReadAllLinesAsync(listPath)).Where(l => l.Length > 0).ToHashSet(StringComparer.Ordinal);
var now = rows.ToHashSet(StringComparer.Ordinal);
var added = now.Except(was).Order(StringComparer.Ordinal).ToList();
var removed = was.Except(now).Order(StringComparer.Ordinal).ToList();
var text = new StringBuilder();
text.AppendLine(added.Count + removed.Count > 0
    ? "The stable spec's fields no longer match `docs/api-fields.tsv`. A new field needs a row in `docs/API-DEPTH.md` (a parameter, a reason, or a gap), then `dotnet scripts/gen-api-fields.cs` rewrites the list."
    : "The stable spec's fields match `docs/api-fields.tsv`.").AppendLine();
foreach (var (title, items) in new[] { ("Added", added), ("Removed or renamed", removed) })
{
    if (items.Count == 0)
    {
        continue;
    }

    text.AppendLine($"### {title} ({items.Count})").AppendLine();
    foreach (var row in items)
    {
        text.AppendLine($"- `{row.Replace('\t', ' ')}`");
    }

    text.AppendLine();
}

Console.Write(text);
if (reportPath is not null)
{
    await File.WriteAllTextAsync(reportPath, text.ToString());
}

return added.Count + removed.Count > 0 ? 1 : 0;

// The fields of an object schema, following a reference and merging allOf, oneOf and anyOf.
IEnumerable<(string Name, bool Required)> Properties(JsonNode node, int depth)
{
    var o = node.AsObject();
    if (o["$ref"]?.GetValue<string>() is { } reference)
    {
        o = schemas[reference.Split('/').Last()]!.AsObject();
    }

    var required = (o["required"] as JsonArray)?.Select(x => x!.GetValue<string>()).ToHashSet(StringComparer.Ordinal) ?? [];
    if (o["properties"] is JsonObject properties)
    {
        foreach (var property in properties)
        {
            yield return (property.Key, required.Contains(property.Key));
        }
    }

    foreach (var key in new[] { "allOf", "oneOf", "anyOf" })
    {
        if (o[key] is JsonArray parts && depth < 4)
        {
            foreach (var part in parts)
            {
                foreach (var field in Properties(part!, depth + 1))
                {
                    yield return field;
                }
            }
        }
    }
}
