using System.Net;
using Chordly.Channels;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Channels;

/// <summary>What get_channel adds to a channel's own description.</summary>
public class ChannelDetailsTests
{
    [Fact]
    public async Task A_stage_channel_says_whether_a_stage_is_live()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 13, GuildId, "talks"));

        var text = await ChannelDetails.ReadAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        Assert.EndsWith("\nNo live stage.", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(49, "Thread members (49): ")]
    [InlineData(60, "Thread members (50+): ")]
    public async Task A_thread_shows_at_most_fifty_members(int members, string expected)
    {
        var list = string.Join(',', Enumerable.Range(1, members).Select(i => $$"""{"id":"{{ChannelId}}","user_id":"{{i}}","join_timestamp":"2026-12-15T12:00:00+00:00","flags":0}"""));
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ThreadJson(ChannelId, 1, "t"))
            .On(HttpMethod.Get, $"/channels/{ChannelId}/thread-members", $"[{list}]");

        var text = await ChannelDetails.ReadAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        Assert.Contains(expected + "1, 2, 3", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failure_that_is_not_a_refusal_does_not_mention_the_intent()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ThreadJson(ChannelId, 1, "t"))
            .On(HttpMethod.Get, $"/channels/{ChannelId}/thread-members", FakeDiscordHandler.Error(0, "Internal Server Error"), HttpStatusCode.InternalServerError);

        var text = await ChannelDetails.ReadAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        Assert.EndsWith("(Thread members could not be listed.)", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Members_that_cannot_be_listed_do_not_fail_the_call()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ThreadJson(ChannelId, 1, "t"))
            .On(HttpMethod.Get, $"/channels/{ChannelId}/thread-members", FakeDiscordHandler.Error(50001, "Missing Access"), HttpStatusCode.Forbidden);

        var text = await ChannelDetails.ReadAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        Assert.EndsWith("(Thread members could not be listed. Listing them needs the Server Members intent.)", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Overwrites_name_their_role_and_spell_out_both_permission_sets()
    {
        var overwrites = """
            [{"id":"7","type":0,"allow":"3072","deny":"0"},{"id":"8","type":0,"allow":"0","deny":"9007199254740992"},{"id":"9","type":1,"allow":"0","deny":"0"}]
            """;
        var channel = FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general").Replace("\"permission_overwrites\":[]", $"\"permission_overwrites\":{overwrites}", StringComparison.Ordinal);
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", channel)
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $"[{FakeDiscordHandler.RoleJson(6, "Other")},{FakeDiscordHandler.RoleJson(7, "Mods")}]");

        var text = await ChannelDetails.ReadAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        // Role 8 is not in the server's list, and no label is known for its bit.
        Assert.EndsWith(
            "\nPermission overwrites (3):\n"
            + "- Role Mods (ID: 7)\n    Allow: View Channels, Send Messages (3072)\n    Deny: none\n"
            + "- Role (unknown) (ID: 8)\n    Allow: none\n    Deny:  (9007199254740992)\n"
            + "- Member (ID: 9)\n    Allow: none\n    Deny: none",
            text,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Roles_are_not_fetched_when_only_members_have_overwrites()
    {
        var channel = FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general")
            .Replace("\"permission_overwrites\":[]", "\"permission_overwrites\":[{\"id\":\"9\",\"type\":1,\"allow\":\"1024\",\"deny\":\"0\"}]", StringComparison.Ordinal);
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", channel);

        var text = await ChannelDetails.ReadAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        Assert.EndsWith("\n- Member (ID: 9)\n    Allow: View Channels (1024)\n    Deny: none", text, StringComparison.Ordinal);
        Assert.Single(discord.Requests);
    }

    [Fact]
    public async Task A_forum_lists_its_tags_one_to_a_line()
    {
        var tags = """[{"id":"1","name":"Bug","moderated":false,"emoji_id":null,"emoji_name":null},{"id":"2","name":"Done","moderated":true,"emoji_id":null,"emoji_name":"✅"}]""";
        var forum = $$"""
            {"id":"{{ChannelId}}","type":15,"guild_id":"{{GuildId}}","name":"help","position":3,"parent_id":"4","topic":"Be kind","nsfw":false,"rate_limit_per_user":5,"permission_overwrites":[],
             "available_tags":{{tags}},"default_sort_order":0,"default_forum_layout":1,"flags":16}
            """;
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", forum);

        var text = await ChannelDetails.ReadAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        Assert.StartsWith($"Type: FORUM\nName: help\nID: {ChannelId}\nTopic: Be kind\nNSFW: False\nSlowmode: 5s\n", text, StringComparison.Ordinal);
        Assert.Contains("\nPost needs a tag: yes\nPosition: 3\nCategory ID: 4\nCreated: ", text, StringComparison.Ordinal);
        Assert.EndsWith("\nTags (2):\n  - Bug (ID: 1)\n  - Done (ID: 2) [moderators only] ✅", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_forum_without_tags_says_so()
    {
        var forum = FakeDiscordHandler.ForumJson(ChannelId, "help");
        var start = forum.IndexOf("\"available_tags\":", StringComparison.Ordinal);
        forum = forum[..start] + "\"available_tags\":[]" + forum[(forum.IndexOf(']', start) + 1)..];
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", forum);

        var text = await ChannelDetails.ReadAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        Assert.EndsWith("\nTags (0):\n  (none)", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_post_lists_the_tags_it_has()
    {
        var post = FakeDiscordHandler.ThreadJson(ChannelId, 1, "t").Replace("\"flags\":0,", "\"flags\":0,\"applied_tags\":[\"5\",\"6\"],", StringComparison.Ordinal);
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", post)
            .On(HttpMethod.Get, $"/channels/{ChannelId}/thread-members", "[]");

        var text = await ChannelDetails.ReadAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        Assert.Contains("\nMembers: 2\nTags: 5, 6\nPosition: ", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Roles_are_fetched_before_the_live_stage()
    {
        var channel = FakeDiscordHandler.ChannelJson(ChannelId, 13, GuildId, "talks")
            .Replace("\"permission_overwrites\":[]", "\"permission_overwrites\":[{\"id\":\"7\",\"type\":0,\"allow\":\"1024\",\"deny\":\"0\"}]", StringComparison.Ordinal);
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", channel)
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $"[{FakeDiscordHandler.RoleJson(7, "Mods")}]");

        await ChannelDetails.ReadAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        string[] expected = [$"/channels/{ChannelId}", $"/guilds/{GuildId}/roles", $"/stage-instances/{ChannelId}"];
        Assert.Equal(expected, discord.Requests.Select(r => r.PathAndQuery));
    }
}
