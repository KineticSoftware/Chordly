using Chordly.Invites;
using ModelContextProtocol;

namespace Chordly.Tests.Invites;

/// <summary>Invite codes and links.</summary>
public class InviteCodesTests
{
    [Theory]
    [InlineData("abc123", "abc123")]
    [InlineData("https://discord.gg/abc123", "abc123")]
    [InlineData("discord.gg/abc123", "abc123")]
    [InlineData("https://discord.com/invite/Ab-1/", "Ab-1")]
    public void Invite_codes_are_read_from_links(string input, string expected)
        => Assert.Equal(expected, InviteCodes.Parse(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("bad code!")]
    [InlineData("https://discord.gg/")]
    public void Bad_invite_codes_are_rejected(string? input)
        => Assert.Throws<McpException>(() => InviteCodes.Parse(input));
}
