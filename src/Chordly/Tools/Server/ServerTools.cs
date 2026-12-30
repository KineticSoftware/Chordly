using System.ComponentModel;
using System.Globalization;
using System.Text;
using Chordly.Access;
using Chordly.Common;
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
        When = "Only for some include values: vanity_url, widget, templates and integrations need Manage Server, onboarding needs Manage Server and Manage Roles, " +
        "prune_estimate needs Kick Members and Manage Server (Administrator on a server with PRUNE_REQUIRES_ADMIN), welcome_screen needs Manage Server unless the server is a Community server, join_requests needs Manage Server (Discord answered 40006, so this is still unverified), and templates also need the bot to view every channel. A section the bot may not read is reported in place; the rest is still shown")]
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
        var extras = ServerSections.Parse(include);
        ToolArguments.Range(pruneDays, 1, 30, nameof(pruneDays));
        var pruneRoles = ToolArguments.Ids(pruneRoleIds, nameof(pruneRoleIds));
        var requestStatus = JoinRequests.ParseStatus(joinRequestStatus);

        var (guild, channels, owner) = await DiscordErrors.RunAsync(async () =>
        {
            var guild = await rest.GetGuildAsync(id.Value, withCounts: true, cancellationToken: cancellationToken);
            var channels = await ChannelCounts.GetAsync(rest, id, cancellationToken);
            var owner = await rest.GetUserAsync(guild.OwnerId, cancellationToken: cancellationToken);
            return (guild, channels, owner);
        });

        var sb = new StringBuilder();
        ServerDescriptions.AppendOverview(sb, guild, channels, owner);
        foreach (var extra in extras)
        {
            sb.Append("\n\n").Append(extra switch
            {
                "preview" => await ServerSections.UnderTitleAsync("Preview", () => PreviewAsync(id, cancellationToken)),
                "vanity_url" => await ServerSections.UnderTitleAsync("Vanity URL", () => VanityAsync(id, cancellationToken)),
                "widget" => await ServerSections.UnderTitleAsync("Widget", () => WidgetAsync(id, cancellationToken)),
                "welcome_screen" => await ServerSections.UnderTitleAsync("Welcome screen", () => WelcomeAsync(id, cancellationToken)),
                "new_member_welcome" => await ServerSections.UnderTitleAsync("New member welcome", () => NewMemberWelcomeAsync(id, cancellationToken)),
                "join_requests" => await ServerSections.UnderTitleAsync("Join requests", () => JoinRequestsAsync(id, requestStatus, cancellationToken)),
                "onboarding" => await ServerSections.UnderTitleAsync("Onboarding", () => OnboardingAsync(id, cancellationToken)),
                "integrations" => await ServerSections.UnderTitleAsync("Integrations", () => IntegrationsAsync(id, cancellationToken)),
                "voice_regions" => await ServerSections.UnderTitleAsync("Voice regions", () => VoiceRegionsAsync(id, cancellationToken)),
                "templates" => await ServerSections.UnderTitleAsync("Templates", () => TemplatesAsync(id, cancellationToken)),
                _ => await ServerSections.UnderTitleAsync("Prune estimate", () => PruneEstimateAsync(id, pruneDays, pruneRoles, cancellationToken)),
            });
        }

        return sb.ToString();
    }

    /// <summary>The server preview section.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> PreviewAsync(GuildId id, CancellationToken cancellationToken)
        => ServerDescriptions.Preview(await DiscordErrors.RunAsync(() => rest.GetGuildPreviewAsync(id.Value, cancellationToken: cancellationToken), nameof(GetServer)));

    /// <summary>The vanity invite section.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> VanityAsync(GuildId id, CancellationToken cancellationToken)
        => ServerDescriptions.VanityUrl(await DiscordErrors.RunAsync(() => rest.GetGuildVanityInviteAsync(id.Value, cancellationToken: cancellationToken), nameof(GetServer)));

    /// <summary>The widget section; the widget itself is only read when it is on.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> WidgetAsync(GuildId id, CancellationToken cancellationToken)
    {
        var settings = await DiscordErrors.RunAsync(() => rest.GetGuildWidgetSettingsAsync(id.Value, cancellationToken: cancellationToken), nameof(GetServer));
        var widget = settings.Enabled
            ? await DiscordErrors.RunAsync(() => rest.GetGuildWidgetAsync(id.Value, cancellationToken: cancellationToken), nameof(GetServer))
            : null;
        return ServerDescriptions.Widget(settings, widget);
    }

    /// <summary>The welcome screen section.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> WelcomeAsync(GuildId id, CancellationToken cancellationToken)
        => ServerDescriptions.WelcomeScreen(await DiscordErrors.RunAsync(() => rest.GetGuildWelcomeScreenAsync(id.Value, cancellationToken: cancellationToken), nameof(GetServer)));

    /// <summary>The onboarding section.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> OnboardingAsync(GuildId id, CancellationToken cancellationToken)
        => ServerDescriptions.Onboarding(await DiscordErrors.RunAsync(() => rest.GetGuildOnboardingAsync(id.Value, cancellationToken: cancellationToken), nameof(GetServer)));

    /// <summary>The integrations section.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> IntegrationsAsync(GuildId id, CancellationToken cancellationToken)
        => ServerDescriptions.Integrations(await DiscordErrors.RunAsync(() => rest.GetGuildIntegrationsAsync(id.Value, cancellationToken: cancellationToken), nameof(GetServer)));

    /// <summary>The voice regions section.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> VoiceRegionsAsync(GuildId id, CancellationToken cancellationToken)
        => ServerDescriptions.VoiceRegions(await DiscordErrors.RunAsync(() => rest.GetGuildVoiceRegionsAsync(id.Value, cancellationToken: cancellationToken), nameof(GetServer)));

    /// <summary>The templates section.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> TemplatesAsync(GuildId id, CancellationToken cancellationToken)
        => ServerDescriptions.Templates(await DiscordErrors.RunAsync(
            () => rest.GetGuildTemplatesAsync(id.Value, cancellationToken: cancellationToken), nameof(GetServer), DiscordErrors.TemplateAccessNote));

    /// <summary>The new member welcome section.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> NewMemberWelcomeAsync(GuildId id, CancellationToken cancellationToken)
        => ServerDescriptions.NewMemberWelcome(await DiscordErrors.RunAsync(() => RawRest.GetAsync(rest, $"/guilds/{id}/new-member-welcome", cancellationToken), nameof(GetServer)));

    /// <summary>The join requests section.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="status">The request status to list.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> JoinRequestsAsync(GuildId id, string status, CancellationToken cancellationToken)
    {
        var answer = await DiscordErrors.RunAsync(() => RawRest.GetAsync(rest, $"/guilds/{id}/requests?status={status}&limit={JoinRequests.MaxListed}", cancellationToken), nameof(GetServer));
        return JoinRequests.Describe(answer, status);
    }

    /// <summary>The prune estimate section.</summary>
    /// <param name="id">ID of the server.</param>
    /// <param name="days">The days of inactivity to count.</param>
    /// <param name="roles">Role IDs whose only-holders are counted too, or empty.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The section body.</returns>
    private async Task<string> PruneEstimateAsync(GuildId id, int days, ulong[] roles, CancellationToken cancellationToken)
    {
        var count = await DiscordErrors.RunAsync(() => rest.GetGuildPruneCountAsync(id.Value, days, roles.Length == 0 ? null : roles, cancellationToken: cancellationToken), nameof(GetServer));
        return ServerDescriptions.PruneEstimate(count, days, roles);
    }

    // ---- edit_server ----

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
        var edit = new ServerEdit();
        edit.SetProfile(name, description);
        edit.SetModeration(verificationLevel, defaultNotifications, contentFilter);
        edit.SetChannels(afkTimeoutSeconds, afkChannelId, systemChannelId, rulesChannelId, publicUpdatesChannelId, safetyAlertsChannelId);
        edit.SetDisplay(preferredLocale, premiumProgressBar);
        await edit.SetPicturesAsync(icon, splash, banner, discoverySplash, homeHeader, cancellationToken);
        edit.SetSystemChannelMessages(systemChannelFlags);

        // Check the nested parts before anything is sent, so a bad value never leaves the server half changed.
        var welcome = welcomeScreen?.ToOptions();
        var onboard = onboarding?.ToOptions();
        var incident = incidentActions?.ToBody();
        var widgetSettings = widget?.ToOptions();

        if (edit.Changes.Count == 0 && widgetSettings is null && welcome is null && onboard is null && incident is null)
        {
            throw new McpException("Nothing to change: give at least one setting, or widget, welcomeScreen, onboarding or incidentActions.");
        }

        var applied = new List<string>();
        try
        {
            string? serverName = null;
            List<string>? ignored = null;
            if (edit.Body.Count > 0)
            {
                var result = await DiscordErrors.RunAsync(
                    () => RawRest.SendAsync(rest, HttpMethod.Patch, $"/guilds/{guild}", edit.Body, ToolArguments.Reason(reason), cancellationToken), nameof(EditServer));
                serverName = result?["name"]?.GetValue<string>();
                ignored = edit.IgnoredPictures(result);
                applied.AddRange(edit.Changes);
            }

            if (widgetSettings is not null)
            {
                await DiscordErrors.RunAsync(
                    () => rest.ModifyGuildWidgetSettingsAsync(guild.Value, widgetSettings.ApplyTo, ToolArguments.Reason(reason), cancellationToken), nameof(EditServer));
                applied.Add("widget");
            }

            if (welcome is not null)
            {
                await DiscordErrors.RunAsync(
                    () => rest.ModifyGuildWelcomeScreenAsync(guild.Value, welcome.ApplyTo, ToolArguments.Reason(reason), cancellationToken), nameof(EditServer));
                applied.Add("welcome screen");
            }

            if (onboard is not null)
            {
                await DiscordErrors.RunAsync(
                    () => rest.ModifyGuildOnboardingAsync(guild.Value, onboard.ApplyTo, ToolArguments.Reason(reason), cancellationToken), nameof(EditServer));
                applied.Add("onboarding");
            }

            if (incident is not null)
            {
                await DiscordErrors.RunAsync(
                    () => RawRest.SendAsync(rest, HttpMethod.Put, $"/guilds/{guild}/incident-actions", incident, ToolArguments.Reason(reason), cancellationToken), nameof(EditServer));
                applied.Add("incident actions");
            }

            return ServerEdit.Updated(serverName, guild, applied, ignored);
        }
        catch (McpException ex) when (applied.Count > 0)
        {
            throw new McpException($"Already changed: {string.Join(", ", applied)}. Then it failed: {ex.Message}", ex);
        }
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
        var (body, approves) = JoinRequests.Review(action, rejectionReason);
        var result = await DiscordErrors.RunAsync(
            () => RawRest.SendAsync(rest, HttpMethod.Patch, $"/guilds/{guild}/requests/{request}", body, properties: null, cancellationToken), nameof(ReviewJoinRequest));
        return JoinRequests.Reviewed(result, approves, request);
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
    [RequiresDiscordPermissions(Permissions.KickUsers | Permissions.ManageGuild, When = "A server with the PRUNE_REQUIRES_ADMIN feature asks for Administrator instead")]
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

        if (dryRun)
        {
            var count = await DiscordErrors.RunAsync(() => rest.GetGuildPruneCountAsync(guild.Value, days, roles.Length == 0 ? null : roles, cancellationToken: cancellationToken));
            return ServerDescriptions.PruneDryRun(count, days, roles.Length);
        }

        var pruned = await DiscordErrors.RunAsync(() => rest.GuildPruneAsync(
            guild.Value,
            new GuildPruneProperties(days) { Roles = roles.Length == 0 ? null : roles },
            ToolArguments.Reason(reason),
            cancellationToken));
        return ServerDescriptions.Pruned(pruned, days, roles.Length);
    }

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
        await DiscordErrors.RunAsync(() => rest.DeleteGuildIntegrationAsync(guild.Value, id, ToolArguments.Reason(reason), cancellationToken));
        return $"Removed integration {id.ToString(CultureInfo.InvariantCulture)}.";
    }
}
