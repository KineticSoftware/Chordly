using Chordly.Common;
using Chordly.Configuration;
using Microsoft.Extensions.Options;
using ModelContextProtocol;

namespace Chordly.Tests.Common;

public class GuildResolverTests
{
    private static GuildResolver Create(string? defaultGuild)
        => new(Options.Create(new ChordlyOptions { Token = "x", DefaultGuildId = defaultGuild }));

    [Fact]
    public void Explicit_guild_wins_over_default()
        => Assert.Equal(5UL, Create("9").Resolve("5").Value);

    [Fact]
    public void Falls_back_to_default_when_omitted()
    {
        Assert.Equal(9UL, Create("9").Resolve(null).Value);
        Assert.Equal(9UL, Create("9").Resolve(" ").Value);
    }

    [Fact]
    public void Throws_actionable_error_without_any_guild()
    {
        var ex = Assert.Throws<McpException>(() => Create(null).Resolve(null));
        Assert.Contains("CHORDLY_DISCORD_GUILD_ID", ex.Message);
    }

    [Fact]
    public void Throws_for_malformed_explicit_guild()
        => Assert.Throws<McpException>(() => Create("9").Resolve("not-an-id"));
}
