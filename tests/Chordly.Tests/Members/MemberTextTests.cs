using System.Text;
using Chordly.Members;
using Chordly.Tests.Support;
using NetCord;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Members;

/// <summary>How members, accounts and voice states are written.</summary>
public class MemberTextTests
{
    private const ulong UserId = 222222222222222222;

    private static async Task<GuildUser> MemberAsync(string json)
        => await new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/members/{UserId}", json).CreateClient()
            .GetGuildUserAsync(GuildId, UserId, cancellationToken: TestContext.Current.CancellationToken);

    private static string Text(Action<StringBuilder> write)
    {
        var sb = new StringBuilder();
        write(sb);
        return sb.ToString();
    }

    [Fact]
    public async Task A_member_is_described_with_the_date_they_joined_and_every_role()
    {
        var member = await MemberAsync(FakeDiscordHandler.MemberJson(UserId, "dana", nick: "Dee", roles: "\"1\",\"2\""));

        var text = Text(sb => MemberText.Describe(sb, member));

        Assert.Contains("Effective name: Dee\n", text, StringComparison.Ordinal);
        Assert.Contains("Joined: 2026-01-01\nTimed out until: no\n", text, StringComparison.Ordinal);
        Assert.EndsWith("Member flags: none\nRole IDs: 1, 2", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_join_date_no_roles_and_a_timeout_are_said_in_words()
    {
        var member = await MemberAsync($$"""
            {"user":{"id":"{{UserId}}","username":"dana","discriminator":"0","avatar":null},"roles":[],"joined_at":null,"communication_disabled_until":"2099-01-02T03:04:05+00:00","deaf":false,"mute":false,"flags":0}
            """);

        var text = Text(sb => MemberText.Describe(sb, member));

        Assert.Contains("Joined: unknown\nTimed out until: 2099-01-02 03:04:05Z\n", text, StringComparison.Ordinal);
        Assert.EndsWith("Role IDs: none", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_list_has_one_line_for_each_member()
    {
        var member = await MemberAsync(FakeDiscordHandler.MemberJson(UserId, "dana", bot: true));

        Assert.Equal(
            $"Retrieved 2 members:\n- dana (ID: {UserId}) global name: none, nickname: none, bot\n- dana (ID: {UserId}) global name: none, nickname: none, bot",
            MemberText.List("members", [member, member]));
    }

    [Fact]
    public void Someone_not_in_voice_is_said_to_be_so()
        => Assert.Equal("\nVoice: not in a voice channel", Text(sb => MemberText.DescribeVoice(sb, null)));
}
