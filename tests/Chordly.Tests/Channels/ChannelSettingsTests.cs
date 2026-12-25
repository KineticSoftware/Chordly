using Chordly.Channels;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Channels;

/// <summary>The arguments of save_channel: which check speaks first, the new channel and the edit body.</summary>
public class ChannelSettingsTests
{
    private static string Refusal(Action act) => Assert.Throws<McpException>(act).Message;

    [Fact]
    public void A_new_channel_carries_every_setting_that_was_given()
    {
        var properties = new ChannelSettings
        {
            Name = " ideas ",
            Type = "forum",
            RtcRegion = " ",
            DefaultSort = "creation_time",
            DefaultLayout = "GALLERY_VIEW",
            DefaultAutoArchiveDuration = 4320,
            DefaultThreadSlowmode = 9,
            DefaultReactionEmoji = "party:555000000000000007",
            AvailableTags = [new(Name: "Bug")],
        }.Check().ToNewChannel();

        Assert.Equal("ideas", properties.Name);
        Assert.Equal(ChannelType.ForumGuildChannel, properties.Type);
        Assert.Null(properties.RtcRegion);
        Assert.Equal(SortOrderType.CreationDate, properties.DefaultSortOrder);
        Assert.Equal(ForumLayoutType.GalleryView, properties.DefaultForumLayout);
        Assert.Equal(ThreadArchiveDuration.ThreeDays, properties.DefaultAutoArchiveDuration);
        Assert.Equal(9, properties.DefaultThreadSlowmode);
        Assert.Equal(555000000000000007UL, properties.DefaultReactionEmoji!.Id);
        Assert.Single(properties.AvailableTags!);
    }

    [Fact]
    public void The_edit_body_is_written_in_a_fixed_order_and_an_empty_value_clears()
    {
        var (body, category) = new ChannelSettings
        {
            AutoArchiveDuration = 60,
            DefaultReactionEmoji = "",
            DefaultTagSetting = " ",
            RtcRegion = "",
            CategoryId = "",
            Name = "n",
            UserLimit = 0,
        }.Check().ToPatch();

        Assert.Equal(
            """{"name":"n","user_limit":0,"rtc_region":null,"default_reaction_emoji":null,"default_tag_setting":null,"auto_archive_duration":60,"parent_id":null}""",
            body.ToJsonString());
        Assert.Null(category);
    }

    [Fact]
    public void The_category_to_move_into_is_handed_back_for_the_caller_to_check()
    {
        var (body, category) = new ChannelSettings { CategoryId = "123" }.Check().ToPatch();

        Assert.Equal(123UL, category?.Value);
        Assert.Equal("123", body["parent_id"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("all", "match_all")]
    [InlineData("Any", "match_some")]
    [InlineData("some", "match_some")]
    public void The_tag_filter_words_become_discords(string word, string expected)
        => Assert.Equal(expected, new ChannelSettings { DefaultTagSetting = word }.Check().ToPatch().Body["default_tag_setting"]!.GetValue<string>());

    [Fact]
    public void The_first_bad_value_is_the_one_reported()
    {
        Assert.StartsWith("slowmode", Refusal(() => new ChannelSettings { Slowmode = -1, Bitrate = 1, DefaultSort = "x" }.Check()), StringComparison.Ordinal);
        Assert.StartsWith("bitrate", Refusal(() => new ChannelSettings { Bitrate = 1, DefaultSort = "x" }.Check()), StringComparison.Ordinal);
        Assert.StartsWith("autoArchiveDuration must be 60", Refusal(() => new ChannelSettings { AutoArchiveDuration = 5 }.Check()), StringComparison.Ordinal);
    }

    [Fact]
    public void Settings_of_an_existing_channel_are_refused_on_a_new_one()
    {
        Assert.Contains("use create_thread", Refusal(() => new ChannelSettings { Locked = true, RequireTag = true }.Check().ToNewChannel()), StringComparison.Ordinal);
        Assert.Contains("create the forum first", Refusal(() => new ChannelSettings { DefaultTagSetting = "", VoiceStatus = "s" }.Check().ToNewChannel()), StringComparison.Ordinal);
        Assert.Contains("create the channel first", Refusal(() => new ChannelSettings { VoiceStatus = "s" }.Check().ToNewChannel()), StringComparison.Ordinal);
    }

    [Fact]
    public void A_type_cannot_be_changed_and_an_edit_needs_something_to_change()
    {
        Assert.Contains("type cannot be changed", Refusal(() => new ChannelSettings { Type = "text" }.RequireNoType()), StringComparison.Ordinal);
        Assert.Contains("Nothing to change", Refusal(() => new ChannelSettings().Check().ToPatch()), StringComparison.Ordinal);
        Assert.Empty(new ChannelSettings { Pinned = false }.Check().ToPatch().Body);
    }

    [Theory]
    [InlineData(true, 3, 19)]
    [InlineData(false, 19, 3)]
    public async Task Requiring_a_tag_keeps_the_forums_other_flags(bool require, int flags, int expected)
    {
        var json = FakeDiscordHandler.ForumJson(ChannelId, "ideas").Replace("\"flags\":0", $"\"flags\":{flags}", StringComparison.Ordinal);
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", json);
        var forum = await ChannelDescriptions.GetInGuildAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);
        System.Text.Json.Nodes.JsonObject body = [];

        new ChannelSettings { RequireTag = require }.Check().ApplyForumSettings(body, forum);

        Assert.Equal(expected, body["flags"]!.GetValue<int>());
    }
}
