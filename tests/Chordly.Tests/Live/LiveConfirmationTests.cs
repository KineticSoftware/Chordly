using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Live;

/// <summary>The person the live run stands in for, asked by a real server with a fake Discord.</summary>
public class LiveConfirmationTests
{
    [Fact]
    public async Task A_no_stops_the_deletion_and_a_yes_lets_it_through()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Delete, $"/channels/{ChannelId}/messages/70", string.Empty, System.Net.HttpStatusCode.NoContent);
        var person = new LiveConfirmation();
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString(), configure: o => o.ConfirmDestructive = true, clientOptions: person.Options);

        var no = await CallAsync(server, "delete_message", ("channelId", ChannelId.ToString()), ("messageId", "70"));
        Assert.Null(LiveGuards.StoppedProblem(no.IsError, no.Text, LiveGuards.Declined));
        Assert.Empty(discord.Requests);

        person.Accepts = true;
        var yes = await CallAsync(server, "delete_message", ("channelId", ChannelId.ToString()), ("messageId", "70"));
        Assert.Equal((false, "Message deleted successfully."), yes);
        Assert.Single(discord.Requests);
        Assert.All(person.Asked, question => Assert.StartsWith("Run delete_message with ", question, StringComparison.Ordinal));
        Assert.Equal(2, person.Asked.Count);
    }

    [Fact]
    public async Task A_message_that_is_gone_reads_as_the_run_expects()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages/70", FakeDiscordHandler.Error(10008, "Unknown Message"), System.Net.HttpStatusCode.NotFound);
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var (isError, text) = await CallAsync(server, "read_messages", ("channelId", ChannelId.ToString()), ("messageId", "70"));

        Assert.Equal(Outcome.Expected, LiveRun.JudgeRefusal(isError, text, "why", ["Discord error 10008"]).Outcome);
    }
}
