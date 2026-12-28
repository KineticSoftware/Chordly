using System.Collections.Frozen;
using System.Globalization;
using System.Reflection;
using System.Text;
using Chordly.Common;
using ModelContextProtocol.Server;
using NetCord;

namespace Chordly.Access;

/// <summary>One tool and the permissions it declares.</summary>
internal sealed record ToolPermissions(
    string Tool,
    string Method,
    string Group,
    bool Declared,
    Permissions Required,
    Permissions Optional,
    string? When,
    bool ReadOnly = false);

/// <summary>
/// Reads <see cref="RequiresDiscordPermissionsAttribute"/> from every tool and turns permission sets into the
/// labels shown in the Discord Developer Portal, permission integers and invite links.
/// </summary>
internal static class PermissionCatalog
{
    private static readonly Lazy<IReadOnlyList<ToolPermissions>> s_all = new(Discover);

    /// <summary>Labels exactly as the Developer Portal shows them.</summary>
    private static readonly (Permissions Flag, string Label)[] s_labels =
    [
        (Permissions.CreateInstantInvite, "Create Invite"),
        (Permissions.KickUsers, "Kick Members"),
        (Permissions.BanUsers, "Ban Members"),
        (Permissions.Administrator, "Administrator"),
        (Permissions.ManageChannels, "Manage Channels"),
        (Permissions.ManageGuild, "Manage Server"),
        (Permissions.AddReactions, "Add Reactions"),
        (Permissions.ViewAuditLog, "View Audit Log"),
        (Permissions.PrioritySpeaker, "Priority Speaker"),
        (Permissions.Stream, "Video"),
        (Permissions.ViewChannel, "View Channels"),
        (Permissions.SendMessages, "Send Messages"),
        (Permissions.SendTtsMessages, "Send TTS Messages"),
        (Permissions.ManageMessages, "Manage Messages"),
        (Permissions.EmbedLinks, "Embed Links"),
        (Permissions.AttachFiles, "Attach Files"),
        (Permissions.ReadMessageHistory, "Read Message History"),
        (Permissions.MentionEveryone, "Mention Everyone"),
        (Permissions.UseExternalEmojis, "Use External Emojis"),
        (Permissions.ViewGuildInsights, "View Server Insights"),
        (Permissions.Connect, "Connect"),
        (Permissions.Speak, "Speak"),
        (Permissions.MuteUsers, "Mute Members"),
        (Permissions.DeafenUsers, "Deafen Members"),
        (Permissions.MoveUsers, "Move Members"),
        (Permissions.UseVoiceActivityDetection, "Use Voice Activity"),
        (Permissions.ChangeNickname, "Change Nickname"),
        (Permissions.ManageNicknames, "Manage Nicknames"),
        (Permissions.ManageRoles, "Manage Roles"),
        (Permissions.ManageWebhooks, "Manage Webhooks"),
        (Permissions.ManageGuildExpressions, "Manage Expressions"),
        (Permissions.UseApplicationCommands, "Use Slash Commands"),
        (Permissions.RequestToSpeak, "Request To Speak"),
        (Permissions.ManageEvents, "Manage Events"),
        (Permissions.ManageThreads, "Manage Threads"),
        (Permissions.CreatePublicThreads, "Create Public Threads"),
        (Permissions.CreatePrivateThreads, "Create Private Threads"),
        (Permissions.UseExternalStickers, "Use External Stickers"),
        (Permissions.SendMessagesInThreads, "Send Messages in Threads"),
        (Permissions.UseEmbeddedActivities, "Use Embedded Activities"),
        (Permissions.ModerateUsers, "Moderate Members"),
        (Permissions.UseSoundboard, "Use Soundboard"),
        (Permissions.CreateGuildExpressions, "Create Expressions"),
        (Permissions.CreateEvents, "Create Events"),
        (Permissions.UseExternalSounds, "Use External Sounds"),
        (Permissions.SendVoiceMessages, "Send Voice Messages"),
        (Permissions.SetVoiceChannelStatus, "Set Voice Channel Status"),
        (Permissions.SendPolls, "Create Polls"),
        (Permissions.UseExternalApplications, "Use External Apps"),
        (Permissions.PinMessages, "Pin Messages"),
        (Permissions.BypassSlowmode, "Bypass Slowmode"),
    ];

    public static IReadOnlyList<ToolPermissions> All => s_all.Value;

    /// <summary>Finds a tool by its C# method name (what <c>[CallerMemberName]</c> yields inside a tool).</summary>
    /// <param name="method">The C# method name of the tool.</param>
    /// <returns>The tool's permissions, or null when the method is not a tool.</returns>
    public static ToolPermissions? ForMethod(string method)
        => s_byMethod.Value.TryGetValue(method, out var tool) ? tool : null;

    /// <summary>Finds a tool by the name clients see.</summary>
    /// <param name="toolName">The tool name clients see.</param>
    /// <returns>The tool's permissions, or null when there is no such tool.</returns>
    public static ToolPermissions? ForTool(string toolName)
        => s_byTool.Value.TryGetValue(toolName, out var tool) ? tool : null;

    private static readonly Lazy<FrozenDictionary<string, ToolPermissions>> s_byTool = new(() => All.ToFrozenDictionary(t => t.Tool, StringComparer.Ordinal));

    private static readonly Lazy<FrozenDictionary<string, ToolPermissions>> s_byMethod = new(() =>
    {
        Dictionary<string, ToolPermissions> map = new(StringComparer.Ordinal);
        foreach (var tool in All)
        {
            map.TryAdd(tool.Method, tool);
        }

        return map.ToFrozenDictionary(StringComparer.Ordinal);
    });

    /// <summary>Portal labels of the permissions in <paramref name="permissions"/>, in bit order.</summary>
    /// <param name="permissions">The permission flags to name.</param>
    /// <returns>The portal labels in the order they are declared.</returns>
    public static IReadOnlyList<string> Labels(Permissions permissions)
    {
        List<string> labels = [];
        foreach (var (flag, label) in s_labels)
        {
            if (flag != 0 && (permissions & flag) == flag)
            {
                labels.Add(label);
            }
        }

        return labels;
    }

    /// <summary>Adds what <see cref="Labels"/> returns to a text, separated by commas.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="permissions">The permission flags to name.</param>
    public static void AppendLabels(StringBuilder sb, Permissions permissions)
    {
        var separator = string.Empty;
        foreach (var (flag, label) in s_labels)
        {
            if (flag != 0 && (permissions & flag) == flag)
            {
                sb.Append(separator).Append(label);
                separator = ", ";
            }
        }
    }

    /// <summary>Parses a comma-separated list of portal labels. Returns false on an unknown label.</summary>
    /// <param name="text">Comma-separated labels; empty, "-" or "none" mean no permissions.</param>
    /// <param name="permissions">Receives the combined flags.</param>
    /// <returns>True when every label was known.</returns>
    public static bool TryParseLabels(string? text, out Permissions permissions)
    {
        permissions = 0;
        if (string.IsNullOrWhiteSpace(text) || text.Trim() is "-" or "none")
        {
            return true;
        }

        foreach (var part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var match = s_labels.FirstOrDefault(l => string.Equals(l.Label, part, StringComparison.OrdinalIgnoreCase));
            if (match.Label is null)
            {
                return false;
            }

            permissions |= match.Flag;
        }

        return true;
    }

    /// <summary>The permission integer Discord expects in an authorize URL.</summary>
    /// <param name="permissions">The permission flags.</param>
    /// <returns>The flags as the decimal text Discord uses.</returns>
    public static string ToInteger(Permissions permissions) => ((ulong)permissions).ToString(CultureInfo.InvariantCulture);

    /// <summary>Builds the bot authorize link: scope <c>bot</c> (plus <c>applications.commands</c> only when <paramref name="commands"/> is set, for <c>/botname</c>), with exactly the given permissions.</summary>
    /// <param name="applicationId">The bot's application ID.</param>
    /// <param name="permissions">The permissions to ask for.</param>
    /// <param name="guildId">A server to preselect, or null to let the person choose.</param>
    /// <param name="commands">Whether to ask for the slash-command scope as well.</param>
    /// <returns>The authorize URL.</returns>
    public static string InviteUrl(string applicationId, Permissions permissions, string? guildId = null, bool commands = false)
    {
        var url = $"https://discord.com/oauth2/authorize?client_id={Uri.EscapeDataString(applicationId)}&scope={(commands ? "bot%20applications.commands" : "bot")}&permissions={ToInteger(permissions)}";
        return guildId is null ? url : $"{url}&guild_id={Uri.EscapeDataString(guildId)}&disable_guild_select=true";
    }

    /// <summary>The union of required (and optionally optional) permissions of the given tool groups; all groups if none given.</summary>
    /// <param name="groups">Tool group names to include, or null for all groups.</param>
    /// <param name="includeOptional">Whether to add the optional permissions too.</param>
    /// <returns>The combined permission flags.</returns>
    public static Permissions Union(IEnumerable<string>? groups = null, bool includeOptional = false)
    {
        var wanted = groups?.ToHashSet(StringComparer.OrdinalIgnoreCase);
        Permissions result = 0;
        foreach (var tool in All.Where(t => wanted is null || wanted.Count == 0 || wanted.Contains(t.Group)))
        {
            result |= tool.Required;
            if (includeOptional)
            {
                result |= tool.Optional;
            }
        }

        return result;
    }

    /// <summary>Reads the permission declarations of every tool method in this assembly.</summary>
    /// <returns>One entry per tool.</returns>
    private static List<ToolPermissions> Discover()
    {
        List<ToolPermissions> tools = [];
        foreach (var type in typeof(PermissionCatalog).Assembly.GetTypes().Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null))
        {
            var group = type.GetCustomAttribute<ToolGroupAttribute>()?.Name
                ?? (type.Name.EndsWith("Tools", StringComparison.Ordinal) ? type.Name[..^"Tools".Length] : type.Name);
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (method.GetCustomAttribute<McpServerToolAttribute>() is not { } tool)
                {
                    continue;
                }

                var declared = method.GetCustomAttribute<RequiresDiscordPermissionsAttribute>();
                tools.Add(new ToolPermissions(
                    tool.Name ?? method.Name,
                    method.Name,
                    group,
                    declared is not null,
                    declared?.Required ?? 0,
                    declared?.Optional ?? 0,
                    declared?.When,
                    tool.ReadOnly));
            }
        }

        return [.. tools.OrderBy(t => t.Group, StringComparer.Ordinal).ThenBy(t => t.Tool, StringComparer.Ordinal)];
    }
}
