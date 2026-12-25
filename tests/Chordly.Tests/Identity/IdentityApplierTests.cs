using System.Net;
using System.Text.Json;
using Chordly.Configuration;
using Chordly.Identity;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Identity;

/// <summary>Applying the configured bot identity at start-up.</summary>
public class IdentityApplierTests
{
    [Fact]
    public async Task Identity_is_applied_to_the_default_server_when_enabled()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/members/@me", FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "carlbot", "Aurora", bot: true));
        var avatar = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(avatar, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3], TestContext.Current.CancellationToken);
        try
        {
            using StringWriter log = new();
            await new IdentityApplier(discord.CreateClient(), new IdentityStore(Path.Combine(Path.GetTempPath(), "chordly-none-" + Guid.NewGuid().ToString("N"))), log).ApplyAsync(
                new(GuildId), new BotIdentityOptions { ApplyOnStartup = true, Nickname = "Aurora", Bio = "Helper", AvatarPath = avatar }, TestContext.Current.CancellationToken);

            var body = JsonElement.Parse(Assert.Single(discord.Requests).Body!);
            Assert.Equal("Aurora", body.GetProperty("nick").GetString());
            Assert.Equal("Helper", body.GetProperty("bio").GetString());
            Assert.StartsWith("data:image/png;base64,", body.GetProperty("avatar").GetString(), StringComparison.Ordinal);
            Assert.Contains("Applied", log.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(avatar);
        }
    }

    [Fact]
    public async Task Identity_is_left_alone_unless_enabled()
    {
        var discord = new FakeDiscordHandler();
        using StringWriter log = new();

        await new IdentityApplier(discord.CreateClient(), new IdentityStore(Path.Combine(Path.GetTempPath(), "chordly-none-" + Guid.NewGuid().ToString("N"))), log).ApplyAsync(
            new(GuildId), new BotIdentityOptions { Nickname = "Aurora" }, TestContext.Current.CancellationToken);

        Assert.Empty(discord.Requests);
        Assert.Equal(string.Empty, log.ToString());
    }

    [Fact]
    public async Task A_failure_applying_the_identity_warns_instead_of_stopping_the_server()
    {
        var discord = new FakeDiscordHandler().On(
            HttpMethod.Patch, $"/guilds/{GuildId}/members/@me", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden);
        using StringWriter log = new();

        await new IdentityApplier(discord.CreateClient(), new IdentityStore(Path.Combine(Path.GetTempPath(), "chordly-none-" + Guid.NewGuid().ToString("N"))), log).ApplyAsync(
            new(GuildId), new BotIdentityOptions { ApplyOnStartup = true, Nickname = "Aurora" }, TestContext.Current.CancellationToken);

        Assert.Contains("WARNING", log.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_image_file_warns_and_sends_nothing()
    {
        var discord = new FakeDiscordHandler();
        using StringWriter log = new();

        await new IdentityApplier(discord.CreateClient(), new IdentityStore(Path.Combine(Path.GetTempPath(), "chordly-none-" + Guid.NewGuid().ToString("N"))), log).ApplyAsync(
            new(GuildId), new BotIdentityOptions { ApplyOnStartup = true, AvatarPath = Path.Combine(Path.GetTempPath(), "does-not-exist.png") }, TestContext.Current.CancellationToken);

        Assert.Contains("WARNING", log.ToString(), StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }
}
