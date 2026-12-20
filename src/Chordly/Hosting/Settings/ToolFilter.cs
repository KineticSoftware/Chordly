using Chordly.Access;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol;

namespace Chordly.Hosting.Settings;

/// <summary>
/// Hides tools the operator did not enable: by group (<c>CHORDLY_TOOL_GROUPS</c>) and/or to the read-only ones
/// (<c>CHORDLY_READONLY</c>). A hidden tool is not listed and a call to it is refused, so a client that remembers a name
/// still cannot use it.
/// </summary>
internal sealed class ToolFilter
{
    private readonly HashSet<string>? _groups;
    private readonly bool _readOnly;

    public ToolFilter(ToolFilterOptions options)
    {
        _readOnly = options.ReadOnly;
        if (!string.IsNullOrWhiteSpace(options.Groups))
        {
            _groups = new HashSet<string>(
                options.Groups.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
                StringComparer.OrdinalIgnoreCase);
        }
    }

    public bool IsActive => _groups is { Count: > 0 } || _readOnly;

    /// <summary>Every group name that can be listed, in order.</summary>
    public static IReadOnlyList<string> KnownGroups { get; } = [.. PermissionCatalog.All.Select(t => t.Group).Distinct(StringComparer.Ordinal)];

    /// <summary>The first name in a comma-separated list that is not a tool group, or null.</summary>
    /// <param name="groups">Comma-separated group names, or null.</param>
    /// <returns>The first group name that is not a tool group, or null when all are known.</returns>
    public static string? UnknownGroup(string? groups)
        => string.IsNullOrWhiteSpace(groups)
            ? null
            : groups.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(g => !KnownGroups.Contains(g, StringComparer.OrdinalIgnoreCase));

    /// <summary>Whether a tool is offered under the configured groups and read-only setting.</summary>
    /// <param name="toolName">The tool name.</param>
    /// <returns>True when the tool is offered.</returns>
    public bool Allows(string toolName)
    {
        if (!IsActive)
        {
            return true;
        }

        var tool = PermissionCatalog.ForTool(toolName);
        return tool is not null
            && (_groups is not { Count: > 0 } || _groups.Contains(tool.Group))
            && (!_readOnly || tool.ReadOnly);
    }
}

internal static class ToolFilterExtensions
{
    /// <summary>Hides the tools the filter does not allow from the tool list and refuses calls to them.</summary>
    /// <param name="builder">The MCP server builder.</param>
    /// <returns>The same builder.</returns>
    public static IMcpServerBuilder WithDiscordToolFilter(this IMcpServerBuilder builder)
        => builder.WithRequestFilters(filters =>
        {
            filters.AddListToolsFilter(next => async (context, cancellationToken) =>
            {
                var result = await next(context, cancellationToken);
                if (From(context.Services) is { IsActive: true } filter)
                {
                    result.Tools = [.. result.Tools.Where(t => filter.Allows(t.Name))];
                }

                return result;
            });

            filters.AddCallToolFilter(next => async (context, cancellationToken) =>
                context.Params?.Name is { } name && From(context.Services) is { IsActive: true } filter && !filter.Allows(name)
                    ? new CallToolResult
                    {
                        IsError = true,
                        Content = [new TextContentBlock { Text = $"The tool '{name}' is not enabled on this server (CHORDLY_TOOL_GROUPS or CHORDLY_READONLY)." }],
                    }
                    : await next(context, cancellationToken));
        });

    // One filter for the life of the process (registered as a singleton), so a call does not build a set each time.
    /// <summary>The tool filter from the request's services.</summary>
    /// <param name="services">The request's services, or null.</param>
    /// <returns>The filter, or null when there are no services.</returns>
    private static ToolFilter? From(IServiceProvider? services) => services?.GetService<ToolFilter>();
}
