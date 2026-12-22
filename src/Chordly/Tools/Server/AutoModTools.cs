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

/// <summary>The audit log and the server's auto moderation rules.</summary>
[McpServerToolType]
[ToolGroup("Server")]
public sealed class AutoModTools(RestClient rest, GuildResolver guilds)
{
    private const int MaxAuditLimit = 100;
    private const int MaxAuditScan = 1000;
    private const int AuditProgressStep = 100;
    private const int MaxTimeoutSeconds = 2_419_200;

    // ---- audit log ----

    /// <summary>
    /// Read the server's audit log, newest first: who did what to whom and why. Filter by userId (who did it) and actionType (for example
    /// GuildUserBanAdd, ChannelCreate, MessageDelete, RoleUpdate; a number also works) and targetId (what was changed; checked in the
    /// newest 1000 entries). For the next page pass before with the last entry ID of the previous page
    /// </summary>
    /// <param name="guildId">Discord server ID (optional when a default server is configured)</param>
    /// <param name="userId">Only entries made by this user</param>
    /// <param name="actionType">Only this kind of action, such as GuildUserBanAdd, ChannelCreate, MessageDelete, RoleUpdate or AutoModerationBlockMessage</param>
    /// <param name="before">Only entries older than this entry ID (for paging)</param>
    /// <param name="limit">Number of entries (1-100, default 25)</param>
    /// <param name="targetId">Only entries about this ID (a user, channel, role, message and so on); looked for in the newest 1000 entries</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "get_audit_log", Title = "Get audit log", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [RequiresDiscordPermissions(Permissions.ViewAuditLog)]
    [Description("Read the server's audit log, newest first: who did what to whom and why. Filter by userId (who did it) and actionType (for example GuildUserBanAdd, ChannelCreate, MessageDelete, RoleUpdate; a number also works). " +
        "Give targetId to see only what happened to one user, channel, role or message (checked in the newest 1000 entries). For the next page pass before with the last entry ID of the previous page")]
    public async Task<string> GetAuditLog(
        [Description("Discord server ID (optional when a default server is configured)")] string? guildId = null,
        [Description("Only entries made by this user")] string? userId = null,
        [Description("Only this kind of action, such as GuildUserBanAdd, ChannelCreate, MessageDelete, RoleUpdate or AutoModerationBlockMessage")] string? actionType = null,
        [Description("Only entries older than this entry ID (for paging)")] string? before = null,
        [Description("Number of entries (1-100, default 25)")] int limit = 25,
        [Description("Only entries about this ID (a user, channel, role, message and so on); looked for in the newest 1000 entries")] string? targetId = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        ToolArguments.Range(limit, 1, MaxAuditLimit, nameof(limit));
        var target = SnowflakeParser.Optional(targetId, nameof(targetId));
        var user = SnowflakeParser.Optional(userId, nameof(userId));
        var cursor = SnowflakeParser.Optional(before, nameof(before));
        var action = ParseAction(actionType);

        var properties = new GuildAuditLogPaginationProperties { UserId = user, ActionType = action, BatchSize = target is null ? limit : MaxAuditLimit };
        if (cursor is { } from)
        {
            properties.From = from;
            properties.Direction = PaginationDirection.Before;
        }

        var scanned = 0;
        ulong lastScanned = 0;
        var entries = await DiscordErrors.RunAsync(async () =>
        {
            var found = new List<RestAuditLogEntry>(limit);
            await foreach (var entry in rest.GetGuildAuditLogAsync(guild, properties).WithCancellation(cancellationToken))
            {
                scanned++;
                lastScanned = entry.Id;
                if (target is not null && scanned % AuditProgressStep == 0 && CallProgress.WantsReport(cancellationToken))
                {
                    await CallProgress.ReportAsync(scanned, MaxAuditScan, $"Checked {scanned} audit log entries, {found.Count} match so far", cancellationToken);
                }

                // Discord can filter by target, but NetCord's audit log request has no such filter, so entries are checked here.
                if (target is null || entry.TargetId == target)
                {
                    found.Add(entry);
                }

                if (found.Count >= limit || (target is not null && scanned >= MaxAuditScan))
                {
                    break;
                }
            }

            return found;
        });

        if (entries.Count == 0)
        {
            return target is null
                ? "No audit log entries found."
                : $"No audit log entries about {target.Value.ToString(CultureInfo.InvariantCulture)} in the {scanned.ToString(CultureInfo.InvariantCulture)} newest entries checked.";
        }

        var text = ListText.Build("audit log entries", entries.Count, entries, AppendEntry);
        if (target is not null && entries.Count < limit)
        {
            return $"{text}\nChecked the {scanned.ToString(CultureInfo.InvariantCulture)} newest entries{(scanned >= MaxAuditScan ? "; older ones may match: pass before=" + lastScanned.ToString(CultureInfo.InvariantCulture) + " to go on" : string.Empty)}.";
        }

        return entries.Count >= limit ? $"{text}\nMore may follow: pass before={entries[^1].Id.ToString(CultureInfo.InvariantCulture)}." : text;
    }

    /// <summary>Every audit-log event by name, built once.</summary>
    private static readonly (string, AuditLogEvent?)[] s_actionNames = [.. Enum.GetValues<AuditLogEvent>().Select(e => (e.ToString(), (AuditLogEvent?)e))];

    /// <summary>Reads an optional audit-log action name (such as <c>block_message</c>) into the matching event.</summary>
    /// <param name="actionType">The action name, or null.</param>
    /// <returns>The event, or null when none was given.</returns>
    internal static AuditLogEvent? ParseAction(string? actionType)
    {
        if (string.IsNullOrWhiteSpace(actionType))
        {
            return null;
        }

        if (int.TryParse(actionType, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return (AuditLogEvent)number;
        }

        return ToolArguments.Choice(actionType, nameof(actionType), s_actionNames);
    }

    /// <summary>Adds one audit-log line: ID, time, who did it, what happened and to what.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="entry">The audit-log entry.</param>
    private static void AppendEntry(StringBuilder sb, RestAuditLogEntry entry)
    {
        sb.Append(CultureInfo.InvariantCulture, $"- {entry.Id} | {entry.CreatedAt:yyyy-MM-dd HH:mm}Z | ");
        if (entry.UserId is { } actor)
        {
            sb.Append(entry.Data.Users.TryGetValue(actor, out var user) ? user.Username : "user").Append(CultureInfo.InvariantCulture, $" ({actor})");
        }
        else
        {
            sb.Append("unknown");
        }

        sb.Append(" | ").Append(entry.ActionType);
        if (entry.TargetId is { } target)
        {
            sb.Append(CultureInfo.InvariantCulture, $" | target {target}");
        }

        if (entry.Options?.AutoModerationRuleName is { } rule)
        {
            sb.Append(" | rule ").Append(rule);
        }

        if (entry.Changes.Count > 0)
        {
            sb.Append(" | changed: ").AppendJoin(", ", entry.Changes.Keys);
        }

        if (!string.IsNullOrWhiteSpace(entry.Reason))
        {
            sb.Append(" | reason: ").Append(entry.Reason);
        }
    }

    // ---- auto moderation ----

    /// <summary>
    /// List the server's auto moderation rules, or show one rule (give ruleId) with its trigger, actions and exemptions
    /// </summary>
    /// <param name="guildId">Discord server ID (optional when a default server is configured)</param>
    /// <param name="ruleId">Show only this rule</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "get_automod_rules", Title = "Get auto moderation rules", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ManageGuild)]
    [Description("List the server's auto moderation rules, or show one rule (give ruleId) with its trigger, actions and exemptions")]
    public async Task<string> GetAutoModRules(
        [Description("Discord server ID (optional when a default server is configured)")] string? guildId = null,
        [Description("Show only this rule")] string? ruleId = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var one = SnowflakeParser.Optional(ruleId, nameof(ruleId));
        if (one is { } id)
        {
            var rule = await DiscordErrors.RunAsync(() => rest.GetAutoModerationRuleAsync(guild, id, cancellationToken: cancellationToken));
            return Describe(rule);
        }

        var rules = await DiscordErrors.RunAsync(() => rest.GetAutoModerationRulesAsync(guild, cancellationToken: cancellationToken));
        return rules.Count == 0 ? "No auto moderation rules found." : ListText.Build("auto moderation rules", rules.Count, rules, static (sb, r) => sb.Append("- ").Append(Describe(r)));
    }

    /// <summary>One rule as text: name, ID, trigger, enabled state, actions, exemptions.</summary>
    /// <param name="rule">The rule.</param>
    /// <returns>The text.</returns>
    private static string Describe(AutoModerationRule rule)
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"{rule.Name} (ID: {rule.Id}) | {rule.TriggerType} on {rule.EventType} | {(rule.Enabled ? "enabled" : "disabled")} | actions: ");
        for (var i = 0; i < rule.Actions.Count; i++)
        {
            var action = rule.Actions[i];
            sb.Append(i == 0 ? string.Empty : ", ").Append(action.Type);
            if (action.Metadata?.ChannelId is { } channel)
            {
                sb.Append(CultureInfo.InvariantCulture, $" to {channel}");
            }

            if (action.Metadata?.DurationSeconds is { } seconds)
            {
                sb.Append(CultureInfo.InvariantCulture, $" for {seconds}s");
            }
        }

        var meta = rule.TriggerMetadata;
        if (meta.KeywordFilter is { Count: > 0 } keywords)
        {
            sb.Append(CultureInfo.InvariantCulture, $" | keywords: {string.Join(", ", keywords.Take(10))}{(keywords.Count > 10 ? $" (+{keywords.Count - 10} more)" : string.Empty)}");
        }

        if (meta.RegexPatterns is { Count: > 0 } patterns)
        {
            sb.Append(CultureInfo.InvariantCulture, $" | regex: {patterns.Count} patterns");
        }

        if (meta.Presets is { Count: > 0 } presets)
        {
            sb.Append(" | presets: ").AppendJoin(", ", presets);
        }

        if (meta.AllowList is { Count: > 0 } allow)
        {
            sb.Append(CultureInfo.InvariantCulture, $" | allowed: {allow.Count}");
        }

        if (meta.MentionTotalLimit is { } limit)
        {
            sb.Append(CultureInfo.InvariantCulture, $" | mention limit: {limit}");
        }

        if (rule.ExemptRoles.Count > 0 || rule.ExemptChannels.Count > 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $" | exempt roles: {rule.ExemptRoles.Count}, channels: {rule.ExemptChannels.Count}");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Create an auto moderation rule (leave ruleId out; give name, triggerType and at least one action) or edit one (give ruleId and
    /// only what changes). triggerType: keyword (keywords and/or regexPatterns), spam, keyword_preset (presets: profanity,
    /// sexual_content, slurs), mention_spam (mentionLimit) or member_profile (keywords and/or regexPatterns, checked on names and
    /// profiles). Actions: blockMessage (with an optional blockMessageText shown to the author), alertChannelId, timeoutSeconds (up to 28
    /// days) or blockUserInteraction (member_profile). When you edit, any trigger field you give replaces the rule's whole trigger
    /// setting and any action field replaces all its actions. A rule's trigger type cannot be changed. Not idempotent when it creates
    /// </summary>
    /// <param name="ruleId">ID of the rule to edit. Leave out to create a rule</param>
    /// <param name="guildId">Discord server ID (optional when a default server is configured)</param>
    /// <param name="name">Rule name (required when creating)</param>
    /// <param name="triggerType">keyword, spam, keyword_preset, mention_spam or member_profile (required when creating)</param>
    /// <param name="eventType">message_send or member_update (default depends on the trigger: member_update for member_profile, otherwise message_send)</param>
    /// <param name="keywords">Words to match; use * as a wildcard at the start or end (up to 1000)</param>
    /// <param name="regexPatterns">Regular expressions to match (up to 10, Rust syntax)</param>
    /// <param name="allowList">Words that are allowed even if they match (up to 100)</param>
    /// <param name="presets">For keyword_preset: profanity, sexual_content and/or slurs</param>
    /// <param name="mentionLimit">For mention_spam: the most mentions allowed in one message (1-50)</param>
    /// <param name="mentionRaidProtection">For mention_spam: also react to mention raids</param>
    /// <param name="blockMessage">Action: block the message</param>
    /// <param name="blockMessageText">Text shown to the author of a blocked message (implies blockMessage)</param>
    /// <param name="alertChannelId">Action: post an alert in this channel</param>
    /// <param name="timeoutSeconds">Action: time the member out for this many seconds (1-2419200)</param>
    /// <param name="blockUserInteraction">Action for member_profile: block the member from interacting</param>
    /// <param name="enabled">Whether the rule is on (default true when creating)</param>
    /// <param name="exemptRoleIds">Comma-separated role IDs the rule ignores (up to 20; an empty string clears)</param>
    /// <param name="exemptChannelIds">Comma-separated channel IDs the rule ignores (up to 50; an empty string clears)</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "save_automod_rule", Title = "Create or edit auto moderation rule", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ManageGuild, Optional = Permissions.ModerateUsers, When = "Moderate Members is needed for a rule that times members out (timeoutSeconds)")]
    [Description("Create an auto moderation rule (leave ruleId out; give name, triggerType and at least one action) or edit one (give ruleId and only what changes). " +
        "triggerType: keyword (keywords and/or regexPatterns), spam, keyword_preset (presets: profanity, sexual_content, slurs), mention_spam (mentionLimit) or member_profile (keywords and/or regexPatterns, checked on names and profiles). " +
        "Actions: blockMessage (with an optional blockMessageText shown to the author), alertChannelId, timeoutSeconds (up to 28 days) or blockUserInteraction (member_profile). " +
        "When you edit, any trigger field you give replaces the rule's whole trigger setting and any action field replaces all its actions. A rule's trigger type cannot be changed. Not idempotent when it creates")]
    public async Task<string> SaveAutoModRule(
        [Description("ID of the rule to edit. Leave out to create a rule")] string? ruleId = null,
        [Description("Discord server ID (optional when a default server is configured)")] string? guildId = null,
        [Description("Rule name (required when creating)")] string? name = null,
        [Description("keyword, spam, keyword_preset, mention_spam or member_profile (required when creating)")] string? triggerType = null,
        [Description("message_send or member_update (default depends on the trigger: member_update for member_profile, otherwise message_send)")] string? eventType = null,
        [Description("Words to match; use * as a wildcard at the start or end (up to 1000)")] string[]? keywords = null,
        [Description("Regular expressions to match (up to 10, Rust syntax)")] string[]? regexPatterns = null,
        [Description("Words that are allowed even if they match (up to 100)")] string[]? allowList = null,
        [Description("For keyword_preset: profanity, sexual_content and/or slurs")] string[]? presets = null,
        [Description("For mention_spam: the most mentions allowed in one message (1-50)")] int? mentionLimit = null,
        [Description("For mention_spam: also react to mention raids")] bool? mentionRaidProtection = null,
        [Description("Action: block the message")] bool? blockMessage = null,
        [Description("Text shown to the author of a blocked message (implies blockMessage)")] string? blockMessageText = null,
        [Description("Action: post an alert in this channel")] string? alertChannelId = null,
        [Description("Action: time the member out for this many seconds (1-2419200)")] int? timeoutSeconds = null,
        [Description("Action for member_profile: block the member from interacting")] bool? blockUserInteraction = null,
        [Description("Whether the rule is on (default true when creating)")] bool? enabled = null,
        [Description("Comma-separated role IDs the rule ignores (up to 20; an empty string clears)")] string? exemptRoleIds = null,
        [Description("Comma-separated channel IDs the rule ignores (up to 50; an empty string clears)")] string? exemptChannelIds = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var editing = !string.IsNullOrWhiteSpace(ruleId);
        var trigger = triggerType is null ? (AutoModerationRuleTriggerType?)null : ToolArguments.Choice<AutoModerationRuleTriggerType?>(
            triggerType, nameof(triggerType),
            ("keyword", AutoModerationRuleTriggerType.Keyword),
            ("spam", AutoModerationRuleTriggerType.Spam),
            ("keyword_preset", AutoModerationRuleTriggerType.KeywordPreset),
            ("mention_spam", AutoModerationRuleTriggerType.MentionSpam),
            ("member_profile", AutoModerationRuleTriggerType.UserProfile));
        var evt = eventType is null ? (AutoModerationRuleEventType?)null : ToolArguments.Choice<AutoModerationRuleEventType?>(
            eventType, nameof(eventType),
            ("message_send", AutoModerationRuleEventType.MessageSend),
            ("member_update", AutoModerationRuleEventType.UserUpdate));
        var metadata = BuildTrigger(keywords, regexPatterns, allowList, presets, mentionLimit, mentionRaidProtection);
        var actions = BuildActions(blockMessage, blockMessageText, alertChannelId, timeoutSeconds, blockUserInteraction);
        var roles = exemptRoleIds is null ? null : ToolArguments.Ids(exemptRoleIds, nameof(exemptRoleIds));
        var channels = exemptChannelIds is null ? null : ToolArguments.Ids(exemptChannelIds, nameof(exemptChannelIds));
        if (roles is { Length: > 20 })
        {
            throw new McpException("exemptRoleIds can list at most 20 roles.");
        }

        if (channels is { Length: > 50 })
        {
            throw new McpException("exemptChannelIds can list at most 50 channels.");
        }

        if (name is not null)
        {
            ToolArguments.RequireText(name, nameof(name));
        }

        if (!editing)
        {
            ToolArguments.RequireText(name, nameof(name));
            if (trigger is not { } kind)
            {
                throw new McpException("triggerType is required when creating a rule: keyword, spam, keyword_preset, mention_spam or member_profile.");
            }

            RequireTriggerFields(kind, metadata);
            if (actions is not { Count: > 0 })
            {
                throw new McpException("A rule needs at least one action: blockMessage, alertChannelId, timeoutSeconds or blockUserInteraction.");
            }

            var created = await DiscordErrors.RunAsync(() => rest.CreateAutoModerationRuleAsync(
                guild,
                new AutoModerationRuleProperties(
                    name.Trim(),
                    evt ?? (kind == AutoModerationRuleTriggerType.UserProfile ? AutoModerationRuleEventType.UserUpdate : AutoModerationRuleEventType.MessageSend),
                    kind,
                    actions)
                {
                    TriggerMetadata = metadata,
                    Enabled = enabled ?? true,
                    ExemptRoles = roles is { Length: > 0 } ? roles : null,
                    ExemptChannels = channels is { Length: > 0 } ? channels : null,
                },
                ToolArguments.Reason(reason),
                cancellationToken));
            return $"Created auto moderation rule: {Describe(created)}";
        }

        if (trigger is not null)
        {
            throw new McpException("A rule's triggerType cannot be changed; delete the rule and create a new one.");
        }

        var id = SnowflakeParser.Require(ruleId, nameof(ruleId));
        if (name is null && evt is null && metadata is null && actions is null && enabled is null && roles is null && channels is null)
        {
            throw new McpException("Nothing to change: give a name, eventType, trigger fields, actions, enabled or exemptions.");
        }

        var updated = await DiscordErrors.RunAsync(() => rest.ModifyAutoModerationRuleAsync(
            guild,
            id,
            options =>
            {
                options.Name = name?.Trim();
                options.EventType = evt;
                options.TriggerMetadata = metadata;
                options.Actions = actions;
                options.Enabled = enabled;
                options.ExemptRoles = roles;
                options.ExemptChannels = channels;
            },
            ToolArguments.Reason(reason),
            cancellationToken));
        return $"Updated auto moderation rule: {Describe(updated)}";
    }

    /// <summary>Builds the trigger settings from the tool's parameters, or null when none were given.</summary>
    /// <param name="keywords">Words to match.</param>
    /// <param name="regexPatterns">Regular expressions to match.</param>
    /// <param name="allowList">Words that are never matched.</param>
    /// <param name="presets">Built-in word lists to use.</param>
    /// <param name="mentionLimit">How many mentions in one message trigger the rule.</param>
    /// <param name="raidProtection">Whether mention-raid protection is on.</param>
    /// <returns>The trigger settings, or null.</returns>
    private static AutoModerationRuleTriggerMetadataProperties? BuildTrigger(
        string[]? keywords, string[]? regexPatterns, string[]? allowList, string[]? presets, int? mentionLimit, bool? raidProtection)
    {
        if (keywords is null && regexPatterns is null && allowList is null && presets is null && mentionLimit is null && raidProtection is null)
        {
            return null;
        }

        if (keywords is { Length: > 1000 })
        {
            throw new McpException("keywords can list at most 1000 words.");
        }

        if (regexPatterns is { Length: > 10 })
        {
            throw new McpException("regexPatterns can list at most 10 patterns.");
        }

        if (allowList is { Length: > 1000 })
        {
            throw new McpException("allowList can list at most 1000 words.");
        }

        return new AutoModerationRuleTriggerMetadataProperties
        {
            KeywordFilter = keywords,
            RegexPatterns = regexPatterns,
            AllowList = allowList,
            Presets = presets?.Select(p => ToolArguments.Choice(
                p, nameof(presets),
                ("profanity", AutoModerationRuleKeywordPresetType.Profanity),
                ("sexual_content", AutoModerationRuleKeywordPresetType.SexualContent),
                ("slurs", AutoModerationRuleKeywordPresetType.Slurs))).ToArray(),
            MentionTotalLimit = ToolArguments.OptionalRange(mentionLimit, 1, 50, nameof(mentionLimit)),
            MentionRaidProtectionEnabled = raidProtection ?? false,
        };
    }

    /// <summary>Refuses a trigger type that lacks the settings it needs, naming the missing ones.</summary>
    /// <param name="kind">The trigger type.</param>
    /// <param name="meta">The trigger settings built from the parameters, or null.</param>
    private static void RequireTriggerFields(AutoModerationRuleTriggerType kind, AutoModerationRuleTriggerMetadataProperties? meta)
    {
        var missing = kind switch
        {
            AutoModerationRuleTriggerType.Keyword or AutoModerationRuleTriggerType.UserProfile
                when meta is null || !(meta.KeywordFilter?.Any() == true || meta.RegexPatterns?.Any() == true) => "keywords or regexPatterns",
            AutoModerationRuleTriggerType.KeywordPreset when meta?.Presets?.Any() != true => "presets",
            AutoModerationRuleTriggerType.MentionSpam when meta?.MentionTotalLimit is null => "mentionLimit",
            _ => null,
        };
        if (missing is not null)
        {
            throw new McpException($"A {kind} rule needs {missing}.");
        }
    }

    /// <summary>Builds the rule's actions from the tool's parameters, or null when none were given.</summary>
    /// <param name="block">Whether to block the message.</param>
    /// <param name="blockText">The explanation shown to the person whose message was blocked.</param>
    /// <param name="alertChannel">ID of the channel to send an alert to.</param>
    /// <param name="timeoutSeconds">How long to time the member out for.</param>
    /// <param name="blockInteraction">Whether to block the member's interactions (for profile rules).</param>
    /// <returns>The actions, or null.</returns>
    private static List<AutoModerationActionProperties>? BuildActions(bool? block, string? blockText, string? alertChannel, int? timeoutSeconds, bool? blockInteraction)
    {
        if (block is null && blockText is null && alertChannel is null && timeoutSeconds is null && blockInteraction is null)
        {
            return null;
        }

        var actions = new List<AutoModerationActionProperties>(4);
        if (block != false && (block == true || blockText is not null))
        {
            if (blockText is { Length: > 150 })
            {
                throw new McpException("blockMessageText can be at most 150 characters.");
            }

            actions.Add(new AutoModerationActionProperties(AutoModerationActionType.BlockMessage)
            {
                Metadata = blockText is null ? null : new AutoModerationActionMetadataProperties { CustomMessage = blockText },
            });
        }

        if (!string.IsNullOrWhiteSpace(alertChannel))
        {
            actions.Add(new AutoModerationActionProperties(AutoModerationActionType.SendAlertMessage)
            {
                Metadata = new AutoModerationActionMetadataProperties { ChannelId = SnowflakeParser.Require(alertChannel, nameof(alertChannel)) },
            });
        }

        if (timeoutSeconds is { } seconds)
        {
            ToolArguments.Range(seconds, 1, MaxTimeoutSeconds, nameof(timeoutSeconds));
            actions.Add(new AutoModerationActionProperties(AutoModerationActionType.Timeout)
            {
                Metadata = new AutoModerationActionMetadataProperties { DurationSeconds = seconds },
            });
        }

        if (blockInteraction == true)
        {
            actions.Add(new AutoModerationActionProperties(AutoModerationActionType.BlockUserInteraction));
        }

        return actions;
    }

    /// <summary>
    /// Permanently delete an auto moderation rule. To pause a rule instead, use save_automod_rule with enabled false
    /// </summary>
    /// <param name="ruleId">ID of the rule to delete</param>
    /// <param name="guildId">Discord server ID (optional when a default server is configured)</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "delete_automod_rule", Title = "Delete auto moderation rule", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ManageGuild)]
    [Description("Permanently delete an auto moderation rule. To pause a rule instead, use save_automod_rule with enabled false")]
    public async Task<string> DeleteAutoModRule(
        [Description("ID of the rule to delete")] string ruleId,
        [Description("Discord server ID (optional when a default server is configured)")] string? guildId = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var id = SnowflakeParser.Require(ruleId, nameof(ruleId));
        var rule = await DiscordErrors.RunAsync(async () =>
        {
            var found = await rest.GetAutoModerationRuleAsync(guild, id, cancellationToken: cancellationToken);
            await rest.DeleteAutoModerationRuleAsync(guild, id, ToolArguments.Reason(reason), cancellationToken);
            return found;
        });

        return $"Deleted auto moderation rule **{rule.Name}** (ID: {rule.Id.ToString(CultureInfo.InvariantCulture)}).";
    }
}
