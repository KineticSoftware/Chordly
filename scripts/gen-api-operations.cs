// Writes docs/api-operations.tsv: the operations of Discord's stable API spec (method, path, operation ID, security),
// or checks that file against the current spec.
//
// Usage:
//   dotnet scripts/gen-api-operations.cs [source]                      write the list
//   dotnet scripts/gen-api-operations.cs --check [--report file] [source]   compare the list with the spec
//
// source is a path or an https address of openapi.json; without one the current stable spec is downloaded from
// https://raw.githubusercontent.com/discord/discord-api-spec/main/specs/openapi.json.
// --check prints what Discord added, removed or changed since the list was written, exits with 1 when there is any difference, and
// writes the same text, as Markdown, to the report file. It also reports (without failing) the operations that only the preview
// spec has. The list is small on purpose (the spec is over 1 MB); the tests read only this list, so a Discord release cannot break a build.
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

var listPath = Path.Combine(repository?.FullName ?? throw new InvalidOperationException("Run this from inside the repository."), "docs", "api-operations.tsv");

var lines = (await OperationsAsync(source)).Select(o => $"{o.Method}\t{o.Path}\t{o.Id}\t{o.Security}").ToList();
if (!check)
{
    await File.WriteAllTextAsync(listPath, string.Join('\n', lines) + "\n");
    Console.WriteLine($"{lines.Count} operations written to {listPath}");
    return 0;
}

var pinned = (await File.ReadAllLinesAsync(listPath)).Where(l => l.Length > 0).ToList();
var byId = (IEnumerable<string> rows) => rows.ToDictionary(r => r.Split('\t')[2], r => r, StringComparer.Ordinal);
var (was, now) = (byId(pinned), byId(lines));
var added = now.Where(p => !was.ContainsKey(p.Key)).Select(p => p.Value).ToList();
var removed = was.Where(p => !now.ContainsKey(p.Key)).Select(p => p.Value).ToList();
var changed = now.Where(p => was.TryGetValue(p.Key, out var old) && old != p.Value).Select(p => $"{was[p.Key]}  ->  {p.Value}").ToList();

// The preview spec is only reported: what it has that the stable spec does not.
var previewOnly = new List<string>();
try
{
    var preview = await OperationsAsync(Base + "openapi_preview.json");
    previewOnly = [.. preview.Where(o => !now.ContainsKey(o.Id)).Select(o => $"{o.Method} {o.Path} ({o.Id})")];
}
catch (HttpRequestException ex)
{
    Console.WriteLine($"The preview spec could not be read: {ex.Message}");
}

var text = new StringBuilder();
void Section(string title, IReadOnlyCollection<string> items)
{
    text.AppendLine($"### {title} ({items.Count})").AppendLine();
    foreach (var item in items)
    {
        text.AppendLine($"- `{item.Replace('\t', ' ')}`");
    }

    text.AppendLine();
}

var drift = added.Count + removed.Count + changed.Count > 0;
text.AppendLine(drift
    ? "Discord's stable API spec no longer matches `docs/api-operations.tsv`. Each change needs a row in `docs/API-COVERAGE.md` (a tool, a reason, or a gap), then `dotnet scripts/gen-api-operations.cs` rewrites the list."
    : "The stable spec matches `docs/api-operations.tsv`.").AppendLine();
if (added.Count > 0)
{
    Section("Added", added);
}

if (removed.Count > 0)
{
    Section("Removed or renamed", removed);
}

if (changed.Count > 0)
{
    Section("Changed method, path or security", changed);
}

Section("Only in the preview spec (reported, not enforced)", previewOnly);

Console.Write(text);
if (reportPath is not null)
{
    await File.WriteAllTextAsync(reportPath, text.ToString());
}

return drift ? 1 : 0;

async Task<List<(string Method, string Path, string Id, string Security)>> OperationsAsync(string from)
{
    var json = from.StartsWith("http", StringComparison.OrdinalIgnoreCase)
        ? await new HttpClient().GetStringAsync(from)
        : await File.ReadAllTextAsync(from);
    var spec = JsonNode.Parse(json)!.AsObject();
    var defaultSecurity = spec["security"]?.AsArray();
    var found = new List<(string Method, string Path, string Id, string Security)>();
    foreach (var (path, item) in spec["paths"]!.AsObject())
    {
        foreach (var method in methods)
        {
            if (item?[method] is not JsonObject op)
            {
                continue;
            }

            var requirements = (op["security"]?.AsArray() ?? defaultSecurity)?.OfType<JsonObject>() ?? [];
            var security = string.Join('|', requirements.SelectMany(r => r.Select(p => p.Key)).Distinct().Order(StringComparer.Ordinal));
            found.Add((method.ToUpperInvariant(), path, op["operationId"]!.GetValue<string>(), security));
        }
    }

    return [.. found.OrderBy(o => o.Path, StringComparer.Ordinal).ThenBy(o => o.Method, StringComparer.Ordinal)];
}
