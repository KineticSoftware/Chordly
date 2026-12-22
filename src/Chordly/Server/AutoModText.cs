using System.Globalization;
using System.Text;
using Chordly.Common;
using NetCord;

namespace Chordly.Server;

/// <summary>Auto moderation rules as text.</summary>
internal static class AutoModText
{
    private const int MaxKeywordsShown = 10;

    /// <summary>The server's rules, one line each.</summary>
    /// <param name="rules">The rules.</param>
    /// <returns>The text.</returns>
    public static string List(IReadOnlyList<AutoModerationRule> rules)
        => rules.Count == 0
            ? "No auto moderation rules found."
            : ListText.Build("auto moderation rules", rules.Count, rules, static (sb, rule) => Append(sb.Append("- "), rule));

    /// <summary>One rule as text: name, ID, trigger, enabled state, actions, exemptions.</summary>
    /// <param name="rule">The rule.</param>
    /// <returns>The text.</returns>
    public static string Describe(AutoModerationRule rule)
    {
        var sb = StringBuilders.Rent();
        Append(sb, rule);
        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>Adds one rule's text to a builder.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="rule">The rule.</param>
    private static void Append(StringBuilder sb, AutoModerationRule rule)
    {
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
            sb.Append(" | keywords: ");
            for (var i = 0; i < keywords.Count && i < MaxKeywordsShown; i++)
            {
                sb.Append(i == 0 ? string.Empty : ", ").Append(keywords[i]);
            }

            if (keywords.Count > MaxKeywordsShown)
            {
                sb.Append(CultureInfo.InvariantCulture, $" (+{keywords.Count - MaxKeywordsShown} more)");
            }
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
    }
}
