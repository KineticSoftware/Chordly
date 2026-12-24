using Chordly.Configuration;
using Chordly.Hosting.Settings;
using Chordly.Tests.Support;

namespace Chordly.Tests.Access;

/// <summary>The settings that limit where the bot acts (R-115, R-116).</summary>
public class AccessPolicyTests
{
    [Fact]
    public void Nothing_is_limited_by_default()
    {
        var policy = Policies.From(new ChordlyOptions());

        Assert.False(policy.Restricts);
        Assert.True(policy.AllowsServer(new(1)));
        Assert.True(policy.AllowsDirectMessage(new(2)));
        Assert.Null(policy.Describe());
    }

    [Fact]
    public void A_server_list_turns_direct_messages_off()
    {
        var policy = Policies.From(new ChordlyOptions { AllowedGuildIds = " 10, 11 " });

        Assert.True(policy.AllowsServer(new(10)));
        Assert.True(policy.AllowsServer(new(11)));
        Assert.False(policy.AllowsServer(new(12)));
        Assert.False(policy.AllowsDirectMessage(new(2)));
        Assert.Contains("direct messages off", policy.Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void Direct_messages_can_be_turned_back_on_or_limited_to_users()
    {
        Assert.True(Policies.From(new ChordlyOptions { AllowedGuildIds = "10", DirectMessages = "true" }).AllowsDirectMessage(new(2)));

        var listed = Policies.From(new ChordlyOptions { DirectMessages = "2,3" });

        Assert.True(listed.Restricts);
        Assert.True(listed.AllowsDirectMessage(new(3)));
        Assert.False(listed.AllowsDirectMessage(new(4)));
        Assert.False(listed.AllowsDirectMessage(null));
    }

    [Theory]
    [InlineData("abc", null, null, "CHORDLY_ALLOWED_GUILD_IDS")]
    [InlineData(",", null, null, "CHORDLY_ALLOWED_GUILD_IDS")]
    [InlineData("10", null, "11", "CHORDLY_DISCORD_GUILD_ID is not one of")]
    [InlineData(null, "yes", null, "CHORDLY_DIRECT_MESSAGES")]
    public void A_setting_that_cannot_be_read_stops_the_server(string? servers, string? direct, string? defaultServer, string message)
    {
        var options = new ChordlyOptions { Token = FakeDiscordHandler.Token, AllowedGuildIds = servers, DirectMessages = direct, DefaultGuildId = defaultServer };

        var result = new ChordlyOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(message, result.FailureMessage, StringComparison.Ordinal);
    }
}
