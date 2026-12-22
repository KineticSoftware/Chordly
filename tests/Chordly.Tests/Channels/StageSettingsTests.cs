using Chordly.Channels;
using ModelContextProtocol;
using NetCord;

namespace Chordly.Tests.Channels;

/// <summary>The arguments of set_stage_instance.</summary>
public class StageSettingsTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData(" Guild ", StageInstancePrivacyLevel.GuildOnly)]
    [InlineData("guild_only", StageInstancePrivacyLevel.GuildOnly)]
    [InlineData("public", StageInstancePrivacyLevel.Public)]
    public void The_privacy_word_is_read(string? word, StageInstancePrivacyLevel? expected)
        => Assert.Equal(expected, StageSettings.ParsePrivacy(word));

    [Fact]
    public void A_topic_may_be_left_out_but_not_be_empty_or_too_long()
    {
        Assert.Null(Record.Exception(() => StageSettings.CheckTopic(null)));
        Assert.Null(Record.Exception(() => StageSettings.CheckTopic($" {new string('t', 120)} ")));
        Assert.Throws<McpException>(() => StageSettings.CheckTopic(" "));
        Assert.Contains("121 characters", Assert.Throws<McpException>(() => StageSettings.CheckTopic(new string('t', 121))).Message, StringComparison.Ordinal);
        Assert.Throws<McpException>(() => StageSettings.ParsePrivacy("x"));
    }
}
