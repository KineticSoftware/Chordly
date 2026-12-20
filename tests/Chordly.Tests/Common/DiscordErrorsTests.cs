using System.Net;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Common;

/// <summary>Plain-language hints on Discord errors.</summary>
public class DiscordErrorsTests
{
    [Theory]
    [InlineData(10003, HttpStatusCode.NotFound, "No channel with that ID exists")]
    [InlineData(10008, HttpStatusCode.NotFound, "No message with that ID exists")]
    [InlineData(50101, HttpStatusCode.Forbidden, "needs a higher boost level")]
    [InlineData(670006, HttpStatusCode.Forbidden, "lacks the feature this needs")]
    [InlineData(0, HttpStatusCode.Unauthorized, "rejected the bot token")]
    [InlineData(0, HttpStatusCode.BadRequest, "")]
    public async Task Discord_errors_come_with_a_plain_hint(int code, HttpStatusCode status, string hint)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.Error(code, "nope"), status);
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var (isError, text) = await CallAsync(server, "get_channel", ("channelId", ChannelId.ToString()));

        Assert.True(isError);
        Assert.Contains($"Discord API error {(int)status}", text, StringComparison.Ordinal);
        Assert.Contains(hint, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_invalid_form_body_names_the_fields_and_what_is_wrong_with_them()
    {
        const string Body = """
            {"message":"Invalid Form Body","code":50035,"errors":{"scheduled_end_time":{"_errors":[{"code":"END_BEFORE_START","message":"Cannot schedule event to end before starting."}]},
             "entity_metadata":{"location":{"_errors":[{"code":"BASE_TYPE_REQUIRED","message":"This field is required"}]}}}}
            """;
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", Body, HttpStatusCode.BadRequest);
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var (isError, text) = await CallAsync(server, "get_channel", ("channelId", ChannelId.ToString()));

        Assert.True(isError);
        Assert.Contains("Invalid Form Body (Discord error 50035): scheduled_end_time: Cannot schedule event to end before starting; entity_metadata.location: This field is required.", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_user_list_still_being_processed_says_to_try_again()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.Error(40115, "Target users file has not been processed"), HttpStatusCode.BadRequest);
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var (_, text) = await CallAsync(server, "get_channel", ("channelId", ChannelId.ToString()));

        Assert.Contains("still processing the invite's user list", text, StringComparison.Ordinal);
    }
}
