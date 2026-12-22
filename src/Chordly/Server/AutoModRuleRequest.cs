using Chordly.Common;
using ModelContextProtocol;
using NetCord;
using NetCord.Rest;

namespace Chordly.Server;

/// <summary>
/// What <c>save_automod_rule</c> was given, checked and turned into Discord's types: for a new rule, or for the fields of an
/// existing one. A null part was left out of the call.
/// </summary>
/// <param name="Name">The rule's name as given.</param>
/// <param name="Trigger">The trigger type.</param>
/// <param name="Event">The event the rule checks.</param>
/// <param name="Metadata">The trigger settings.</param>
/// <param name="MentionRaidProtection">Mention-raid protection as given, since <paramref name="Metadata"/> cannot tell false from left out.</param>
/// <param name="Actions">The actions.</param>
/// <param name="Enabled">Whether the rule is on.</param>
/// <param name="ExemptRoles">Roles the rule ignores; empty clears them.</param>
/// <param name="ExemptChannels">Channels the rule ignores; empty clears them.</param>
internal sealed record AutoModRuleRequest(
    string? Name,
    AutoModerationRuleTriggerType? Trigger,
    AutoModerationRuleEventType? Event,
    AutoModerationRuleTriggerMetadataProperties? Metadata,
    bool? MentionRaidProtection,
    List<AutoModerationActionProperties>? Actions,
    bool? Enabled,
    ulong[]? ExemptRoles,
    ulong[]? ExemptChannels)
{
    private const int MaxTimeoutSeconds = 2_419_200;

    private const int MaxWordLength = 60;
    private const int MaxPatternLength = 260;

    // Discord's limits on the allow list: keyword presets take more words than the other trigger types do.
    private const int MaxAllowedWords = 100;
    private const int MaxAllowedPresetWords = 1000;
    private const string AllowListTooLong = "allowList can list at most 100 words for keyword and member_profile rules, and 1000 for keyword_preset rules.";

    /// <summary>Checks the arguments of <c>save_automod_rule</c> that mean the same for a new rule and an edit.</summary>
    /// <param name="name">The rule's name.</param>
    /// <param name="triggerType">The trigger type's word.</param>
    /// <param name="eventType">The event's word.</param>
    /// <param name="keywords">Words to match.</param>
    /// <param name="regexPatterns">Regular expressions to match.</param>
    /// <param name="allowList">Words that are never matched.</param>
    /// <param name="presets">Built-in word lists to use.</param>
    /// <param name="mentionLimit">How many mentions in one message trigger the rule.</param>
    /// <param name="mentionRaidProtection">Whether mention-raid protection is on.</param>
    /// <param name="blockMessage">Whether to block the message.</param>
    /// <param name="blockMessageText">The explanation shown to the person whose message was blocked.</param>
    /// <param name="alertChannelId">ID of the channel to send an alert to.</param>
    /// <param name="timeoutSeconds">How long to time the member out for.</param>
    /// <param name="blockUserInteraction">Whether to block the member's interactions.</param>
    /// <param name="enabled">Whether the rule is on.</param>
    /// <param name="exemptRoleIds">Comma-separated role IDs the rule ignores.</param>
    /// <param name="exemptChannelIds">Comma-separated channel IDs the rule ignores.</param>
    /// <returns>The checked values.</returns>
    public static AutoModRuleRequest Read(
        string? name, string? triggerType, string? eventType, string[]? keywords, string[]? regexPatterns, string[]? allowList, string[]? presets,
        int? mentionLimit, bool? mentionRaidProtection, bool? blockMessage, string? blockMessageText, string? alertChannelId, int? timeoutSeconds,
        bool? blockUserInteraction, bool? enabled, string? exemptRoleIds, string? exemptChannelIds)
    {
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

        return new AutoModRuleRequest(name, trigger, evt, metadata, mentionRaidProtection, actions, enabled, roles, channels);
    }

    /// <summary>
    /// The new rule, refusing one without a name, a trigger type, what its trigger needs or an action, or with something its
    /// trigger type does not allow.
    /// </summary>
    /// <returns>The rule to create.</returns>
    public AutoModerationRuleProperties ToNewRule()
    {
        var name = ToolArguments.RequireText(Name, "name");
        if (Trigger is not { } kind)
        {
            throw new McpException("triggerType is required when creating a rule: keyword, spam, keyword_preset, mention_spam or member_profile.");
        }

        RequireTriggerFields(kind, Metadata);
        if (Actions is not { Count: > 0 })
        {
            throw new McpException("A rule needs at least one action: blockMessage, alertChannelId, timeoutSeconds or blockUserInteraction.");
        }

        RequireFits(kind);

        return new AutoModerationRuleProperties(
            name.Trim(),
            Event ?? (kind == AutoModerationRuleTriggerType.UserProfile ? AutoModerationRuleEventType.UserUpdate : AutoModerationRuleEventType.MessageSend),
            kind,
            Actions)
        {
            TriggerMetadata = Metadata,
            Enabled = Enabled ?? true,
            ExemptRoles = ExemptRoles is { Length: > 0 } ? ExemptRoles : null,
            ExemptChannels = ExemptChannels is { Length: > 0 } ? ExemptChannels : null,
        };
    }

    /// <summary>Refuses a trigger type on an edit: Discord cannot change a rule's trigger type.</summary>
    public void RequireNoTrigger()
    {
        if (Trigger is not null)
        {
            throw new McpException("A rule's triggerType cannot be changed; delete the rule and create a new one.");
        }
    }

    /// <summary>Refuses an edit that changes nothing, or whose action fields leave no action to replace the rule's actions with.</summary>
    public void RequireChange()
    {
        if (Name is null && Event is null && Metadata is null && Actions is null && Enabled is null && ExemptRoles is null && ExemptChannels is null)
        {
            throw new McpException("Nothing to change: give a name, eventType, trigger fields, actions, enabled or exemptions.");
        }

        if (Actions is { Count: 0 })
        {
            throw new McpException(
                "These action fields would leave the rule with no action, because they replace all of its actions. " +
                "Give blockMessage true, alertChannelId, timeoutSeconds or blockUserInteraction true, or leave the action fields out.");
        }
    }

    /// <summary>Whether something given is only allowed on some trigger types, so an edit has to read the rule to check it.</summary>
    public bool DependsOnTriggerType => Metadata is not null || TimesMembersOut;

    /// <summary>Whether one of the actions given is a timeout.</summary>
    private bool TimesMembersOut => Actions?.Exists(static a => a.Type == AutoModerationActionType.Timeout) == true;

    /// <summary>Refuses what a rule of this trigger type cannot have.</summary>
    /// <param name="kind">The trigger type of the new rule, or of the rule being edited.</param>
    public void RequireFits(AutoModerationRuleTriggerType kind)
    {
        var matchesText = kind is AutoModerationRuleTriggerType.Keyword or AutoModerationRuleTriggerType.UserProfile;
        if (Metadata is { } settings)
        {
            var preset = kind == AutoModerationRuleTriggerType.KeywordPreset;
            var mention = kind == AutoModerationRuleTriggerType.MentionSpam;
            RequireSetting(kind, settings.KeywordFilter is not null, matchesText, "keywords", "keyword and member_profile");
            RequireSetting(kind, settings.RegexPatterns is not null, matchesText, "regexPatterns", "keyword and member_profile");
            RequireSetting(kind, settings.AllowList is not null, matchesText || preset, "allowList", "keyword, member_profile and keyword_preset");
            RequireSetting(kind, settings.Presets is not null, preset, "presets", "keyword_preset");
            RequireSetting(kind, settings.MentionTotalLimit is not null, mention, "mentionLimit", "mention_spam");
            RequireSetting(kind, MentionRaidProtection is not null, mention, "mentionRaidProtection", "mention_spam");
        }

        if (matchesText && Metadata?.AllowList?.Count() > MaxAllowedWords)
        {
            throw new McpException(AllowListTooLong);
        }

        if (kind is not (AutoModerationRuleTriggerType.Keyword or AutoModerationRuleTriggerType.MentionSpam) && TimesMembersOut)
        {
            throw new McpException($"A {Word(kind)} rule cannot time members out: timeoutSeconds is only for keyword and mention_spam rules.");
        }
    }

    /// <summary>Refuses a trigger setting that was given for a trigger type that does not take it.</summary>
    /// <param name="kind">The rule's trigger type.</param>
    /// <param name="given">Whether the setting was given.</param>
    /// <param name="taken">Whether that trigger type takes it.</param>
    /// <param name="parameter">The tool parameter name for the error message.</param>
    /// <param name="types">The trigger types that take it, for the error message.</param>
    private static void RequireSetting(AutoModerationRuleTriggerType kind, bool given, bool taken, string parameter, string types)
    {
        if (given && !taken)
        {
            throw new McpException($"A {Word(kind)} rule cannot take {parameter}: {parameter} is only for {types} rules.");
        }
    }

    /// <summary>Copies the given fields into Discord's edit options.</summary>
    /// <param name="options">The options to fill.</param>
    public void ApplyTo(AutoModerationRuleOptions options)
    {
        options.Name = Name?.Trim();
        options.EventType = Event;
        options.TriggerMetadata = Metadata;
        options.Actions = Actions;
        options.Enabled = Enabled;
        options.ExemptRoles = ExemptRoles;
        options.ExemptChannels = ExemptChannels;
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

        // The limit every trigger type has; RequireFits checks the smaller one once the type is known.
        if (allowList is { Length: > MaxAllowedPresetWords })
        {
            throw new McpException(AllowListTooLong);
        }

        RequireLengths(keywords, MaxWordLength, "word", nameof(keywords));
        RequireLengths(regexPatterns, MaxPatternLength, "pattern", nameof(regexPatterns));
        RequireLengths(allowList, MaxWordLength, "word", nameof(allowList));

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

    /// <summary>The word the tool takes for a trigger type, so that errors name types the way callers give them.</summary>
    /// <param name="kind">The trigger type.</param>
    /// <returns>The word, or Discord's number for a type this tool does not know.</returns>
    private static string Word(AutoModerationRuleTriggerType kind) => kind switch
    {
        AutoModerationRuleTriggerType.Keyword => "keyword",
        AutoModerationRuleTriggerType.Spam => "spam",
        AutoModerationRuleTriggerType.KeywordPreset => "keyword_preset",
        AutoModerationRuleTriggerType.MentionSpam => "mention_spam",
        AutoModerationRuleTriggerType.UserProfile => "member_profile",
        _ => kind.ToString(),
    };

    /// <summary>Refuses an entry longer than Discord takes, counting characters as code points so an emoji counts once.</summary>
    /// <param name="entries">The entries, or null.</param>
    /// <param name="max">The most characters one may have.</param>
    /// <param name="what">What one entry is, for the error message.</param>
    /// <param name="parameter">The tool parameter name for the error message.</param>
    private static void RequireLengths(string[]? entries, int max, string what, string parameter)
    {
        for (var i = 0; i < entries?.Length; i++)
        {
            // The number of UTF-16 units is never below the number of characters, so most entries need no counting.
            var entry = entries[i];
            if (entry?.Length <= max)
            {
                continue;
            }

            var characters = 0;
            foreach (var _ in entry.AsSpan().EnumerateRunes())
            {
                characters++;
            }

            if (characters > max)
            {
                throw new McpException($"Each {what} in {parameter} can be at most {max} characters.");
            }
        }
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
            throw new McpException($"A {Word(kind)} rule needs {missing}.");
        }
    }

    /// <summary>Builds the rule's actions from the tool's parameters, or null when none were given.</summary>
    /// <param name="block">Whether to block the message.</param>
    /// <param name="blockText">The explanation shown to the person whose message was blocked.</param>
    /// <param name="alertChannelId">ID of the channel to send an alert to.</param>
    /// <param name="timeoutSeconds">How long to time the member out for.</param>
    /// <param name="blockInteraction">Whether to block the member's interactions (for profile rules).</param>
    /// <returns>The actions, or null.</returns>
    private static List<AutoModerationActionProperties>? BuildActions(bool? block, string? blockText, string? alertChannelId, int? timeoutSeconds, bool? blockInteraction)
    {
        if (block is null && blockText is null && alertChannelId is null && timeoutSeconds is null && blockInteraction is null)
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

        if (!string.IsNullOrWhiteSpace(alertChannelId))
        {
            actions.Add(new AutoModerationActionProperties(AutoModerationActionType.SendAlertMessage)
            {
                Metadata = new AutoModerationActionMetadataProperties { ChannelId = SnowflakeParser.Require(alertChannelId, nameof(alertChannelId)) },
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
}
