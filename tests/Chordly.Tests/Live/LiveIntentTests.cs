using NetCord;

namespace Chordly.Tests.Live;

/// <summary>The part of the live run's intent switch that needs no Discord.</summary>
public class LiveIntentTests
{
    [Theory]
    [InlineData(true, ApplicationFlags.GatewayGuildUsersLimited | ApplicationFlags.GatewayMessageContentLimited)]
    [InlineData(false, ApplicationFlags.GatewayMessageContentLimited)]
    public void Switching_the_members_intent_keeps_the_other_intents(bool on, ApplicationFlags expected)
    {
        // A flag Discord does not let a bot edit, such as this badge, is not sent back.
        const ApplicationFlags Now = ApplicationFlags.GatewayMessageContentLimited | ApplicationFlags.ApplicationCommandBadge;

        Assert.Equal(expected, LiveIntent.With(Now, on));
        Assert.Equal(expected, LiveIntent.With(Now | ApplicationFlags.GatewayGuildUsersLimited, on));
    }

    [Theory]
    [InlineData(true, ApplicationFlags.GatewayGuildUsersLimited | ApplicationFlags.GatewayMessageContentLimited)]
    [InlineData(false, ApplicationFlags.GatewayGuildUsersLimited)]
    public void Switching_the_content_intent_keeps_the_other_intents(bool on, ApplicationFlags expected)
    {
        const ApplicationFlags Now = ApplicationFlags.GatewayGuildUsersLimited | ApplicationFlags.ApplicationCommandBadge;

        Assert.Equal(expected, LiveIntent.WithContent(Now, on));
        Assert.Equal(expected, LiveIntent.WithContent(Now | ApplicationFlags.GatewayMessageContentLimited, on));
    }
}
