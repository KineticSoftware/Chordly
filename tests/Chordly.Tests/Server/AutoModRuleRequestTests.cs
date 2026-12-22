using Chordly.Server;
using ModelContextProtocol;
using NetCord;
using NetCord.Rest;

namespace Chordly.Tests.Server;

/// <summary>The arguments of save_automod_rule, checked and turned into Discord's types.</summary>
public class AutoModRuleRequestTests
{
    private static AutoModRuleRequest Read(
        string? name = null, string? triggerType = null, string? eventType = null, string[]? keywords = null, bool? blockMessage = null,
        bool? enabled = null, string? exemptRoleIds = null, string? exemptChannelIds = null)
        => AutoModRuleRequest.Read(
            name, triggerType, eventType, keywords, null, null, null, null, null, blockMessage, null, null, null, null, enabled, exemptRoleIds, exemptChannelIds);

    [Theory]
    [InlineData("member_profile", null, AutoModerationRuleEventType.UserUpdate)]
    [InlineData("keyword", null, AutoModerationRuleEventType.MessageSend)]
    [InlineData("keyword", "member_update", AutoModerationRuleEventType.UserUpdate)]
    public void A_new_rule_takes_its_event_from_the_trigger_unless_one_is_given(string trigger, string? eventType, AutoModerationRuleEventType expected)
        => Assert.Equal(expected, Read(name: "r", triggerType: trigger, eventType: eventType, keywords: ["x"], blockMessage: true).ToNewRule().EventType);

    [Fact]
    public void A_new_rule_is_on_has_a_trimmed_name_and_leaves_empty_exemptions_out()
    {
        var rule = Read(name: " r ", triggerType: "spam", blockMessage: true, exemptRoleIds: "", exemptChannelIds: "").ToNewRule();

        Assert.Equal("r", rule.Name);
        Assert.True(rule.Enabled);
        Assert.Null(rule.ExemptRoles);
        Assert.Null(rule.ExemptChannels);
    }

    [Fact]
    public void An_edit_accepts_a_change_to_exemptions_alone_and_refuses_no_change()
    {
        Read(exemptRoleIds: "").RequireChange();

        Assert.Throws<McpException>(() => Read().RequireChange());
    }

    [Fact]
    public void An_edit_refuses_a_trigger_type()
    {
        Read(enabled: true).RequireNoTrigger();

        Assert.Throws<McpException>(() => Read(triggerType: "spam").RequireNoTrigger());
    }

    [Fact]
    public void An_edit_copies_what_was_given_and_leaves_the_rest_unset()
    {
        var options = (AutoModerationRuleOptions)Activator.CreateInstance(typeof(AutoModerationRuleOptions), nonPublic: true)!;

        Read(name: " r ", exemptChannelIds: "555000000000000001").ApplyTo(options);

        Assert.Equal("r", options.Name);
        Assert.Equal([555000000000000001UL], options.ExemptChannels!);
        Assert.Null(options.Enabled);
        Assert.Null(options.Actions);
        Assert.Null(options.TriggerMetadata);
        Assert.Null(options.ExemptRoles);
    }
}
