using System.Net;
using Chordly.Common;
using Chordly.Members;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Members;

/// <summary>Looking members up by ID, by name and by page.</summary>
public class MemberLookupTests
{
    private const ulong UserId = 222222222222222222;

    private static readonly string Member = $"/guilds/{GuildId}/members/{UserId}";

    [Fact]
    public async Task A_member_with_no_voice_state_is_said_to_be_out_of_voice()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, Member, FakeDiscordHandler.MemberJson(UserId, "dana"))
            .On(HttpMethod.Get, $"/guilds/{GuildId}/voice-states/{UserId}", FakeDiscordHandler.Error(10065, "Unknown Voice State"), HttpStatusCode.NotFound);

        var text = await MemberLookup.DescribeAsync(discord.CreateClient(), new(GuildId), new(UserId), includeVoiceState: true, TestContext.Current.CancellationToken);

        Assert.StartsWith("Username: dana\n", text, StringComparison.Ordinal);
        Assert.EndsWith("\nVoice: not in a voice channel", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_voice_state_is_not_asked_for_unless_wanted()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, Member, FakeDiscordHandler.MemberJson(UserId, "dana"));

        var text = await MemberLookup.DescribeAsync(discord.CreateClient(), new(GuildId), new(UserId), includeVoiceState: false, TestContext.Current.CancellationToken);

        Assert.DoesNotContain("Voice:", text, StringComparison.Ordinal);
        Assert.Single(discord.Requests);
    }

    [Fact]
    public async Task A_page_asks_only_for_as_many_as_wanted_and_says_when_there_are_none()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/members", "[]");

        var text = await MemberLookup.PageAsync(new NetCordReads(discord.CreateClient()), new(GuildId), 7, after: new(5), TestContext.Current.CancellationToken);

        Assert.Equal("No members found.", text);
        Assert.Contains("limit=7", discord.Requests[0].PathAndQuery, StringComparison.Ordinal);
        Assert.Contains("after=5", discord.Requests[0].PathAndQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_name_nobody_has_says_so()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/members/search", "[]");

        var text = await MemberLookup.SearchAsync(discord.CreateClient(), new(GuildId), "zed", 10, TestContext.Current.CancellationToken);

        Assert.Equal("No members found matching 'zed'. Search matches the start of a username or nickname.", text);
    }
}
