using Chordly.Channels;
using Chordly.Identity;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Channels;

/// <summary>A permission overwrite's arguments and the refusal to lock the bot out.</summary>
public class OverwriteRulesTests
{
    private const ulong Held = 600000000000000002;

    [Theory]
    [InlineData(" Role ", PermissionOverwriteType.Role, "role")]
    [InlineData("member", PermissionOverwriteType.User, "member")]
    [InlineData("user", PermissionOverwriteType.User, "member")]
    public void The_target_word_names_the_kind(string word, PermissionOverwriteType kind, string label)
    {
        Assert.Equal(kind, OverwriteRules.ParseKind(word));
        Assert.Equal(label, OverwriteRules.Label(kind));
    }

    [Fact]
    public void The_sets_join_bits_and_names_and_must_not_overlap()
    {
        var (allow, deny) = OverwriteRules.Sets("1024", null, "SEND_MESSAGES", null);

        Assert.Equal(Permissions.ViewChannel | Permissions.SendMessages, allow);
        Assert.Equal(default, deny);
        Assert.Throws<McpException>(() => OverwriteRules.Sets(null, null, null, null));
        Assert.Contains("both allowed and denied", Assert.Throws<McpException>(() => OverwriteRules.Sets("1024", "1024", null, null)).Message, StringComparison.Ordinal);
        Assert.Throws<McpException>(() => OverwriteRules.ParseKind(null));
    }

    [Fact]
    public async Task A_deny_on_a_role_the_bot_holds_is_refused_unless_the_bot_has_its_own_allow()
    {
        var channel = FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "c");
        var withOwnAllow = channel.Replace(
            "\"permission_overwrites\":[]", $"\"permission_overwrites\":[{{\"id\":\"{FakeDiscordHandler.BotId}\",\"type\":1,\"allow\":\"1024\",\"deny\":\"0\"}}]", StringComparison.Ordinal);

        await Assert.ThrowsAsync<McpException>(() => CheckAsync(channel));
        await CheckAsync(withOwnAllow);

        static async Task CheckAsync(string json)
        {
            var discord = new FakeDiscordHandler()
                .On(HttpMethod.Get, $"/channels/{ChannelId}", json)
                .On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $"[{FakeDiscordHandler.RoleJson(Held, "Bots")}]")
                .On(HttpMethod.Get, "/users/@me", $$"""{"id":"{{FakeDiscordHandler.BotId}}","username":"bot","discriminator":"0","avatar":null}""")
                .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{FakeDiscordHandler.BotId}", FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "bot", roles: $"\"{Held}\""));
            var rest = discord.CreateClient();
            var found = await ChannelDescriptions.GetInGuildAsync(rest, new(GuildId), new(ChannelId), CancellationToken.None);

            await OverwriteRules.CheckTargetAsync(rest, new BotUser(rest), new(GuildId), found, PermissionOverwriteType.Role, Held, Permissions.ViewChannel, CancellationToken.None);
        }
    }
}
