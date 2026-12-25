using System.ComponentModel;
using System.Globalization;
using Chordly.Access;
using Chordly.Common;
using Chordly.Server;
using ModelContextProtocol.Server;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Server;

/// <summary>The audit log and the server's auto moderation rules.</summary>
[McpServerToolType]
[ToolGroup("Server")]
public sealed class AutoModTools(RestClient rest, GuildResolver guilds)
{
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
        ToolArguments.Range(limit, 1, AuditLogReader.MaxEntries, nameof(limit));
        var target = SnowflakeParser.Optional(targetId, nameof(targetId));
        var user = UserId.Optional(userId, nameof(userId));
        var cursor = SnowflakeParser.Optional(before, nameof(before));
        var action = AuditLogReader.ParseAction(actionType);

        var request = AuditLogReader.Request(user, action, cursor, target, limit);
        var (entries, scanned, lastScanned) = await DiscordErrors.RunAsync(() => AuditLogReader.ScanAsync(rest, guild, request, target, limit, cancellationToken));
        return AuditLogText.Result(entries, target, limit, scanned, lastScanned);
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
            var rule = await DiscordErrors.RunAsync(() => rest.GetAutoModerationRuleAsync(guild.Value, id, cancellationToken: cancellationToken));
            return AutoModText.Describe(rule);
        }

        var rules = await DiscordErrors.RunAsync(() => rest.GetAutoModerationRulesAsync(guild.Value, cancellationToken: cancellationToken));
        return AutoModText.List(rules);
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
    /// <param name="keywords">Words to match; use * as a wildcard at the start or end (up to 1000, 60 characters each)</param>
    /// <param name="regexPatterns">Regular expressions to match (up to 10, Rust syntax, 260 characters each)</param>
    /// <param name="allowList">Words that are allowed even if they match (keyword, member_profile and keyword_preset rules; up to 100, or 1000 for keyword_preset; 60 characters each)</param>
    /// <param name="presets">For keyword_preset: profanity, sexual_content and/or slurs</param>
    /// <param name="mentionLimit">For mention_spam: the most mentions allowed in one message (1-50)</param>
    /// <param name="mentionRaidProtection">For mention_spam: also react to mention raids</param>
    /// <param name="blockMessage">Action: block the message</param>
    /// <param name="blockMessageText">Text shown to the author of a blocked message (implies blockMessage)</param>
    /// <param name="alertChannelId">Action: post an alert in this channel</param>
    /// <param name="timeoutSeconds">Action: time the member out for this many seconds (1-2419200; keyword and mention_spam rules only)</param>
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
        "triggerType: keyword (keywords and/or regexPatterns), spam, keyword_preset (presets: profanity, sexual_content, slurs), mention_spam (mentionLimit) or member_profile (keywords and/or regexPatterns, checked on names and profiles). A setting that does not belong to the rule's type is refused. " +
        "Actions: blockMessage (with an optional blockMessageText shown to the author), alertChannelId, timeoutSeconds (up to 28 days, keyword and mention_spam rules only) or blockUserInteraction (member_profile). " +
        "When you edit, any trigger field you give replaces the rule's whole trigger setting and any action field replaces all its actions. A rule's trigger type cannot be changed. Not idempotent when it creates")]
    public async Task<string> SaveAutoModRule(
        [Description("ID of the rule to edit. Leave out to create a rule")] string? ruleId = null,
        [Description("Discord server ID (optional when a default server is configured)")] string? guildId = null,
        [Description("Rule name (required when creating)")] string? name = null,
        [Description("keyword, spam, keyword_preset, mention_spam or member_profile (required when creating)")] string? triggerType = null,
        [Description("message_send or member_update (default depends on the trigger: member_update for member_profile, otherwise message_send)")] string? eventType = null,
        [Description("Words to match; use * as a wildcard at the start or end (up to 1000, 60 characters each)")] string[]? keywords = null,
        [Description("Regular expressions to match (up to 10, Rust syntax, 260 characters each)")] string[]? regexPatterns = null,
        [Description("Words that are allowed even if they match (keyword, member_profile and keyword_preset rules; up to 100, or 1000 for keyword_preset; 60 characters each)")] string[]? allowList = null,
        [Description("For keyword_preset: profanity, sexual_content and/or slurs")] string[]? presets = null,
        [Description("For mention_spam: the most mentions allowed in one message (1-50)")] int? mentionLimit = null,
        [Description("For mention_spam: also react to mention raids")] bool? mentionRaidProtection = null,
        [Description("Action: block the message")] bool? blockMessage = null,
        [Description("Text shown to the author of a blocked message (implies blockMessage)")] string? blockMessageText = null,
        [Description("Action: post an alert in this channel")] string? alertChannelId = null,
        [Description("Action: time the member out for this many seconds (1-2419200; keyword and mention_spam rules only)")] int? timeoutSeconds = null,
        [Description("Action for member_profile: block the member from interacting")] bool? blockUserInteraction = null,
        [Description("Whether the rule is on (default true when creating)")] bool? enabled = null,
        [Description("Comma-separated role IDs the rule ignores (up to 20; an empty string clears)")] string? exemptRoleIds = null,
        [Description("Comma-separated channel IDs the rule ignores (up to 50; an empty string clears)")] string? exemptChannelIds = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var editing = !string.IsNullOrWhiteSpace(ruleId);
        var rule = AutoModRuleRequest.Read(
            name, triggerType, eventType, keywords, regexPatterns, allowList, presets, mentionLimit, mentionRaidProtection, blockMessage, blockMessageText,
            alertChannelId, timeoutSeconds, blockUserInteraction, enabled, exemptRoleIds, exemptChannelIds);

        if (!editing)
        {
            var properties = rule.ToNewRule();
            var created = await DiscordErrors.RunAsync(() => rest.CreateAutoModerationRuleAsync(guild.Value, properties, ToolArguments.Reason(reason), cancellationToken));
            return $"Created auto moderation rule: {AutoModText.Describe(created)}";
        }

        rule.RequireNoTrigger();
        var id = SnowflakeParser.Require(ruleId, nameof(ruleId));
        rule.RequireChange();
        if (rule.DependsOnTriggerType)
        {
            var current = await DiscordErrors.RunAsync(() => rest.GetAutoModerationRuleAsync(guild.Value, id, cancellationToken: cancellationToken));
            rule.RequireFits(current.TriggerType);
        }

        var updated = await DiscordErrors.RunAsync(() => rest.ModifyAutoModerationRuleAsync(guild.Value, id, rule.ApplyTo, ToolArguments.Reason(reason), cancellationToken));
        return $"Updated auto moderation rule: {AutoModText.Describe(updated)}";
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
            var found = await rest.GetAutoModerationRuleAsync(guild.Value, id, cancellationToken: cancellationToken);
            await rest.DeleteAutoModerationRuleAsync(guild.Value, id, ToolArguments.Reason(reason), cancellationToken);
            return found;
        });

        return $"Deleted auto moderation rule **{rule.Name}** (ID: {rule.Id.ToString(CultureInfo.InvariantCulture)}).";
    }
}
