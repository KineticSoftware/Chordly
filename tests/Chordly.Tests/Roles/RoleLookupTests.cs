using Chordly.Roles;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Roles;

/// <summary>Finding and moving roles.</summary>
public class RoleLookupTests
{
    private static FakeDiscordHandler Server()
        => new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $"[{FakeDiscordHandler.RoleJson(5, "Mods")}]");

    [Fact]
    public async Task A_role_is_found_by_id_or_reported_missing()
    {
        var rest = Server().CreateClient();

        var found = await RoleLookup.FindAsync(rest, new(GuildId), new(5), TestContext.Current.CancellationToken);
        var error = await Assert.ThrowsAsync<McpException>(() => RoleLookup.FindAsync(rest, new(GuildId), new(6), TestContext.Current.CancellationToken));

        Assert.Equal("Mods", found.Name);
        Assert.Equal($"Role 6 was not found in server {GuildId}.", error.Message);
    }

    [Fact]
    public async Task Nothing_is_moved_when_one_of_the_roles_is_missing()
    {
        var discord = Server();

        var error = await Assert.ThrowsAsync<McpException>(
            () => RoleLookup.PlaceAsync(discord.CreateClient(), new(GuildId), [new RolePositionProperties(5), new RolePositionProperties(6)], null, TestContext.Current.CancellationToken));

        Assert.Equal($"Role 6 was not found in server {GuildId}.", error.Message);
        Assert.Single(discord.Requests);
    }

    [Fact]
    public void Only_the_everyone_role_is_refused()
    {
        RoleLookup.RefuseEveryone(new(GuildId), new(5), "move");

        var error = Assert.Throws<McpException>(() => RoleLookup.RefuseEveryone(new(GuildId), new(GuildId), "move"));

        Assert.StartsWith("Cannot move the @everyone role", error.Message, StringComparison.Ordinal);
    }
}
