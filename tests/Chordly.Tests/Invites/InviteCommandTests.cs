using Chordly.Invites;
using Chordly.Tests.Support;

namespace Chordly.Tests.Invites;

/// <summary>The command that prints the invite link.</summary>
public class InviteCommandTests
{
    [Fact]
    public void Application_id_is_read_from_the_token()
    {
        Assert.Equal(FakeDiscordHandler.BotId.ToString(), InviteCommand.ApplicationIdFromToken(FakeDiscordHandler.Token));
        Assert.Null(InviteCommand.ApplicationIdFromToken("not-a-token"));
        Assert.Null(InviteCommand.ApplicationIdFromToken(null));
    }

    [Fact]
    public void Print_invite_outputs_a_least_privilege_link()
    {
        using StringWriter output = new(), error = new();

        var exit = InviteCommand.Run(
            new(null, null, ["Messages"], false, false), name => name == "CHORDLY_DISCORD_TOKEN" ? FakeDiscordHandler.Token : null, output, error);

        Assert.Equal(0, exit);
        var firstLine = output.ToString().Split('\n')[0];
        Assert.Contains($"client_id={FakeDiscordHandler.BotId}", firstLine, StringComparison.Ordinal);
        Assert.Contains("scope=bot&", firstLine, StringComparison.Ordinal);
        // View Channels, Send Messages, Read Message History, Add Reactions (68672) and Pin Messages (bit 51).
        Assert.Contains($"permissions={68672 + (1L << 51)}", firstLine, StringComparison.Ordinal);
        Assert.DoesNotContain("applications.commands", firstLine, StringComparison.Ordinal);
        Assert.Contains("Read Message History", output.ToString(), StringComparison.Ordinal);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public void Print_invite_includes_optional_permissions_on_request()
    {
        using StringWriter output = new(), error = new();

        InviteCommand.Run(new(null, null, ["Messages"], true, false), name => name == "CHORDLY_DISCORD_TOKEN" ? FakeDiscordHandler.Token : null, output, error);

        Assert.Contains("Manage Messages", output.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "Nonsense", "unknown group")]
    [InlineData("abc", null, "--guild")]
    public void Print_invite_rejects_bad_input(string? guild, string? group, string message)
    {
        using StringWriter output = new(), error = new();

        var exit = InviteCommand.Run(new(null, guild, group is null ? [] : [group], false, false), name => name == "CHORDLY_DISCORD_TOKEN" ? FakeDiscordHandler.Token : null, output, error);

        Assert.Equal(2, exit);
        Assert.Contains(message, error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Print_invite_without_a_token_or_application_id_fails()
    {
        using StringWriter output = new(), error = new();

        Assert.Equal(2, InviteCommand.Run(new(null, null, [], false, false), _ => null, output, error));
        Assert.Contains("--application-id", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_link_is_built_from_the_application_id_groups_and_flags_of_the_request()
    {
        using StringWriter output = new(), error = new();

        var exit = InviteCommand.Run(new("123456789012345678", null, ["messages, roles", "Channels"], true, true), _ => null, output, error);

        Assert.Equal(0, exit);
        Assert.Contains("client_id=123456789012345678", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("applications.commands", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("Tool groups: messages, roles, Channels;", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_token_that_is_not_base64_gives_no_application_id()
        => Assert.Null(InviteCommand.ApplicationIdFromToken("!!!.x.y"));
}
