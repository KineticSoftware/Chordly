using Chordly.Server;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Server;

/// <summary>Auto moderation rules as text.</summary>
public class AutoModTextTests
{
    [Fact]
    public void No_rules_says_so()
        => Assert.Equal("No auto moderation rules found.", AutoModText.List([]));

    [Fact]
    public async Task Ten_keywords_are_all_shown_without_a_count_of_more()
    {
        var keywords = string.Join(',', Enumerable.Range(1, 10).Select(i => $"\"w{i}\""));
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/auto-moderation/rules/3", $$$"""
            {"id":"3","guild_id":"{{{GuildId}}}","name":"Words","creator_id":"5","event_type":1,"trigger_type":1,
             "trigger_metadata":{"keyword_filter":[{{{keywords}}}],"regex_patterns":[],"presets":[],"allow_list":[],"mention_total_limit":null},
             "actions":[],"enabled":true,"exempt_roles":[],"exempt_channels":[]}
            """);
        var rule = await discord.CreateClient().GetAutoModerationRuleAsync(GuildId, 3, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            "Words (ID: 3) | Keyword on MessageSend | enabled | actions:  | keywords: w1, w2, w3, w4, w5, w6, w7, w8, w9, w10",
            AutoModText.Describe(rule));
    }
}
