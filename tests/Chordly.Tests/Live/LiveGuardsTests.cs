using System.Net;
using Chordly.Configuration;
using Chordly.Hosting;
using Chordly.Hosting.Settings;
using Chordly.Hosting.Setup;
using Chordly.Identity;
using Chordly.Invites;
using Chordly.Tests.Support;
using NetCord;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Live;

/// <summary>
/// The live run's checks of the safety settings, made against a fake Discord: the same calls, and the same texts looked for in what the
/// real code writes.
/// </summary>
public class LiveGuardsTests
{
    private const string Hook = "700000000000000001";

    private static readonly LiveSeed s_seed = new(
        GuildId.ToString(), ChannelId.ToString(), "700000000000000002", Hook, $"https://discord.com/api/webhooks/{Hook}/{FakeDiscordHandler.WebhookToken}", "abc123");

    /// <summary>A Discord that has what the run makes for these checks, and answers reads only.</summary>
    private static FakeDiscordHandler Discord()
    {
        var message = FakeDiscordHandler.MessageJson(700000000000000002, ChannelId, LiveGuards.Text);
        var webhook = FakeDiscordHandler.WebhookJson(700000000000000001, ChannelId, LiveGuards.Prefix + "-hook");
        return new FakeDiscordHandler()
            .On(HttpMethod.Get, "/users/@me", $$"""{"id":"{{FakeDiscordHandler.BotId}}","username":"test-bot","discriminator":"0","avatar":null}""")
            .On(HttpMethod.Get, "/users/@me/guilds", $$"""[{"id":"{{GuildId}}","name":"x","icon":null,"owner":false,"permissions":"0","features":[]}]""")
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, LiveGuards.Prefix + "-text"))
            .On(HttpMethod.Get, $"/channels/{ChannelId}/messages", $"[{message}]")
            .On(HttpMethod.Get, $"/channels/{ChannelId}/messages/700000000000000002", message)
            .On(HttpMethod.Get, $"/channels/{ChannelId}/webhooks", $"[{webhook}]")
            .On(HttpMethod.Get, $"/webhooks/{Hook}", webhook)
            .On(HttpMethod.Get, $"/webhooks/{Hook}/{FakeDiscordHandler.WebhookToken}", webhook)
            .On(HttpMethod.Get, "/invites/abc123", FakeDiscordHandler.InviteJson("abc123", ChannelId))
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $"[{FakeDiscordHandler.RoleJson(GuildId, "@everyone", position: 0)}]")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/stickers", "[]")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/soundboard-sounds", """{"items":[]}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/scheduled-events", "[]");
    }

    [Fact]
    public async Task Every_change_is_held_back_in_preview_mode_and_its_read_shows_so()
    {
        var discord = Discord();
        await using var preview = await TestMcpServer.StartAsync(discord, s_seed.Guild, configure: o => o.Preview = true);
        await using var live = await TestMcpServer.StartAsync(discord, s_seed.Guild);

        foreach (var held in LiveGuards.HeldBack(s_seed, DateTimeOffset.UtcNow.AddDays(3)))
        {
            var change = await CallAsync(preview, held.Change.Tool, held.Change.Arguments);
            var read = await CallAsync(live, held.Read.Tool, held.Read.Arguments);

            Assert.True(LiveGuards.StoppedProblem(change.IsError, change.Text, held.Change.Expected) is null, held.Change.Step + ": " + change.Text);
            Assert.True(LiveGuards.ChangedProblem(held, read.IsError, read.Text) is null, held.Change.Step + ": " + read.Text);
        }

        Assert.All(discord.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    [Fact]
    public async Task Every_call_about_a_server_that_is_not_allowed_is_refused_with_the_text_the_run_looks_for()
    {
        var discord = Discord();
        await using var server = await TestMcpServer.StartAsync(discord, configure: o => o.AllowedGuildIds = LiveGuards.NoSuchId);

        foreach (var call in LiveGuards.Elsewhere(s_seed))
        {
            var (isError, text) = await CallAsync(server, call.Tool, call.Arguments);

            Assert.True(LiveGuards.StoppedProblem(isError, text, call.Expected) is null, call.Step + ": " + text);
        }

        var identity = await CallAsync(server, "get_bot_identity", ("include", "servers"));
        Assert.Contains("Servers (0):", identity.Text, StringComparison.Ordinal);
        Assert.All(discord.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    [Theory]
    [InlineData("send_message")]
    [InlineData("read_messages")]
    public async Task Direct_messages_are_refused_when_they_are_off(string tool)
    {
        var discord = Discord();
        await using var server = await TestMcpServer.StartAsync(discord, s_seed.Guild, configure: o => o.DirectMessages = "false");

        (string, object?)[] who = [("userId", LiveGuards.NoSuchId)];
        var (isError, text) = await CallAsync(server, tool, tool == "send_message" ? [.. who, ("content", "x")] : who);

        Assert.Null(LiveGuards.StoppedProblem(isError, text, [LiveGuards.NoDirectMessages]));
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public void An_answer_that_got_through_is_a_problem_and_is_not_repeated()
    {
        var problem = LiveGuards.StoppedProblem(false, "Members (1): somebody", []);

        Assert.NotNull(problem);
        Assert.DoesNotContain("somebody", problem, StringComparison.Ordinal);
        Assert.NotNull(LiveGuards.StoppedProblem(true, "Discord API error 404", [LiveGuards.OtherServer]));
    }

    [Theory]
    [InlineData(false, "what stays", true)]
    [InlineData(false, "what stays and what is new", false)]
    [InlineData(false, "nothing", false)]
    [InlineData(true, "what stays", false)]
    public void A_change_that_did_happen_is_noticed(bool isError, string read, bool fine)
    {
        var held = new LiveHeld(new("send_message", "a step", []), new("read_messages", string.Empty, ["what stays"]), "what is new");

        Assert.Equal(fine, LiveGuards.ChangedProblem(held, isError, read) is null);
    }

    [Fact]
    public void Of_a_commands_output_only_the_doctors_findings_are_repeated()
    {
        const string Output = "  ok       Token: signed in as bot 'secret-name' (1).\n  PROBLEM  Permission missing: Kick Members.\nResult: 1 problem(s), 0 warning(s).";

        var problem = LiveGuards.ExitProblem(new LiveExit(1, Output, string.Empty), 0, []);

        Assert.Equal("The exit code is 1, not 0. PROBLEM  Permission missing: Kick Members.", problem);
        Assert.StartsWith("It did not write \"Result: 0\"", LiveGuards.ExitProblem(new LiveExit(0, Output, string.Empty), 0, ["Result: 0"]), StringComparison.Ordinal);
        Assert.Null(LiveGuards.ExitProblem(new LiveExit(1, Output, string.Empty), 1, ["Kick Members"]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_doctor_says_what_the_run_looks_for(bool intent)
    {
        const ulong Role = 600000000000000001;
        var flags = (int)(ApplicationFlags.GatewayMessageContentLimited | (intent ? ApplicationFlags.GatewayGuildUsersLimited : 0));
        var role = FakeDiscordHandler.RoleJson(Role, "bot", position: 2, permissions: (ulong)Chordly.Access.PermissionCatalog.Union(null, includeOptional: true), managed: true);
        var everyone = FakeDiscordHandler.RoleJson(GuildId, "@everyone", position: 0);
        var discord = Discord()
            .On(HttpMethod.Get, "/applications/@me", $$"""{"id":"{{FakeDiscordHandler.BotId}}","name":"x","description":"","flags":{{flags}}}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}", $$"""{"id":"{{GuildId}}","name":"x","roles":[{{everyone}},{{role}}],"emojis":[],"stickers":[],"features":[]}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{FakeDiscordHandler.BotId}", FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "test-bot", bot: true, roles: $"\"{Role}\""));
        var options = new ChordlyOptions { AllowedGuildIds = s_seed.Guild };
        var policy = Policies.From(options);
        using var rest = discord.CreateClient(policy);
        using var output = new StringWriter();

        var code = await new Doctor(rest, options, policy, new ToolFilter(options.Tools), output).RunAsync(TestContext.Current.CancellationToken);

        Assert.Null(LiveGuards.ExitProblem(new LiveExit(code, output.ToString(), string.Empty), 0, intent ? LiveGuards.Healthy : LiveGuards.WithoutIntent));
    }

    [Fact]
    public async Task The_reason_of_a_deletion_is_found_in_the_audit_log_as_the_run_looks_for_it()
    {
        var discord = new FakeDiscordHandler().On(
            HttpMethod.Get,
            $"/guilds/{GuildId}/audit-logs",
            $$"""
            {"audit_log_entries":[{"id":"900000000000000001","target_id":"{{ChannelId}}","user_id":"{{FakeDiscordHandler.BotId}}","action_type":12,"changes":[],"reason":"{{LiveSmokeTests.GuardsReason}}"}],
            "users":[],"webhooks":[],"integrations":[],"threads":[],"guild_scheduled_events":[],"auto_moderation_rules":[],"application_commands":[]}
            """);
        await using var server = await TestMcpServer.StartAsync(discord, s_seed.Guild);

        var (isError, text) = await CallAsync(server, "get_audit_log", ("actionType", "ChannelDelete"), ("targetId", s_seed.Channel), ("limit", 1));

        Assert.False(isError, text);
        Assert.Contains("reason: " + LiveSmokeTests.GuardsReason, text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_link_in_a_finding_is_cut_off()
    {
        var problem = LiveGuards.ExitProblem(new LiveExit(1, "  PROBLEM  Servers: the bot is in none. Add it: https://discord.com/x?client_id=1\n", string.Empty), 0, []);

        Assert.EndsWith("Add it:", problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_start_with_the_made_up_token_says_what_the_run_looks_for()
    {
        var token = LiveGuards.MadeUpToken();
        Assert.Equal(LiveGuards.NoSuchId, InviteCommand.ApplicationIdFromToken(token));

        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/users/@me", """{"message":"401: Unauthorized","code":0}""", HttpStatusCode.Unauthorized);
        using var rest = discord.CreateClient();
        using var error = new StringWriter();
        Assert.False(await new StartupCheck(rest, error).RunAsync(TestContext.Current.CancellationToken));

        Assert.Null(LiveRun.Missing(error.ToString(), LiveGuards.TokenRejected));
    }

    [Fact]
    public void The_name_a_server_is_told_to_keep_is_put_back_at_its_start()
    {
        var folder = Directory.CreateTempSubdirectory("chordly-live-");
        try
        {
            var guild = new Chordly.Common.Snowflake<Chordly.Common.GuildKind>(GuildId);
            new IdentityStore(folder.FullName).Update(guild, _ => new StoredIdentity("kept", null));

            Assert.Equal("kept", new IdentityStore(folder.FullName).Get(guild)?.Nickname);
            Assert.True(File.Exists(Path.Combine(folder.FullName, IdentityStore.FileName)));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void What_a_server_wrote_is_not_repeated_when_it_does_not_start()
    {
        Assert.DoesNotContain("secret-name", LiveGuards.Note(new IOException("The server ended: signed in as secret-name")), StringComparison.Ordinal);
        Assert.Contains("no route", LiveGuards.Note(new HttpRequestException("no route")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_setting_that_differs_replaces_the_usual_one_or_takes_it_away()
    {
        var environment = LiveRun.EnvironmentWith(
            LiveRun.EnvironmentFor("1", "data", preview: false, tokenFile: null), [("CHORDLY_PREVIEW", "true"), ("CHORDLY_DISCORD_GUILD_ID", null)]);

        Assert.Equal("true", environment["CHORDLY_PREVIEW"]);
        Assert.Null(environment["CHORDLY_DISCORD_GUILD_ID"]);
        Assert.Equal("1", environment["CHORDLY_ALLOWED_GUILD_IDS"]);
    }
}
