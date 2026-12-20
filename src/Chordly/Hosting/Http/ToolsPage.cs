using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text;
using Chordly.Access;
using Chordly.Hosting.Settings;
using ModelContextProtocol.Server;

namespace Chordly.Hosting.Http;

/// <summary>
/// The read-only <c>/tools</c> page: every tool the server offers, grouped, with what it does, whether it only reads, writes or can
/// destroy data, the Discord permissions it needs and its parameters. It is built from the tools registered at start-up, so it cannot
/// drift from the code. The page lists metadata only; it shows no Discord data and calls nothing.
/// </summary>
internal static class ToolsPage
{
    public const string Path = "/tools";

    /// <summary>A policy for the page: no scripts, no images, no frames; only its own inline styles.</summary>
    public const string ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    /// <summary>The class a tool is shown under: read, write or destructive.</summary>
    /// <param name="tool">The tool.</param>
    /// <returns>The class name.</returns>
    internal static string Class(ModelContextProtocol.Protocol.Tool tool)
        => tool.Annotations is { ReadOnlyHint: true } ? "read" : tool.Annotations is { DestructiveHint: true } ? "destructive" : "write";

    /// <summary>Builds the read-only page that lists the tools, grouped by area, with their parameters and annotations.</summary>
    /// <param name="tools">The registered tools.</param>
    /// <param name="filter">The tool filter; tools it hides are listed as not offered.</param>
    /// <returns>The HTML.</returns>
    public static string Render(IEnumerable<McpServerTool> tools, ToolFilter filter)
    {
        var all = tools.Select(t => t.ProtocolTool).ToList();
        var offered = all.Where(t => filter.Allows(t.Name)).ToList();

        StringBuilder html = new(64 * 1024);
        html.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">")
            .Append("<meta name=\"robots\" content=\"noindex\"><title>Discord MCP tools</title><style>").Append(Style).Append("</style></head><body><main>");

        // Inside an area the tools are split by what they can do, in order of increasing risk.
        (string Kind, string Heading, string Blurb)[] classes =
        [
            ("read", "Read", "Only look at things; nothing changes."),
            ("write", "Write", "Change something on the server."),
            ("destructive", "Destructive", "Can remove or undo something that is hard to get back, such as deleting, banning or kicking."),
        ];
        var counts = classes.ToDictionary(c => c.Kind, c => offered.Count(t => Class(t) == c.Kind), StringComparer.Ordinal);

        var areas = offered
            .GroupBy(t => PermissionCatalog.ForTool(t.Name)?.Group ?? "Other")
            .OrderBy(g => g.Key == "Other" ? int.MaxValue : IndexOf(g.Key))
            .ToList();

        html.Append("<h1>Discord MCP tools <span class=\"chip\" title=\"commit ").Append(Encode(BuildInfo.Commit)).Append("\">v").Append(Encode(BuildInfo.Version)).Append("</span></h1><p class=\"lead\">")
            .Append(Num(offered.Count)).Append(" tools in ").Append(Num(areas.Count)).Append(" areas: ")
            .Append(Num(counts["read"])).Append(" read, ")
            .Append(Num(counts["write"])).Append(" write, ")
            .Append(Num(counts["destructive"])).Append(" destructive. This page is a read-only list built from the running server; it shows no Discord data and cannot call anything.</p>");
        if (offered.Count != all.Count)
        {
            html.Append("<p class=\"note\">A tool filter is active: ").Append(Num(offered.Count)).Append(" of ").Append(Num(all.Count))
                .Append(" tools are offered (CHORDLY_TOOL_GROUPS or CHORDLY_READONLY).</p>");
        }

        html.Append("<nav>");
        foreach (var area in areas)
        {
            html.Append("<a href=\"#a-").Append(Id(area.Key)).Append("\">").Append(Encode(area.Key)).Append(" (").Append(Num(area.Count())).Append(")</a> ");
        }

        html.Append("</nav>");

        foreach (var area in areas)
        {
            html.Append("<h2 id=\"a-").Append(Id(area.Key)).Append("\">").Append(Encode(area.Key)).Append(" <span class=\"count\">(").Append(Num(area.Count())).Append(")</span></h2>");
            foreach (var (kind, heading, blurb) in classes)
            {
                var inClass = area.Where(t => Class(t) == kind).OrderBy(t => t.Name, StringComparer.Ordinal).ToList();
                if (inClass.Count == 0)
                {
                    continue;
                }

                html.Append("<h3 id=\"a-").Append(Id(area.Key)).Append('-').Append(kind).Append("\" class=\"").Append(kind).Append("\">").Append(heading)
                    .Append(" <span class=\"count\">(").Append(Num(inClass.Count)).Append(")</span> <span class=\"blurb\">").Append(blurb).Append("</span></h3>");
                foreach (var tool in inClass)
                {
                    AppendTool(html, tool);
                }
            }
        }

        return html.Append("</main></body></html>").ToString();
    }

    /// <summary>Adds one tool's section to the page.</summary>
    /// <param name="html">The page being built.</param>
    /// <param name="tool">The tool.</param>
    private static void AppendTool(StringBuilder html, ModelContextProtocol.Protocol.Tool tool)
    {
        html.Append("<section class=\"tool\" id=\"t-").Append(Id(tool.Name)).Append("\"><h4><code>").Append(Encode(tool.Name)).Append("</code>");
        if (!string.IsNullOrWhiteSpace(tool.Title))
        {
            html.Append(" <span class=\"title\">").Append(Encode(tool.Title)).Append("</span>");
        }

        html.Append("</h4>");
        if (!string.IsNullOrWhiteSpace(tool.Description))
        {
            html.Append("<p>").Append(Encode(tool.Description)).Append("</p>");
        }

        if (PermissionCatalog.ForTool(tool.Name) is { } info)
        {
            var required = PermissionCatalog.Labels(info.Required);
            var optional = PermissionCatalog.Labels(info.Optional);
            if (required.Count > 0 || optional.Count > 0 || !string.IsNullOrWhiteSpace(info.When))
            {
                html.Append("<p class=\"perms\"><strong>Discord permissions:</strong> ");
                html.Append(required.Count > 0 ? Encode(string.Join(", ", required)) : "none required");
                if (optional.Count > 0)
                {
                    html.Append(" &middot; optional: ").Append(Encode(string.Join(", ", optional)));
                }

                if (!string.IsNullOrWhiteSpace(info.When))
                {
                    html.Append(" &middot; ").Append(Encode(info.When));
                }

                html.Append("</p>");
            }
        }

        AppendParameters(html, tool.InputSchema);
        html.Append("</section>");
    }

    /// <summary>Adds a table of a tool's parameters from its input schema.</summary>
    /// <param name="html">The page being built.</param>
    /// <param name="schema">The tool's input schema.</param>
    private static void AppendParameters(StringBuilder html, JsonElement schema)
    {
        if (schema.ValueKind != JsonValueKind.Object
            || !schema.TryGetProperty("properties", out var properties)
            || properties.ValueKind != JsonValueKind.Object
            || !properties.EnumerateObject().Any())
        {
            html.Append("<p class=\"none\">No parameters.</p>");
            return;
        }

        HashSet<string> required = [];
        if (schema.TryGetProperty("required", out var requiredList) && requiredList.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in requiredList.EnumerateArray())
            {
                if (item.GetString() is { } name)
                {
                    required.Add(name);
                }
            }
        }

        html.Append("<table><thead><tr><th>Parameter</th><th>Type</th><th>Description</th></tr></thead><tbody>");
        foreach (var property in properties.EnumerateObject())
        {
            var definition = property.Value;
            html.Append("<tr><td><code>").Append(Encode(property.Name)).Append("</code>");
            if (required.Contains(property.Name))
            {
                html.Append(" <span class=\"req\">required</span>");
            }

            html.Append("</td><td>").Append(Encode(TypeOf(definition))).Append("</td><td>");
            if (definition.ValueKind == JsonValueKind.Object && definition.TryGetProperty("description", out var description) && description.GetString() is { } text)
            {
                html.Append(Encode(text));
            }

            if (definition.ValueKind == JsonValueKind.Object && definition.TryGetProperty("default", out var fallback) && fallback.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            {
                html.Append(" <span class=\"default\">default ").Append(Encode(fallback.GetRawText())).Append("</span>");
            }

            html.Append("</td></tr>");
        }

        html.Append("</tbody></table>");
    }

    /// <summary>The JSON type, without <c>null</c> (an optional parameter is not marked required, so null adds nothing).</summary>
    /// <param name="definition">The parameter's schema.</param>
    /// <returns>The type name, or empty text.</returns>
    private static string TypeOf(JsonElement definition)
    {
        if (definition.ValueKind != JsonValueKind.Object || !definition.TryGetProperty("type", out var type))
        {
            return string.Empty;
        }

        return type.ValueKind switch
        {
            JsonValueKind.String => type.GetString() ?? string.Empty,
            JsonValueKind.Array => string.Join(" or ", type.EnumerateArray().Select(t => t.GetString()).Where(t => t is not (null or "null"))),
            _ => string.Empty,
        };
    }

    /// <summary>The position of a group in the standard group order, so known groups come first.</summary>
    /// <param name="group">The group name.</param>
    /// <returns>The position; unknown groups sort last.</returns>
    private static int IndexOf(string group)
    {
        var index = ToolFilter.KnownGroups.ToList().FindIndex(g => string.Equals(g, group, StringComparison.Ordinal));
        return index < 0 ? int.MaxValue - 1 : index;
    }

    /// <summary>A number in the invariant culture.</summary>
    /// <param name="value">The number.</param>
    /// <returns>The digits.</returns>
    private static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>HTML-encodes text.</summary>
    /// <param name="value">The text.</param>
    /// <returns>The encoded text.</returns>
    private static string Encode(string value) => WebUtility.HtmlEncode(value);

    /// <summary>An anchor-safe form of a name (tool and group names are already simple, but the page never trusts that).</summary>
    /// <param name="value">The name.</param>
    /// <returns>The value with every character other than letters, digits, '-' and '_' replaced by '-'.</returns>
    private static string Id(string value) => string.Concat(value.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-'));

    private const string Style =
        ":root{color-scheme:light dark;--bg:#fff;--fg:#1c1e21;--muted:#5b6370;--line:#d9dde3;--card:#f6f7f9;--read:#1a7f4b;--write:#a15c00;--destructive:#b3261e;--chip:#e4eefc;--chipfg:#174ea6}" +
        "@media(prefers-color-scheme:dark){:root{--bg:#14161a;--fg:#e6e8eb;--muted:#9aa3af;--line:#2e333b;--card:#1b1e23;--read:#4cc38a;--write:#e0a040;--destructive:#ff7b72;--chip:#1f3358;--chipfg:#a8c7fa}}" +
        "body{margin:0;background:var(--bg);color:var(--fg);font:15px/1.5 system-ui,sans-serif}main{max-width:62rem;margin:0 auto;padding:1.5rem 1rem 4rem}" +
        "h1{margin:.2rem 0}h2{margin:2.2rem 0 .2rem;padding-top:.5rem;border-top:1px solid var(--line)}h3{margin:1.1rem 0 .2rem;font-size:1.05rem}h4{margin:0 0 .25rem;font-size:1.05rem}.blurb{font-size:.85rem;font-weight:400;color:var(--muted)}.count{font-weight:400;color:var(--muted)}" +
        ".lead,.note,.none,.perms{color:var(--muted)}.note{border-left:3px solid var(--write);padding-left:.6rem}nav a{margin-right:.8rem;white-space:nowrap}a{color:inherit}" +
        ".tool{background:var(--card);border:1px solid var(--line);border-radius:8px;padding:.7rem .9rem;margin:.6rem 0}.tool p{margin:.3rem 0}.title{color:var(--muted);font-weight:400}" +
        "h3.read{color:var(--read)}h3.write{color:var(--write)}h3.destructive{color:var(--destructive)}" +
        "table{border-collapse:collapse;width:100%;margin-top:.4rem}th,td{text-align:left;vertical-align:top;border-top:1px solid var(--line);padding:.3rem .5rem}th{color:var(--muted);font-weight:600}" +
        ".chip{display:inline-block;vertical-align:middle;margin-left:.5rem;padding:.1rem .65rem;border-radius:999px;background:var(--chip);color:var(--chipfg);font-size:.8rem;font-weight:600;line-height:1.5}.req{color:var(--destructive);font-size:.75rem}.default{color:var(--muted)}code{font:13px ui-monospace,monospace}";
}
