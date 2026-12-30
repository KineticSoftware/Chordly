using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chordly.Common;
using NetCord;
using NetCord.Rest;
using NetCord.Rest.RateLimits;

namespace Chordly.Server;

/// <summary>The text of <c>get_server</c> (the overview and each extra section) and of <c>prune_members</c>.</summary>
internal static class ServerDescriptions
{
    /// <summary>Reads the server, its channel counts and its owner, and adds the first part of <c>get_server</c>.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="id">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The builder.</returns>
    public static async Task<StringBuilder> ReadOverviewAsync(StringBuilder sb, RestClient rest, GuildId id, CancellationToken cancellationToken)
    {
        // The same request NetCord makes, query and rate-limit resource included.
        using var guild = await RawRest.GetPooledAsync(rest, $"/guilds/{id}", cancellationToken, "?with_counts=True", new TopLevelResourceInfo(id.Value))
            ?? throw new JsonException("Discord sent an empty answer instead of the server.");
        var channels = await ChannelCounts.GetAsync(rest, id, cancellationToken);
        var owner = await rest.GetUserAsync(guild.Root.GetProperty("owner_id"u8).GetId(), cancellationToken: cancellationToken);
        AppendOverview(sb, guild.Root, channels, owner);
        return sb;
    }

    /// <summary>The first part of <c>get_server</c>: name, owner, member and channel counts, boosts and settings.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="guild">The server as Discord sent it, asked for with its counts. NetCord's object also holds every role, emoji and sticker.</param>
    /// <param name="channels">How many channels the server has.</param>
    /// <param name="owner">The server's owner.</param>
    public static void AppendOverview(StringBuilder sb, JsonElement guild, ChannelCounts channels, User owner)
    {
        var id = guild.GetProperty("id"u8).GetId();
        sb.Append(CultureInfo.InvariantCulture,
            $"""
            Server Name: {guild.GetProperty("name"u8).GetString()}
            Server ID: {id}
            Owner: {owner.Username}
            Created On: {NetCord.Snowflake.Timestamp(id):yyyy-MM-dd}
            Members: {Number(guild.Field("approximate_member_count"u8))}
            Channels:
             - Text: {channels.Text}
             - Announcement: {channels.Announcement}
             - Forum: {channels.Forum}
             - Media: {channels.Media}
             - Voice: {channels.Voice}
             - Stage: {channels.Stage}
             - Categories: {channels.Categories}
            Boosts:
             - Count: {Number(guild.Field("premium_subscription_count"u8))}
             - Tier: {guild.GetProperty("premium_tier"u8).GetInt32()}
            Settings:
             - Verification level: {(VerificationLevel)guild.GetProperty("verification_level"u8).GetInt32()}
             - Default notifications: {(DefaultMessageNotificationLevel)guild.GetProperty("default_message_notifications"u8).GetInt32()}
             - Content filter: {(ContentFilter)guild.GetProperty("explicit_content_filter"u8).GetInt32()}
             - Locale: {guild.GetProperty("preferred_locale"u8).GetString()}
            """);
        if (guild.Field("description"u8).TextOrNull() is { Length: > 0 } description)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\nDescription: {description}");
        }
    }

    /// <summary>A count Discord may leave out, or send as <c>null</c>.</summary>
    /// <param name="count">The field.</param>
    /// <returns>The count, or null, which is written as nothing.</returns>
    private static int? Number(JsonElement count) => count.HasValue() ? count.GetInt32() : null;

    /// <summary>The server preview section: approximate counts, emojis, stickers and features.</summary>
    /// <param name="preview">The server's preview.</param>
    /// <returns>The section body.</returns>
    public static string Preview(GuildPreview preview)
        => string.Create(CultureInfo.InvariantCulture,
            $" - Approximate members: {preview.ApproximateUserCount}, online: {preview.ApproximatePresenceCount}\n - Emojis: {preview.Emojis.Count}, stickers: {preview.Stickers.Count}\n - Features: {(preview.Features.Count == 0 ? "none" : string.Join(", ", preview.Features))}");

    /// <summary>The vanity invite section.</summary>
    /// <param name="vanity">The server's vanity invite.</param>
    /// <returns>The section body.</returns>
    public static string VanityUrl(GuildVanityInvite vanity)
        => string.IsNullOrEmpty(vanity.Code) ? " - none set" : string.Create(CultureInfo.InvariantCulture, $" - discord.gg/{vanity.Code} ({vanity.Uses} uses)");

    /// <summary>The widget section.</summary>
    /// <param name="settings">The widget's settings.</param>
    /// <param name="widget">The widget itself, or null when it is off.</param>
    /// <returns>The section body.</returns>
    public static string Widget(GuildWidgetSettings settings, GuildWidget? widget)
    {
        var text = string.Create(CultureInfo.InvariantCulture, $" - Enabled: {settings.Enabled}, invite channel: {settings.ChannelId?.ToString(CultureInfo.InvariantCulture) ?? "none"}");
        return widget is null
            ? text
            : string.Create(CultureInfo.InvariantCulture, $"{text}\n - Online: {widget.PresenceCount}, voice channels: {widget.Channels.Count}, invite: {widget.InstantInvite ?? "none"}");
    }

    /// <summary>The welcome screen section.</summary>
    /// <param name="screen">The welcome screen.</param>
    /// <returns>The section body.</returns>
    public static string WelcomeScreen(GuildWelcomeScreen screen)
    {
        var sb = StringBuilders.Rent();
        sb.Append(CultureInfo.InvariantCulture, $" - Description: {screen.Description ?? "none"}");
        foreach (var channel in screen.WelcomeChannels.Values)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\n - Channel {channel.Id}: {channel.Description}");
            if (channel.EmojiName is not null)
            {
                sb.Append(' ').Append(channel.EmojiName);
            }
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>The onboarding section: mode, default channels and questions.</summary>
    /// <param name="onboarding">The server's onboarding.</param>
    /// <returns>The section body.</returns>
    public static string Onboarding(GuildOnboarding onboarding)
    {
        var sb = StringBuilders.Rent();
        sb.Append(CultureInfo.InvariantCulture, $" - Enabled: {onboarding.Enabled}, mode: {onboarding.Mode}, default channels: ");
        if (onboarding.DefaultChannelIds.Count == 0)
        {
            sb.Append("none");
        }
        else
        {
            sb.AppendJoin(", ", onboarding.DefaultChannelIds);
        }

        foreach (var prompt in onboarding.Prompts)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\n - Question \"{prompt.Title}\" ({prompt.Options.Count} options{(prompt.Required ? ", required" : string.Empty)})");
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>The integrations section.</summary>
    /// <param name="integrations">The server's integrations.</param>
    /// <returns>The section body.</returns>
    public static string Integrations(IReadOnlyList<Integration> integrations)
    {
        if (integrations.Count == 0)
        {
            return " - none";
        }

        var sb = StringBuilders.Rent();
        for (var i = 0; i < integrations.Count; i++)
        {
            var integration = integrations[i];
            sb.Append(i == 0 ? string.Empty : "\n").Append(CultureInfo.InvariantCulture, $" - {integration.Name} (ID: {integration.Id}) | {integration.Type} | {(integration.Enabled ? "enabled" : "disabled")}");
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>The voice regions section.</summary>
    /// <param name="regions">The voice regions the server can use.</param>
    /// <returns>The section body.</returns>
    public static string VoiceRegions(IEnumerable<VoiceRegion> regions)
    {
        var sb = StringBuilders.Rent();
        foreach (var region in regions)
        {
            sb.Append(sb.Length == 0 ? string.Empty : "\n").Append(CultureInfo.InvariantCulture, $" - {region.Name} ({region.Id}){(region.Optimal ? " optimal" : string.Empty)}{(region.Deprecated ? " deprecated" : string.Empty)}");
        }

        var text = StringBuilders.ToStringAndReturn(sb);
        return text.Length == 0 ? " - none" : text;
    }

    /// <summary>The templates section.</summary>
    /// <param name="templates">The server's templates.</param>
    /// <returns>The section body.</returns>
    public static string Templates(IEnumerable<GuildTemplate> templates)
    {
        var sb = StringBuilders.Rent();
        foreach (var template in templates)
        {
            sb.Append(sb.Length == 0 ? string.Empty : "\n").Append(CultureInfo.InvariantCulture,
                $" - {template.Name} | code {template.Code} | used {template.UsageCount} times{(template.IsDirty == true ? " | has unsynced changes" : string.Empty)}");
        }

        var text = StringBuilders.ToStringAndReturn(sb);
        return text.Length == 0 ? " - none" : text;
    }

    /// <summary>The new member welcome section: the welcome message, the first actions and the resource channels.</summary>
    /// <param name="welcome">Discord's answer, or null when nothing is set up.</param>
    /// <returns>The section body.</returns>
    public static string NewMemberWelcome(JsonNode? welcome)
    {
        if (welcome is null)
        {
            return " - not set up";
        }

        var sb = StringBuilders.Rent();
        sb.Append(CultureInfo.InvariantCulture, $" - Enabled: {welcome["enabled"]}");
        if (welcome["welcome_message"] is { } message)
        {
            sb.Append("\n - Message from ");
            var authors = message["author_ids"] as JsonArray;
            for (var i = 0; i < authors?.Count; i++)
            {
                sb.Append(i == 0 ? string.Empty : ", ").Append(authors[i]?.ToString());
            }

            sb.Append(CultureInfo.InvariantCulture, $": {message["message"]}");
        }

        foreach (var action in welcome["new_member_actions"] as JsonArray ?? [])
        {
            sb.Append(CultureInfo.InvariantCulture, $"\n - First action in channel {action?["channel_id"]}: {action?["title"]} ({action?["description"]})");
        }

        foreach (var channel in welcome["resource_channels"] as JsonArray ?? [])
        {
            sb.Append(CultureInfo.InvariantCulture, $"\n - Resource channel {channel?["channel_id"]}: {channel?["title"]} ({channel?["description"]})");
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>The prune estimate section: how many members a prune would remove.</summary>
    /// <param name="count">How many Discord counted.</param>
    /// <param name="days">The days of inactivity counted.</param>
    /// <param name="roles">Role IDs whose only-holders were counted too, or empty.</param>
    /// <returns>The section body.</returns>
    public static string PruneEstimate(int count, int days, ulong[] roles)
    {
        var whom = roles.Length == 0 ? "without roles" : $"without roles or with only the roles {string.Join(", ", roles)}";
        return string.Create(CultureInfo.InvariantCulture, $" - {count} members inactive for {days} days or more and {whom} would be removed by prune_members");
    }

    /// <summary>What <c>prune_members</c> says after a dry run.</summary>
    /// <param name="count">How many members would be removed.</param>
    /// <param name="days">The days of inactivity counted.</param>
    /// <param name="roles">How many roles' only-holders were counted too.</param>
    /// <returns>The text.</returns>
    public static string PruneDryRun(int count, int days, int roles)
        => string.Create(CultureInfo.InvariantCulture, $"Dry run: {count} members inactive for {days} days or more would be removed{AlsoWithRoles(roles)}. Nothing was removed. Call again with dryRun false to remove them.");

    /// <summary>What <c>prune_members</c> says after removing members.</summary>
    /// <param name="count">How many members were removed, or null when Discord did not say.</param>
    /// <param name="days">The days of inactivity used.</param>
    /// <param name="roles">How many roles' only-holders were removed too.</param>
    /// <returns>The text.</returns>
    public static string Pruned(int? count, int days, int roles)
        => string.Create(CultureInfo.InvariantCulture, $"Removed {count ?? 0} members inactive for {days} days or more{AlsoWithRoles(roles)}.");

    /// <summary>The note that members holding only the given roles were counted as well.</summary>
    /// <param name="roles">How many roles were given.</param>
    /// <returns>The note with its leading space, or empty text when none were.</returns>
    private static string AlsoWithRoles(int roles)
        => roles == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $" (including members with only {roles} given role(s))");
}
