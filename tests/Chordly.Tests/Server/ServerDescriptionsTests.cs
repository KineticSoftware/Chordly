using System.Text;
using Chordly.Server;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Server;

/// <summary>The text of get_server and prune_members.</summary>
public class ServerDescriptionsTests
{
    [Fact]
    public async Task The_overview_counts_each_type_of_channel_in_its_own_line()
    {
        // Types: 0 text, 2 voice, 4 category, 5 announcement, 13 stage (F-002).
        var channels = string.Join(',', new[] { 0, 0, 2, 4, 5, 13 }.Select((type, i) => FakeDiscordHandler.ChannelJson((ulong)(i + 1), type, GuildId, "c" + i)));
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}", $$"""
                {"id":"{{GuildId}}","name":"Den","owner_id":"5","afk_timeout":300,"verification_level":0,"default_message_notifications":0,"explicit_content_filter":0,
                 "roles":[],"emojis":[],"features":[],"mfa_level":0,"system_channel_flags":0,"premium_tier":0,"preferred_locale":"en-US","nsfw_level":0,
                 "premium_progress_bar_enabled":false,"stickers":[],"description":""}
                """)
            .On(HttpMethod.Get, $"/guilds/{GuildId}/channels", $"[{channels}]")
            .On(HttpMethod.Get, "/users/5", """{"id":"5","username":"owner","discriminator":"0","avatar":null}""");
        var rest = discord.CreateClient();
        var cancellation = TestContext.Current.CancellationToken;
        var guild = await rest.GetGuildAsync(GuildId, cancellationToken: cancellation);
        var sb = new StringBuilder();

        ServerDescriptions.AppendOverview(
            sb, guild, await ChannelCounts.GetAsync(rest, new(GuildId), cancellation), await rest.GetUserAsync(5, cancellationToken: cancellation));

        var text = sb.ToString().ReplaceLineEndings("\n");
        Assert.Contains("Owner: owner", text, StringComparison.Ordinal);
        Assert.Contains(" - Text: 2\n - Announcement: 1\n - Forum: 0\n - Media: 0\n - Voice: 1\n - Stage: 1\n - Categories: 1\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Description:", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Prune_texts_mention_roles_only_when_some_were_given()
    {
        Assert.Equal(
            "Dry run: 2 members inactive for 7 days or more would be removed. Nothing was removed. Call again with dryRun false to remove them.",
            ServerDescriptions.PruneDryRun(2, 7, 0));
        Assert.Equal("Removed 0 members inactive for 7 days or more (including members with only 3 given role(s)).", ServerDescriptions.Pruned(null, 7, 3));
        Assert.Equal(" - 4 members inactive for 7 days or more and without roles would be removed by prune_members", ServerDescriptions.PruneEstimate(4, 7, []));
    }

    [Fact]
    public void A_server_without_a_new_member_welcome_says_so()
        => Assert.Equal(" - not set up", ServerDescriptions.NewMemberWelcome(null));
}
