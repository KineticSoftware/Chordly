using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text;
using Chordly.Access;
using Chordly.Common;
using Chordly.Images;
using Chordly.Server;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Server;

/// <summary>
/// The server itself: its settings, the optional extras shown by <c>get_server</c>, join requests, member pruning and integrations.
/// </summary>
[McpServerToolType]
[ToolGroup("Server")]
public sealed class ServerTools(RestClient rest, GuildResolver guilds)
{
    private static readonly string[] s_includes =
        ["preview", "vanity_url", "widget", "welcome_screen", "new_member_welcome", "onboarding", "join_requests", "integrations", "voice_regions", "templates", "prune_estimate"];

    private const int MaxJoinRequests = 25;
    private const int MaxRejectionReason = 160;

    /// <summary>
    /// Get detailed information about a Discord server: name, owner, member and channel counts, boosts and settings. Add extras with
    /// include (comma-separated): preview, vanity_url, widget, welcome_screen, onboarding, integrations, voice_regions, templates,
    /// prune_estimate. Channels, roles and emojis have their own tools (list_channels, list_roles, get_expressions)
    /// </summary>
    /// <param name="guildId">Discord server ID (optional when a default server is configured)</param>
    /// <param name="include">Extra sections, comma-separated: preview, vanity_url, widget, welcome_screen, new_member_welcome, onboarding, join_requests, integrations, voice_regions, templates, prune_estimate</param>
    /// <param name="pruneDays">For prune_estimate: days of inactivity to count (1-30, default 7)</param>
    /// <param name="pruneRoleIds">For prune_estimate: comma-separated role IDs; members with only these roles are counted as well</param>
    /// <param name="joinRequestStatus">For join_requests: SUBMITTED (waiting for review, the default), STARTED, APPROVED or REJECTED</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "get_server", Title = "Get server", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [RequiresDiscordPermissions(Optional = Permissions.ManageGuild | Permissions.ManageRoles | Permissions.KickUsers,
        When = "Only for some include values: widget, templates and integrations need Manage Server, onboarding needs Manage Server and Manage Roles, " +
        "prune_estimate needs Kick Members, welcome_screen needs Manage Server unless the server is a Community server, join_requests needs Manage Server (Discord answered 40006, so this is still unverified). A section the bot may not read is reported in place; the rest is still shown")]
    [Description("Get detailed information about a Discord server: name, owner, member and channel counts, boosts and settings. " +
        "Add extras with include (comma-separated): preview, vanity_url, widget, welcome_screen, new_member_welcome, onboarding, join_requests, integrations, voice_regions, templates, prune_estimate. " +
        "Channels, roles and emojis have their own tools (list_channels, list_roles, get_expressions)")]
    public async Task<string> GetServer(
        [Description("Discord server ID (optional when a default server is configured)")] string? guildId = null,
        [Description("Extra sections, comma-separated: preview, vanity_url, widget, welcome_screen, new_member_welcome, onboarding, join_requests, integrations, voice_regions, templates, prune_estimate")] string? include = null,
        [Description("For prune_estimate: days of inactivity to count (1-30, default 7)")] int pruneDays = 7,
        [Description("For prune_estimate: comma-separated role IDs; members with only these roles are counted as well")] string? pruneRoleIds = null,
        [Description("For join_requests: SUBMITTED (waiting for review, the default), STARTED, APPROVED or REJECTED")] string? joinRequestStatus = null,
        CancellationToken cancellationToken = default)
    {
        var id = guilds.Resolve(guildId);
        var extras = ParseIncludes(include);
        ToolArguments.Range(pruneDays, 1, 30, nameof(pruneDays));
        var pruneRoles = ToolArguments.Ids(pruneRoleIds, nameof(pruneRoleIds));
        var requestStatus = JoinRequestStatus(joinRequestStatus);

        var (guild, channels, owner) = await DiscordErrors.RunAsync(async () =>
        {
            var guild = await rest.GetGuildAsync(id, withCounts: true, cancellationToken: cancellationToken);
            var channels = await rest.GetGuildChannelsAsync(id, cancellationToken: cancellationToken);
            var owner = await rest.GetUserAsync(guild.OwnerId, cancellationToken: cancellationToken);
            return (guild, channels, owner);
        });

        // NetCord's voice, stage and announcement channels all derive from TextGuildChannel (F-002),
        // so exclude them to count plain text channels only.
        var text = channels.Count(c => c is TextGuildChannel and not IVoiceGuildChannel and not AnnouncementGuildChannel);
        var voice = channels.Count(c => c is VoiceGuildChannel);
        var categories = channels.Count(c => c is CategoryGuildChannel);

        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture,
            $"""
            Server Name: {guild.Name}
            Server ID: {guild.Id}
            Owner: {owner.Username}
            Created On: {guild.CreatedAt:yyyy-MM-dd}
            Members: {guild.ApproximateUserCount}
            Channels:
             - Text: {text}
             - Voice: {voice}
             - Categories: {categories}
            Boosts:
             - Count: {guild.PremiumSubscriptionCount}
             - Tier: {guild.PremiumTier}
            Settings:
             - Verification level: {guild.VerificationLevel}
             - Default notifications: {guild.DefaultMessageNotificationLevel}
             - Content filter: {guild.ContentFilter}
             - Locale: {guild.PreferredLocale}
            """);
        if (!string.IsNullOrEmpty(guild.Description))
        {
            sb.Append(CultureInfo.InvariantCulture, $"\nDescription: {guild.Description}");
        }

        foreach (var extra in extras)
        {
            sb.Append("\n\n").Append(extra switch
            {
                "preview" => await SectionAsync("Preview", () => PreviewAsync(id, cancellationToken)),
                "vanity_url" => await SectionAsync("Vanity URL", () => VanityAsync(id, cancellationToken)),
                "widget" => await SectionAsync("Widget", () => WidgetAsync(id, cancellationToken)),
                "welcome_screen" => await SectionAsync("Welcome screen", () => WelcomeAsync(id, cancellationToken)),
                "new_member_welcome" => await SectionAsync("New member welcome", () => NewMemberWelcomeAsync(id, cancellationToken)),
                "join_requests" => await SectionAsync("Join requests", () => JoinRequestsAsync(id, requestStatus, cancellationToken)),
                "onboarding" => await SectionAsync("Onboarding", () => OnboardingAsync(id, cancellationToken)),
                "integrations" => await SectionAsync("Integrations", () => IntegrationsAsync(id, cancellationToken)),
                "voice_regions" => await SectionAsync("Voice regions", () => VoiceRegionsAsync(id, cancellationToken)),
                "templates" => await SectionAsync("Templates", () => TemplatesAsync(id, cancellationToken)),
                _ => await SectionAsync("Prune estimate", () => PruneEstimateAsync(id, pruneDays, pruneRoles, cancellationToken)),
            });
        }

        return sb.ToString();
    }

    /// <summary>Parses the comma-separated list of extra sections and refuses a word that names none.</summary>
    /// <param name="include">The comma-separated names, or null.</param>
    /// <returns>The section names.</returns>
    private static string[] ParseIncludes(string? include)
    {
        Span<int> found = stackalloc int[s_includes.Length];
        var count = 0;
        foreach (var word in ToolArguments.EnumerateWords(include))
        {
            var index = IndexOfInclude(word);
            if (index < 0)
            {
                throw new McpException($"include '{word}' is not known. Use any of: {string.Join(", ", s_includes)}.");
            }

            if (!found[..count].Contains(index))
            {
                found[count++] = index;
            }
        }

        if (count == 0)
        {
            return [];
        }

        var result = new string[count];
        for (var i = 0; i < count; i++)
        {
            result[i] = s_includes[found[i]];
        }

        return result;
    }

    /// <summary>Finds a section by name, ignoring case and treating hyphens and spaces as underscores, without building a new string.</summary>
    /// <param name="word">The name as given.</param>
    /// <returns>The index in the list of sections, or -1 when it names none.</returns>
    private static int IndexOfInclude(ReadOnlySpan<char> word)
    {
        for (var k = 0; k < s_includes.Length; k++)
        {
            var key = s_includes[k];
            if (key.Length != word.Length)
            {
                continue;
            }

            var same = true;
            for (var i = 0; i < key.Length && same; i++)
            {
                same = (word[i] is '-' or ' ' ? '_' : char.ToLowerInvariant(word[i])) == key[i];
            }

            if (same)
            {
                return k;
            }
        }

        return -1;
    }

    /// <summary>One extra section; a failure (usually a missing permission) is shown in its place so the other sections still arrive.</summary>
    /// <param name="title">The section's title.</param>
    /// <param name="load">Builds the body.</param>
    /// <returns>The section: its title and body.</returns>
    private static async Task<string> SectionAsync(string title, Func<Task<string>> load)
    {
        try
        {
            return $"{title}:\n{await load()}";
        }
        catch (McpException ex)
        {
            return $"{title}: not available. {ex.Message}";
        }
    }

    /// <summary>The server preview section: approximate counts, emojis, stickers and features.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> PreviewAsync(ulong id, CancellationToken cancellationToken)
    {
        var preview = await DiscordErrors.RunAsync(() => rest.GetGuildPreviewAsync(id, cancellationToken: cancellationToken), nameof(GetServer));
        return string.Create(CultureInfo.InvariantCulture,
            $" - Approximate members: {preview.ApproximateUserCount}, online: {preview.ApproximatePresenceCount}\n - Emojis: {preview.Emojis.Count}, stickers: {preview.Stickers.Count}\n - Features: {(preview.Features.Count == 0 ? "none" : string.Join(", ", preview.Features))}");
    }

    /// <summary>The vanity invite section.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> VanityAsync(ulong id, CancellationToken cancellationToken)
    {
        var vanity = await DiscordErrors.RunAsync(() => rest.GetGuildVanityInviteAsync(id, cancellationToken: cancellationToken), nameof(GetServer));
        return string.IsNullOrEmpty(vanity.Code) ? " - none set" : string.Create(CultureInfo.InvariantCulture, $" - discord.gg/{vanity.Code} ({vanity.Uses} uses)");
    }

    /// <summary>The widget settings section.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> WidgetAsync(ulong id, CancellationToken cancellationToken)
    {
        var settings = await DiscordErrors.RunAsync(() => rest.GetGuildWidgetSettingsAsync(id, cancellationToken: cancellationToken), nameof(GetServer));
        var text = string.Create(CultureInfo.InvariantCulture, $" - Enabled: {settings.Enabled}, invite channel: {settings.ChannelId?.ToString(CultureInfo.InvariantCulture) ?? "none"}");
        if (!settings.Enabled)
        {
            return text;
        }

        var widget = await DiscordErrors.RunAsync(() => rest.GetGuildWidgetAsync(id, cancellationToken: cancellationToken), nameof(GetServer));
        return string.Create(CultureInfo.InvariantCulture, $"{text}\n - Online: {widget.PresenceCount}, voice channels: {widget.Channels.Count}, invite: {widget.InstantInvite ?? "none"}");
    }

    /// <summary>The welcome screen section.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> WelcomeAsync(ulong id, CancellationToken cancellationToken)
    {
        var screen = await DiscordErrors.RunAsync(() => rest.GetGuildWelcomeScreenAsync(id, cancellationToken: cancellationToken), nameof(GetServer));
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $" - Description: {screen.Description ?? "none"}");
        foreach (var channel in screen.WelcomeChannels.Values)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\n - Channel {channel.Id}: {channel.Description}{(channel.EmojiName is null ? string.Empty : " " + channel.EmojiName)}");
        }

        return sb.ToString();
    }

    /// <summary>The onboarding section: mode, default channels and questions.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> OnboardingAsync(ulong id, CancellationToken cancellationToken)
    {
        var onboarding = await DiscordErrors.RunAsync(() => rest.GetGuildOnboardingAsync(id, cancellationToken: cancellationToken), nameof(GetServer));
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $" - Enabled: {onboarding.Enabled}, mode: {onboarding.Mode}, default channels: {(onboarding.DefaultChannelIds.Count == 0 ? "none" : string.Join(", ", onboarding.DefaultChannelIds))}");
        foreach (var prompt in onboarding.Prompts)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\n - Question \"{prompt.Title}\" ({prompt.Options.Count} options{(prompt.Required ? ", required" : string.Empty)})");
        }

        return sb.ToString();
    }

    /// <summary>The integrations section.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> IntegrationsAsync(ulong id, CancellationToken cancellationToken)
    {
        var integrations = await DiscordErrors.RunAsync(() => rest.GetGuildIntegrationsAsync(id, cancellationToken: cancellationToken), nameof(GetServer));
        if (integrations.Count == 0)
        {
            return " - none";
        }

        var sb = new StringBuilder();
        for (var i = 0; i < integrations.Count; i++)
        {
            var integration = integrations[i];
            sb.Append(i == 0 ? string.Empty : "\n").Append(CultureInfo.InvariantCulture, $" - {integration.Name} (ID: {integration.Id}) | {integration.Type} | {(integration.Enabled ? "enabled" : "disabled")}");
        }

        return sb.ToString();
    }

    /// <summary>The voice regions section.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> VoiceRegionsAsync(ulong id, CancellationToken cancellationToken)
    {
        var regions = await DiscordErrors.RunAsync(() => rest.GetGuildVoiceRegionsAsync(id, cancellationToken: cancellationToken), nameof(GetServer));
        var sb = new StringBuilder();
        foreach (var region in regions)
        {
            sb.Append(sb.Length == 0 ? string.Empty : "\n").Append(CultureInfo.InvariantCulture, $" - {region.Name} ({region.Id}){(region.Optimal ? " optimal" : string.Empty)}{(region.Deprecated ? " deprecated" : string.Empty)}");
        }

        return sb.Length == 0 ? " - none" : sb.ToString();
    }

    /// <summary>The templates section.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> TemplatesAsync(ulong id, CancellationToken cancellationToken)
    {
        var templates = (await DiscordErrors.RunAsync(() => rest.GetGuildTemplatesAsync(id, cancellationToken: cancellationToken), nameof(GetServer))).ToList();
        if (templates.Count == 0)
        {
            return " - none";
        }

        var sb = new StringBuilder();
        foreach (var template in templates)
        {
            sb.Append(sb.Length == 0 ? string.Empty : "\n").Append(CultureInfo.InvariantCulture,
                $" - {template.Name} | code {template.Code} | used {template.UsageCount} times{(template.IsDirty == true ? " | has unsynced changes" : string.Empty)}");
        }

        return sb.ToString();
    }

    /// <summary>The new member welcome section: the welcome message, the first actions and the resource channels.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> NewMemberWelcomeAsync(ulong id, CancellationToken cancellationToken)
    {
        var welcome = await DiscordErrors.RunAsync(() => RawRest.GetAsync(rest, $"/guilds/{id}/new-member-welcome", cancellationToken), nameof(GetServer));
        if (welcome is null)
        {
            return " - not set up";
        }

        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $" - Enabled: {welcome["enabled"]}");
        if (welcome["welcome_message"] is { } message)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\n - Message from {string.Join(", ", (message["author_ids"] as JsonArray ?? []).Select(a => a?.ToString()))}: {message["message"]}");
        }

        foreach (var action in welcome["new_member_actions"] as JsonArray ?? [])
        {
            sb.Append(CultureInfo.InvariantCulture, $"\n - First action in channel {action?["channel_id"]}: {action?["title"]} ({action?["description"]})");
        }

        foreach (var channel in welcome["resource_channels"] as JsonArray ?? [])
        {
            sb.Append(CultureInfo.InvariantCulture, $"\n - Resource channel {channel?["channel_id"]}: {channel?["title"]} ({channel?["description"]})");
        }

        return sb.ToString();
    }

    /// <summary>The join requests section: people asking to join a server that screens new members.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="status">The request status to list.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> JoinRequestsAsync(ulong id, string status, CancellationToken cancellationToken)
    {
        var answer = await DiscordErrors.RunAsync(() => RawRest.GetAsync(rest, $"/guilds/{id}/requests?status={status}&limit={MaxJoinRequests}", cancellationToken), nameof(GetServer));
        var requests = answer?["guild_join_requests"] as JsonArray ?? [];
        if (requests.Count == 0)
        {
            return $" - none with status {status}";
        }

        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $" - {requests.Count} shown with status {status} (total {answer?["total"] ?? requests.Count})");
        foreach (var request in requests)
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"\n - Request {request?["id"]} | {request?["user"]?["username"]} (ID: {request?["user_id"]}) | sent {request?["created_at"]}{(request?["rejection_reason"] is { } reason ? $" | rejected: {reason}" : string.Empty)}");
        }

        return sb.ToString();
    }

    /// <summary>Reads the join request status parameter; submitted requests are the ones waiting for review.</summary>
    /// <param name="status">The status given, or null.</param>
    /// <returns>The status in the form Discord uses.</returns>
    private static string JoinRequestStatus(string? status)
    {
        var word = status is null ? "SUBMITTED" : status.Trim().ToUpperInvariant();
        return word is "STARTED" or "SUBMITTED" or "APPROVED" or "REJECTED"
            ? word
            : throw new McpException("joinRequestStatus must be SUBMITTED, STARTED, APPROVED or REJECTED.");
    }

    /// <summary>The prune estimate section: how many members a prune would remove.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="days">The days of inactivity to count.</param>
    /// <param name="roles">Role IDs whose only-holders are counted too, or empty.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> PruneEstimateAsync(ulong id, int days, ulong[] roles, CancellationToken cancellationToken)
    {
        var count = await DiscordErrors.RunAsync(() => rest.GetGuildPruneCountAsync(id, days, roles.Length == 0 ? null : roles, cancellationToken: cancellationToken), nameof(GetServer));
        var whom = roles.Length == 0 ? "without roles" : $"without roles or with only the roles {string.Join(", ", roles)}";
        return string.Create(CultureInfo.InvariantCulture, $" - {count} members inactive for {days} days or more and {whom} would be removed by prune_members");
    }

    // ---- edit_server ----

    /// <summary>The server pictures Discord only keeps for servers with the matching perk, with their names.</summary>
    private static readonly (string Key, string Label, string Needs)[] PicturePerks =
    [
        ("splash", "invite splash", "the invite splash perk, boost level 1"),
        ("banner", "server banner", "the banner perk, boost level 2"),
        ("discovery_splash", "discovery splash", "a Community server"),
        ("home_header", "home header", "a server with the feature for it"),
    ];

    /// <summary>Turns a list of system channel messages to hide into Discord's bit set.</summary>
    /// <param name="names">Comma-separated names; empty text hides nothing.</param>
    /// <returns>The flags as a number.</returns>
    internal static int SystemChannelFlagsOf(string names)
    {
        var flags = 0;
        foreach (var word in ToolArguments.EnumerateWords(names))
        {
            flags |= ToolArguments.Choice(
                word,
                "systemChannelFlags",
                ("join_messages", 1), ("boost_messages", 2), ("setup_tips", 4), ("join_sticker_buttons", 8), ("role_subscription_messages", 16), ("role_subscription_sticker_buttons", 32));
        }

        return flags;
    }

    /// <summary>
    /// Change server settings; give only the fields to change. A channel ID field accepts an empty string to clear it. verificationLevel:
    /// none, low, medium, high or very_high. defaultNotifications: all_messages or only_mentions. contentFilter: disabled,
    /// members_without_roles or all_members. widget, welcomeScreen, onboarding and incidentActions change those parts of the server.
    /// icon, splash, banner, discoverySplash and homeHeader are pictures (base64, a data URI or an https address; empty removes one).
    /// systemChannelFlags is the set of messages the system channel does not post. The server's owner and features cannot be changed
    /// with this tool
    /// </summary>
    /// <param name="guildId">Discord server ID (optional when a default server is configured)</param>
    /// <param name="name">New server name (2-100 characters)</param>
    /// <param name="description">New server description (Community servers)</param>
    /// <param name="verificationLevel">none, low, medium, high or very_high</param>
    /// <param name="defaultNotifications">all_messages or only_mentions</param>
    /// <param name="contentFilter">disabled, members_without_roles or all_members</param>
    /// <param name="afkChannelId">Voice channel ID members are moved to when idle (empty string clears)</param>
    /// <param name="afkTimeoutSeconds">Seconds before an idle member is moved: 60, 300, 900, 1800 or 3600</param>
    /// <param name="systemChannelId">Channel for welcome and boost messages (empty string clears)</param>
    /// <param name="rulesChannelId">Channel with the server rules, for Community servers (empty string clears)</param>
    /// <param name="publicUpdatesChannelId">Channel for updates from Discord, for Community servers (empty string clears)</param>
    /// <param name="safetyAlertsChannelId">Channel for safety alerts from Discord (empty string clears)</param>
    /// <param name="preferredLocale">Preferred locale, e.g. en-US</param>
    /// <param name="premiumProgressBar">Whether the boost progress bar is shown</param>
    /// <param name="icon">The server's picture: base64, a data URI or an https address (PNG, JPEG or GIF, up to 8 MB). Empty removes it. A GIF needs the animated icon perk</param>
    /// <param name="splash">The invite splash image, for servers with the invite splash perk. Same kinds of value as icon</param>
    /// <param name="banner">The server banner image, for servers with the banner perk. Same kinds of value as icon</param>
    /// <param name="discoverySplash">The discovery splash image, for Community servers. Same kinds of value as icon</param>
    /// <param name="homeHeader">The header image of the server home. Same kinds of value as icon</param>
    /// <param name="systemChannelFlags">The system channel messages to hide, comma-separated: join_messages, boost_messages, setup_tips, join_sticker_buttons, role_subscription_messages, role_subscription_sticker_buttons. This replaces the whole set; empty shows them all</param>
    /// <param name="widget">The server widget (enabled, and the channel its invite points at)</param>
    /// <param name="welcomeScreen">The welcome screen (enabled, description, up to 5 channels)</param>
    /// <param name="onboarding">Onboarding (enabled, mode default or advanced, default channel IDs)</param>
    /// <param name="incidentActions">Pause invites or direct messages until a time, during a raid (an empty time lifts the pause)</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "edit_server", Title = "Edit server", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ManageGuild, Optional = Permissions.ManageRoles, When = "Manage Roles is also needed to change the onboarding settings")]
    [Description("Change server settings; give only the fields to change. A channel ID field accepts an empty string to clear it. " +
        "verificationLevel: none, low, medium, high or very_high. defaultNotifications: all_messages or only_mentions. contentFilter: disabled, members_without_roles or all_members. " +
        "widget, welcomeScreen, onboarding and incidentActions change those parts of the server. icon, splash, banner, discoverySplash and homeHeader are pictures (base64, a data URI or an https address; empty removes one). " +
        "systemChannelFlags lists the system channel messages to hide. The server's owner and features cannot be changed with this tool")]
    public async Task<string> EditServer(
        [Description("Discord server ID (optional when a default server is configured)")] string? guildId = null,
        [Description("New server name (2-100 characters)")] string? name = null,
        [Description("New server description (Community servers)")] string? description = null,
        [Description("none, low, medium, high or very_high")] string? verificationLevel = null,
        [Description("all_messages or only_mentions")] string? defaultNotifications = null,
        [Description("disabled, members_without_roles or all_members")] string? contentFilter = null,
        [Description("Voice channel ID members are moved to when idle (empty string clears)")] string? afkChannelId = null,
        [Description("Seconds before an idle member is moved: 60, 300, 900, 1800 or 3600")] int? afkTimeoutSeconds = null,
        [Description("Channel for welcome and boost messages (empty string clears)")] string? systemChannelId = null,
        [Description("Channel with the server rules, for Community servers (empty string clears)")] string? rulesChannelId = null,
        [Description("Channel for updates from Discord, for Community servers (empty string clears)")] string? publicUpdatesChannelId = null,
        [Description("Channel for safety alerts from Discord (empty string clears)")] string? safetyAlertsChannelId = null,
        [Description("Preferred locale, e.g. en-US")] string? preferredLocale = null,
        [Description("Whether the boost progress bar is shown")] bool? premiumProgressBar = null,
        [Description("The server's picture: base64, a data URI or an https address (PNG, JPEG or GIF, up to 8 MB). Empty removes it. A GIF needs the animated icon perk")] string? icon = null,
        [Description("The invite splash image, for servers with the invite splash perk. Same kinds of value as icon")] string? splash = null,
        [Description("The server banner image, for servers with the banner perk. Same kinds of value as icon")] string? banner = null,
        [Description("The discovery splash image, for Community servers. Same kinds of value as icon")] string? discoverySplash = null,
        [Description("The header image of the server home. Same kinds of value as icon")] string? homeHeader = null,
        [Description("The system channel messages to hide, comma-separated: join_messages, boost_messages, setup_tips, join_sticker_buttons, role_subscription_messages, role_subscription_sticker_buttons. This replaces the whole set; empty shows them all")] string? systemChannelFlags = null,
        [Description("The server widget (enabled, and the channel its invite points at)")] WidgetSettings? widget = null,
        [Description("The welcome screen (enabled, description, up to 5 channels)")] WelcomeScreenSettings? welcomeScreen = null,
        [Description("Onboarding (enabled, mode default or advanced, default channel IDs)")] OnboardingSettings? onboarding = null,
        [Description("Pause invites or direct messages until a time, during a raid (an empty time lifts the pause)")] IncidentActionSettings? incidentActions = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var body = new JsonObject();
        var changes = new List<string>();

        if (name is not null)
        {
            ToolArguments.RequireText(name, nameof(name));
            ToolArguments.Range(name.Trim().Length, 2, 100, "name length");
            body["name"] = name.Trim();
            changes.Add("name");
        }

        if (description is not null)
        {
            body["description"] = description.Length == 0 ? null : description;
            changes.Add("description");
        }

        if (verificationLevel is not null)
        {
            body["verification_level"] = ToolArguments.Choice(verificationLevel, nameof(verificationLevel), ("none", 0), ("low", 1), ("medium", 2), ("high", 3), ("very_high", 4));
            changes.Add("verification level");
        }

        if (defaultNotifications is not null)
        {
            body["default_message_notifications"] = ToolArguments.Choice(defaultNotifications, nameof(defaultNotifications), ("all_messages", 0), ("only_mentions", 1));
            changes.Add("default notifications");
        }

        if (contentFilter is not null)
        {
            body["explicit_content_filter"] = ToolArguments.Choice(contentFilter, nameof(contentFilter), ("disabled", 0), ("members_without_roles", 1), ("all_members", 2));
            changes.Add("content filter");
        }

        if (afkTimeoutSeconds is { } timeout)
        {
            if (Array.IndexOf([60, 300, 900, 1800, 3600], timeout) < 0)
            {
                throw new McpException("afkTimeoutSeconds must be 60, 300, 900, 1800 or 3600.");
            }

            body["afk_timeout"] = timeout;
            changes.Add("AFK timeout");
        }

        SetChannel(body, "afk_channel_id", afkChannelId, nameof(afkChannelId), "AFK channel", changes);
        SetChannel(body, "system_channel_id", systemChannelId, nameof(systemChannelId), "system channel", changes);
        SetChannel(body, "rules_channel_id", rulesChannelId, nameof(rulesChannelId), "rules channel", changes);
        SetChannel(body, "public_updates_channel_id", publicUpdatesChannelId, nameof(publicUpdatesChannelId), "updates channel", changes);
        SetChannel(body, "safety_alerts_channel_id", safetyAlertsChannelId, nameof(safetyAlertsChannelId), "safety alerts channel", changes);

        if (preferredLocale is not null)
        {
            ToolArguments.RequireText(preferredLocale, nameof(preferredLocale));
            body["preferred_locale"] = preferredLocale.Trim();
            changes.Add("locale");
        }

        if (premiumProgressBar is { } bar)
        {
            body["premium_progress_bar_enabled"] = bar;
            changes.Add("boost progress bar");
        }

        foreach (var (key, parameter, label, value) in new[]
        {
            ("icon", nameof(icon), "server icon", icon),
            ("splash", nameof(splash), "invite splash", splash),
            ("banner", nameof(banner), "server banner", banner),
            ("discovery_splash", nameof(discoverySplash), "discovery splash", discoverySplash),
            ("home_header", nameof(homeHeader), "home header", homeHeader),
        })
        {
            var picture = await PictureInput.LoadAsync(value, parameter, "server pictures", cancellationToken);
            if (picture.Given)
            {
                body[key] = picture.ToJson();
                changes.Add(label);
            }
        }

        if (systemChannelFlags is not null)
        {
            body["system_channel_flags"] = SystemChannelFlagsOf(systemChannelFlags);
            changes.Add("system channel messages");
        }

        // Check the nested parts before anything is sent, so a bad value never leaves the server half changed.
        var welcome = welcomeScreen is null ? null : welcomeScreen.ToOptions();
        var onboard = onboarding is null ? null : onboarding.ToOptions();
        var incident = incidentActions?.ToBody();
        var widgetChannel = widget is null ? null : SnowflakeParser.Optional(widget.ChannelId, "widget.channelId");

        if (changes.Count == 0 && widget is null && welcome is null && onboard is null && incident is null)
        {
            throw new McpException("Nothing to change: give at least one setting, or widget, welcomeScreen, onboarding or incidentActions.");
        }

        var applied = new List<string>();
        try
        {
            string? serverName = null;
            var ignored = new List<string>();
            if (body.Count > 0)
            {
                var result = await DiscordErrors.RunAsync(
                    () => RawRest.SendAsync(rest, HttpMethod.Patch, $"/guilds/{guild}", body, ToolArguments.Reason(reason), cancellationToken), nameof(EditServer));
                serverName = result?["name"]?.GetValue<string>();

                // Discord answers 200 and leaves a picture unchanged when the server lacks the perk for it.
                foreach (var (key, label, needs) in PicturePerks)
                {
                    if (body.TryGetPropertyValue(key, out var sent) && sent is not null && result is not null && result[key] is null)
                    {
                        ignored.Add($"{label} (needs {needs})");
                    }
                }
                applied.AddRange(changes);
            }

            if (widget is not null)
            {
                await DiscordErrors.RunAsync(() => rest.ModifyGuildWidgetSettingsAsync(
                    guild,
                    options =>
                    {
                        options.Enabled = widget.Enabled;
                        options.ChannelId = widgetChannel;
                    },
                    ToolArguments.Reason(reason),
                    cancellationToken), nameof(EditServer));
                applied.Add("widget");
            }

            if (welcome is not null)
            {
                await DiscordErrors.RunAsync(() => rest.ModifyGuildWelcomeScreenAsync(
                    guild,
                    options =>
                    {
                        options.Enabled = welcome.Enabled;
                        options.Description = welcome.Description;
                        options.WelcomeChannels = welcome.Channels;
                    },
                    ToolArguments.Reason(reason),
                    cancellationToken), nameof(EditServer));
                applied.Add("welcome screen");
            }

            if (onboard is not null)
            {
                await DiscordErrors.RunAsync(() => rest.ModifyGuildOnboardingAsync(
                    guild,
                    options =>
                    {
                        options.Enabled = onboard.Enabled;
                        options.Mode = onboard.Mode;
                        options.DefaultChannelIds = onboard.DefaultChannelIds;
                    },
                    ToolArguments.Reason(reason),
                    cancellationToken), nameof(EditServer));
                applied.Add("onboarding");
            }

            if (incident is not null)
            {
                await DiscordErrors.RunAsync(
                    () => RawRest.SendAsync(rest, HttpMethod.Put, $"/guilds/{guild}/incident-actions", incident, ToolArguments.Reason(reason), cancellationToken), nameof(EditServer));
                applied.Add("incident actions");
            }

            var answer = string.Create(CultureInfo.InvariantCulture, $"Updated server{(serverName is null ? string.Empty : $" **{serverName}**")} (ID: {guild}): {string.Join(", ", applied)}.");
            return ignored.Count == 0
                ? answer
                : answer + $" Discord did not apply the {string.Join(" or the ", ignored)}; the server probably lacks what it needs.";
        }
        catch (McpException ex) when (applied.Count > 0)
        {
            throw new McpException($"Already changed: {string.Join(", ", applied)}. Then it failed: {ex.Message}", ex);
        }
    }

    /// <summary>Adds a channel ID setting (system, rules, updates...) to an edit body; empty text clears it.</summary>
    /// <param name="body">The edit body being built.</param>
    /// <param name="key">The field name Discord uses.</param>
    /// <param name="value">The channel ID text, empty to clear, or null to leave it.</param>
    /// <param name="parameter">The tool parameter name for error messages.</param>
    /// <param name="label">What the channel is, for the list of changes.</param>
    /// <param name="changes">The list of changes made, added to.</param>
    private static void SetChannel(JsonObject body, string key, string? value, string parameter, string label, List<string> changes)
    {
        if (value is null)
        {
            return;
        }

        body[key] = value.Trim().Length == 0 ? null : SnowflakeParser.Require(value, parameter).ToString(CultureInfo.InvariantCulture);
        changes.Add(label);
    }

    // ---- review_join_request ----

    /// <summary>
    /// Approve or reject a request to join a server that screens new members. List the waiting requests with get_server (include
    /// join_requests). A rejection can carry a reason of up to 160 characters, which the person sees
    /// </summary>
    /// <param name="requestId">ID of the join request (shown by get_server with include join_requests)</param>
    /// <param name="action">approve or reject</param>
    /// <param name="rejectionReason">With reject: why (up to 160 characters; the applicant sees it)</param>
    /// <param name="guildId">Discord server ID (optional when a default server is configured)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "review_join_request", Title = "Approve or reject a join request", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ManageGuild, When = "Not verified live: Discord does not say which permission it checks")]
    [Description("Approve or reject a request to join a server that screens new members. List the waiting requests with get_server (include join_requests). " +
        "A rejection can carry a reason of up to 160 characters, which the person sees")]
    public async Task<string> ReviewJoinRequest(
        [Description("ID of the join request (shown by get_server with include join_requests)")] string requestId,
        [Description("approve or reject")] string action,
        [Description("With reject: why (up to 160 characters; the applicant sees it)")] string? rejectionReason = null,
        [Description("Discord server ID (optional when a default server is configured)")] string? guildId = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var request = SnowflakeParser.Require(requestId, nameof(requestId));
        var decision = ToolArguments.Choice(action, nameof(action), ("approve", "APPROVED"), ("reject", "REJECTED"));
        if (rejectionReason is not null && decision != "REJECTED")
        {
            throw new McpException("rejectionReason only goes with action reject.");
        }

        if (rejectionReason is { Length: > MaxRejectionReason })
        {
            throw new McpException($"rejectionReason can be at most {MaxRejectionReason} characters.");
        }

        var body = new JsonObject { ["action"] = decision };
        if (!string.IsNullOrWhiteSpace(rejectionReason))
        {
            body["rejection_reason"] = rejectionReason.Trim();
        }

        var result = await DiscordErrors.RunAsync(
            () => RawRest.SendAsync(rest, HttpMethod.Patch, $"/guilds/{guild}/requests/{request}", body, properties: null, cancellationToken), nameof(ReviewJoinRequest));
        var who = result?["user"]?["username"]?.GetValue<string>() ?? result?["user_id"]?.GetValue<string>() ?? "the applicant";
        return $"{(decision == "APPROVED" ? "Approved" : "Rejected")} join request {request.ToString(CultureInfo.InvariantCulture)} from {who}.";
    }

    // ---- prune ----

    /// <summary>
    /// Remove members who have been inactive for a number of days and have no roles (or only the roles in includeRoleIds). dryRun
    /// defaults to true, which only counts who would be removed; set dryRun to false to remove them. Removed members can rejoin with an
    /// invite
    /// </summary>
    /// <param name="days">Days of inactivity (1-30)</param>
    /// <param name="guildId">Discord server ID (optional when a default server is configured)</param>
    /// <param name="dryRun">When true (the default) only count who would be removed</param>
    /// <param name="includeRoleIds">Comma-separated role IDs: members with only these roles are pruned as well</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "prune_members", Title = "Prune inactive members", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.KickUsers, Optional = Permissions.ManageGuild)]
    [Description("Remove members who have been inactive for a number of days and have no roles (or only the roles in includeRoleIds). " +
        "dryRun defaults to true, which only counts who would be removed; set dryRun to false to remove them. Removed members can rejoin with an invite")]
    public async Task<string> PruneMembers(
        [Description("Days of inactivity (1-30)")] int days = 7,
        [Description("Discord server ID (optional when a default server is configured)")] string? guildId = null,
        [Description("When true (the default) only count who would be removed")] bool dryRun = true,
        [Description("Comma-separated role IDs: members with only these roles are pruned as well")] string? includeRoleIds = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        ToolArguments.Range(days, 1, 30, nameof(days));
        var roles = ToolArguments.Ids(includeRoleIds, nameof(includeRoleIds));
        var withRoles = roles.Length == 0 ? string.Empty : $" (including members with only {roles.Length} given role(s))";

        if (dryRun)
        {
            var count = await DiscordErrors.RunAsync(() => rest.GetGuildPruneCountAsync(guild, days, roles.Length == 0 ? null : roles, cancellationToken: cancellationToken));
            return string.Create(CultureInfo.InvariantCulture, $"Dry run: {count} members inactive for {days} days or more would be removed{withRoles}. Nothing was removed. Call again with dryRun false to remove them.");
        }

        var pruned = await DiscordErrors.RunAsync(() => rest.GuildPruneAsync(
            guild,
            new GuildPruneProperties(days) { Roles = roles.Length == 0 ? null : roles },
            ToolArguments.Reason(reason),
            cancellationToken));
        return string.Create(CultureInfo.InvariantCulture, $"Removed {pruned ?? 0} members inactive for {days} days or more{withRoles}.");
    }

    // ---- templates ----

    // ---- integrations ----

    /// <summary>
    /// Remove an integration (a connected bot, subscription or linked account service) from the server, which also removes the bot
    /// account of a bot integration. get_server with include integrations lists their IDs
    /// </summary>
    /// <param name="integrationId">ID of the integration to remove</param>
    /// <param name="guildId">Discord server ID (optional when a default server is configured)</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "remove_integration", Title = "Remove integration", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ManageGuild)]
    [Description("Remove an integration (a connected bot, subscription or linked account service) from the server, which also removes the bot account of a bot integration. get_server with include integrations lists their IDs")]
    public async Task<string> RemoveIntegration(
        [Description("ID of the integration to remove")] string integrationId,
        [Description("Discord server ID (optional when a default server is configured)")] string? guildId = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var id = SnowflakeParser.Require(integrationId, nameof(integrationId));
        await DiscordErrors.RunAsync(() => rest.DeleteGuildIntegrationAsync(guild, id, ToolArguments.Reason(reason), cancellationToken));
        return $"Removed integration {id.ToString(CultureInfo.InvariantCulture)}.";
    }
}
