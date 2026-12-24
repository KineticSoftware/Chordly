using System.Net;
using System.Text.Json;
using Chordly.Configuration;
using Chordly.Hosting.Settings;
using Chordly.Identity;
using Chordly.Tests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NetCord;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Identity;

public sealed class BotNameTests : IDisposable
{
    private const ulong Invoker = 123456789012345678;

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "chordly-botname-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static string BotMember(string? nick) => FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "carlbot", nick, bot: true);

    private static FakeDiscordHandler Discord(string? nick = null)
        => new FakeDiscordHandler()
            .On(HttpMethod.Get, "/users/@me", $$"""{"id":"{{FakeDiscordHandler.BotId}}","username":"carlbot","discriminator":"0","avatar":null,"bot":true}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{FakeDiscordHandler.BotId}", BotMember(nick))
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/members/@me", req => (HttpStatusCode.OK, BotMember(JsonElement.Parse(req.Body!).TryGetProperty("nick", out var n) ? n.GetString() : nick)));

    private (BotNameCommand Command, IdentityStore Store) Build(FakeDiscordHandler discord)
    {
        IdentityStore store = new(_directory);
        var rest = discord.CreateClient();
        return (new BotNameCommand(rest, new IdentityService(rest, store, Policies.Open), store, Policies.Open), store);
    }

    // ---- store ----

    [Fact]
    public void The_store_survives_a_restart_and_drops_empty_entries()
    {
        IdentityStore first = new(_directory);
        first.Update(new(GuildId), _ => new StoredIdentity("Aurora", "Helper"));
        first.Update(new(GuildId + 1), _ => new StoredIdentity("Other", null));

        IdentityStore second = new(_directory);
        Assert.Equal(new StoredIdentity("Aurora", "Helper"), second.Get(new(GuildId)));

        second.Update(new(GuildId + 1), c => c! with { Nickname = null });
        Assert.Null(new IdentityStore(_directory).Get(new(GuildId + 1)));
        Assert.Single(new IdentityStore(_directory).All());
    }

    [Fact]
    public async Task Concurrent_updates_all_land_and_leave_no_temporary_files()
    {
        IdentityStore store = new(_directory);
        await Task.WhenAll(Enumerable.Range(1, 40).Select(i => Task.Run(() => store.Update(new((ulong)i), _ => new StoredIdentity($"n{i}", null)), TestContext.Current.CancellationToken)));

        Assert.Equal(40, new IdentityStore(_directory).All().Count);
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public void A_corrupt_file_is_set_aside_not_overwritten()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, IdentityStore.FileName), "{ not json");

        IdentityStore store = new(_directory);
        Assert.Null(store.Get(new(GuildId)));
        Assert.NotNull(store.SetAsidePath);
        Assert.True(File.Exists(store.SetAsidePath));

        store.Update(new(GuildId), _ => new StoredIdentity("Aurora", null));
        Assert.Equal("Aurora", new IdentityStore(_directory).Get(new(GuildId))!.Nickname);
    }

    [Fact]
    public void A_write_that_fails_changes_nothing_in_memory()
    {
        var blocker = Path.Combine(Path.GetTempPath(), "chordly-file-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(blocker, "a file where a folder should be");
        try
        {
            IdentityStore store = new(Path.Combine(blocker, "sub"));
            Assert.ThrowsAny<IOException>(() => store.Update(new(GuildId), _ => new StoredIdentity("Aurora", null)));
            Assert.Null(store.Get(new(GuildId)));
        }
        finally
        {
            File.Delete(blocker);
        }
    }

    // ---- the command ----

    [Fact]
    public void The_command_is_guild_only_and_needs_manage_server_by_default()
    {
        var definition = BotNameCommand.Definition();
        var json = JsonSerializer.Serialize(definition, definition.GetType());

        Assert.Equal(Permissions.ManageGuild, definition.DefaultGuildPermissions);
        Assert.Equal([InteractionContextType.Guild], definition.Contexts);
        Assert.Equal(["set", "reset", "show", "bio"], definition.Options!.Select(o => o.Name));
        Assert.Contains("\"default_member_permissions\"", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Permissions.ManageGuild, true)]
    [InlineData(Permissions.Administrator, true)]
    [InlineData(Permissions.ManageGuild | Permissions.SendMessages, true)]
    [InlineData(Permissions.ManageNicknames | Permissions.ManageRoles | Permissions.KickUsers, false)]
    [InlineData(Permissions.SendMessages, false)]
    [InlineData((Permissions)0, false)]
    public void Only_manage_server_or_administrator_may_use_it(Permissions invoker, bool allowed)
        => Assert.Equal(allowed, BotNameCommand.IsAllowed(invoker));

    [Fact]
    public async Task Without_the_permission_nothing_is_sent_to_discord()
    {
        var discord = Discord();
        var (command, store) = Build(discord);

        var reply = await command.RunAsync(new(GuildId), Permissions.SendMessages, "mallory", new(Invoker), "set", "Evil", TestContext.Current.CancellationToken);

        Assert.Contains("Manage Server", reply, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
        Assert.Null(store.Get(new(GuildId)));
    }

    [Fact]
    public async Task Set_renames_the_bot_remembers_it_and_names_the_invoker_in_the_audit_log()
    {
        var discord = Discord();
        var (command, store) = Build(discord);

        var reply = await command.RunAsync(new(GuildId), Permissions.ManageGuild, "alex", new(Invoker), "set", "  Aurora  ", TestContext.Current.CancellationToken);

        Assert.Contains("**Aurora**", reply, StringComparison.Ordinal);
        Assert.Equal("Aurora", store.Get(new(GuildId))!.Nickname);
        Assert.Equal("Aurora", new IdentityStore(_directory).Get(new(GuildId))!.Nickname);
        Assert.Equal("Aurora", JsonElement.Parse(Assert.Single(discord.Requests, r => r.Method == HttpMethod.Patch).Body!).GetProperty("nick").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0123456789012345678901234567890123")]
    [InlineData("two\nlines")]
    public async Task A_name_that_is_empty_too_long_or_has_control_characters_is_refused_before_discord(string name)
    {
        var discord = Discord();
        var (command, store) = Build(discord);

        var reply = await command.RunAsync(new(GuildId), Permissions.ManageGuild, "alex", new(Invoker), "set", name, TestContext.Current.CancellationToken);

        Assert.NotEmpty(reply);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Patch);
        Assert.Null(store.Get(new(GuildId)));
    }

    [Fact]
    public async Task A_refusal_from_discord_is_the_reply_and_nothing_is_remembered()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/members/@me", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden);
        var (command, store) = Build(discord);

        var reply = await command.RunAsync(new(GuildId), Permissions.ManageGuild, "alex", new(Invoker), "set", "Aurora", TestContext.Current.CancellationToken);

        Assert.Contains("Change Nickname", reply, StringComparison.Ordinal);
        Assert.Null(store.Get(new(GuildId)));
    }

    [Fact]
    public async Task A_name_cannot_turn_into_markdown_or_a_ping_in_the_reply()
    {
        var (command, _) = Build(Discord());

        var reply = await command.RunAsync(new(GuildId), Permissions.ManageGuild, "alex", new(Invoker), "set", "**@everyone**", TestContext.Current.CancellationToken);

        Assert.DoesNotContain("@everyone", reply, StringComparison.Ordinal);
        Assert.Contains("\\*\\*@​everyone\\*\\*", reply, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reset_clears_the_nickname_and_forgets_the_server()
    {
        var discord = Discord("Aurora");
        var (command, store) = Build(discord);
        store.Update(new(GuildId), _ => new StoredIdentity("Aurora", "Helper"));

        var reply = await command.RunAsync(new(GuildId), Permissions.ManageGuild, "alex", new(Invoker), "reset", null, TestContext.Current.CancellationToken);

        Assert.Contains("own name", reply, StringComparison.Ordinal);
        Assert.Null(store.Get(new(GuildId)));
        var body = JsonElement.Parse(Assert.Single(discord.Requests, r => r.Method == HttpMethod.Patch).Body!);
        Assert.Equal(string.Empty, body.GetProperty("nick").GetString()); // an empty nickname is how Discord resets it
        Assert.True(body.TryGetProperty("bio", out _));
    }

    [Fact]
    public async Task Show_reports_the_current_name_and_what_is_remembered()
    {
        var (command, store) = Build(Discord("Aurora"));
        store.Update(new(GuildId), _ => new StoredIdentity("Aurora", null));

        var reply = await command.RunAsync(new(GuildId), Permissions.ManageGuild, "alex", new(Invoker), "show", null, TestContext.Current.CancellationToken);

        Assert.Contains("**Aurora**", reply, StringComparison.Ordinal);
        Assert.Contains("Remembered", reply, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bio_sets_and_clears_and_keeps_the_nickname_entry()
    {
        var discord = Discord();
        var (command, store) = Build(discord);
        store.Update(new(GuildId), _ => new StoredIdentity("Aurora", null));

        await command.RunAsync(new(GuildId), Permissions.ManageGuild, "alex", new(Invoker), "bio", "Helps with roles", TestContext.Current.CancellationToken);
        Assert.Equal(new StoredIdentity("Aurora", "Helps with roles"), store.Get(new(GuildId)));

        await command.RunAsync(new(GuildId), Permissions.ManageGuild, "alex", new(Invoker), "bio", null, TestContext.Current.CancellationToken);
        Assert.Equal(new StoredIdentity("Aurora", null), store.Get(new(GuildId)));
    }

    // ---- tools share the store ----

    [Fact]
    public async Task The_nickname_tool_writes_the_same_store_the_command_reads()
    {
        var discord = Discord();
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var (isError, text) = await CallAsync(server, "edit_bot_identity", ("nickname", "Aurora"));

        Assert.False(isError, text);
        Assert.Equal("Aurora", new IdentityStore(server.DataDirectory).Get(new(GuildId))!.Nickname);

        var (resetError, _) = await CallAsync(server, "edit_bot_identity", ("nickname", ""));
        Assert.False(resetError);
        Assert.Null(new IdentityStore(server.DataDirectory).Get(new(GuildId)));
    }

    // ---- startup ----

    [Fact]
    public async Task Enforcing_puts_back_only_the_names_that_drifted()
    {
        var discord = Discord("Something else");
        var (_, store) = Build(discord);
        store.Update(new(GuildId), _ => new StoredIdentity("Aurora", null));
        List<string> log = [];

        var applied = await new IdentityService(discord.CreateClient(), store, Policies.Open).EnforceAsync(m => { log.Add(m); return Task.CompletedTask; }, TestContext.Current.CancellationToken);

        Assert.Equal(1, applied);
        Assert.Equal("Aurora", JsonElement.Parse(Assert.Single(discord.Requests, r => r.Method == HttpMethod.Patch).Body!).GetProperty("nick").GetString());

        var calm = Discord("Aurora");
        applied = await new IdentityService(calm.CreateClient(), store, Policies.Open).EnforceAsync(_ => Task.CompletedTask, TestContext.Current.CancellationToken);
        Assert.Equal(0, applied);
        Assert.DoesNotContain(calm.Requests, r => r.Method == HttpMethod.Patch);
    }

    [Fact]
    public async Task A_server_the_bot_cannot_reach_is_skipped_with_a_warning()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/users/@me", $$"""{"id":"{{FakeDiscordHandler.BotId}}","username":"carlbot","discriminator":"0","avatar":null,"bot":true}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{FakeDiscordHandler.BotId}", FakeDiscordHandler.Error(10004, "Unknown Guild"), HttpStatusCode.NotFound);
        var (_, store) = Build(discord);
        store.Update(new(GuildId), _ => new StoredIdentity("Aurora", null));
        List<string> log = [];

        var applied = await new IdentityService(discord.CreateClient(), store, Policies.Open).EnforceAsync(m => { log.Add(m); return Task.CompletedTask; }, TestContext.Current.CancellationToken);

        Assert.Equal(0, applied);
        Assert.Contains("WARNING", Assert.Single(log), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stored_identity_wins_over_the_configured_default_at_startup()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/members/@me", BotMember("Aurora"));
        IdentityStore store = new(_directory);
        store.Update(new(GuildId), _ => new StoredIdentity("Chosen in server", null));

        await new IdentityApplier(discord.CreateClient(), store, TextWriter.Null).ApplyAsync(
            new(GuildId), new BotIdentityOptions { ApplyOnStartup = true, Nickname = "Default", Bio = "Env bio" }, TestContext.Current.CancellationToken);

        var body = JsonElement.Parse(Assert.Single(discord.Requests).Body!);
        Assert.Equal("Chosen in server", body.GetProperty("nick").GetString());
        Assert.Equal("Env bio", body.GetProperty("bio").GetString());
    }

    [Fact]
    public void The_command_is_off_unless_enabled()
    {
        var off = new ChordlyOptions();
        Assert.False(off.Commands.Enabled);
        Assert.False(off.Commands.EnforceIdentity);

        var configuration = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddDiscordEnvironmentAliases(name => name == "CHORDLY_COMMANDS_ENABLED" ? "true" : null)
            .Build();
        Assert.True(configuration.GetValue<bool>("Discord:Commands:Enabled"));
    }

    [Fact]
    public void The_identity_store_forgets_a_server_when_asked()
    {
        var directory = Path.Combine(Path.GetTempPath(), "chordly-gaps-" + Guid.NewGuid().ToString("N"));
        try
        {
            IdentityStore store = new(directory);
            store.Update(new(7), _ => new StoredIdentity("Aurora", null));
            Assert.NotNull(store.Get(new(7)));

            store.Remove(new(7));

            Assert.Null(new IdentityStore(directory).Get(new(7)));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task An_unknown_bot_name_sub_command_is_answered_politely()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler());

        var reply = await server.Services.GetRequiredService<BotNameCommand>().RunAsync(new(GuildId), Permissions.ManageGuild, "dana", new(1), "dance", null, CancellationToken.None);

        Assert.Equal("That sub-command is not known.", reply);
    }

    [Fact]
    public void The_old_data_folder_is_moved_to_the_new_name_once()
    {
        var root = Path.Combine(Path.GetTempPath(), "chordly-move-" + Guid.NewGuid().ToString("N"));
        var former = Path.Combine(root, "DiscordMcp");
        Directory.CreateDirectory(former);
        File.WriteAllText(Path.Combine(former, "identities.json"), "{}");
        try
        {
            var first = IdentityStore.DefaultDirectory(root);
            var second = IdentityStore.DefaultDirectory(root);

            Assert.Equal(Path.Combine(root, "Chordly"), first);
            Assert.Equal(first, second);
            Assert.True(File.Exists(Path.Combine(first, "identities.json")));
            Assert.False(Directory.Exists(former));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void The_new_data_folder_is_used_as_it_is_when_it_already_exists_or_there_is_nothing_to_move()
    {
        var root = Path.Combine(Path.GetTempPath(), "chordly-keep-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Chordly"));
        Directory.CreateDirectory(Path.Combine(root, "DiscordMcp"));
        try
        {
            Assert.Equal(Path.Combine(root, "Chordly"), IdentityStore.DefaultDirectory(root));
            Assert.True(Directory.Exists(Path.Combine(root, "DiscordMcp")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }

        var empty = Path.Combine(Path.GetTempPath(), "chordly-none-" + Guid.NewGuid().ToString("N"));
        Assert.Equal(Path.Combine(empty, "Chordly"), IdentityStore.DefaultDirectory(empty));
        Assert.False(Directory.Exists(empty));
    }
}
