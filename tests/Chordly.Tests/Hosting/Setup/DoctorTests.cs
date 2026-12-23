using System.Net;
using Chordly.Configuration;
using Chordly.Hosting.Settings;
using Chordly.Hosting.Setup;
using Chordly.Tests.Support;
using NetCord;

namespace Chordly.Tests.Hosting.Setup;

/// <summary>The checks <c>--doctor</c> runs, against a fake Discord.</summary>
public class DoctorTests
{
    private const ulong Home = 500000000000000001;

    private const ulong Other = 500000000000000002;

    private const ulong BotRole = 600000000000000001;

    private const ulong Above = 600000000000000002;

    private static readonly ulong s_everything = (ulong)Chordly.Access.PermissionCatalog.Union(null, includeOptional: true);

    private const ApplicationFlags BothIntents = ApplicationFlags.GatewayMessageContentLimited | ApplicationFlags.GatewayGuildUsersLimited;

    private static FakeDiscordHandler Discord(ApplicationFlags flags = BothIntents, params (ulong Id, string Name)[] guilds)
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/users/@me", $$"""{"id":"{{FakeDiscordHandler.BotId}}","username":"chordly","discriminator":"0","avatar":null,"bot":true}""")
            .On(HttpMethod.Get, "/applications/@me", $$"""{"id":"{{FakeDiscordHandler.BotId}}","name":"chordly","description":"","flags":{{(int)flags}}}""")
            .On(HttpMethod.Get, "/users/@me/guilds", $"[{string.Join(',', guilds.Select(g => $$"""{"id":"{{g.Id}}","name":"{{g.Name}}"}"""))}]");
        return discord;
    }

    /// <summary>One server: the bot's role holds <paramref name="permissions"/>; roles above it are listed by name.</summary>
    private static FakeDiscordHandler Server(
        FakeDiscordHandler discord, ulong id, string name, ulong permissions, string[]? above = null, bool hasRole = true, bool managed = true, DateTimeOffset? timedOutUntil = null)
    {
        List<string> roles = [FakeDiscordHandler.RoleJson(id, "@everyone", position: 0), FakeDiscordHandler.RoleJson(BotRole, "Chordly", position: 2, permissions: permissions, managed: managed)];
        for (var i = 0; i < (above?.Length ?? 0); i++)
        {
            roles.Add(FakeDiscordHandler.RoleJson(Above + (ulong)i, above![i], position: 10 + i));
        }

        var member = FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "chordly", bot: true, roles: hasRole ? $"\"{BotRole}\"" : string.Empty);
        if (timedOutUntil is { } until)
        {
            member = member.Replace("\"roles\"", $"\"communication_disabled_until\":\"{until:o}\",\"roles\"", StringComparison.Ordinal);
        }

        return discord
            .On(HttpMethod.Get, $"/guilds/{id}", $$"""{"id":"{{id}}","name":"{{name}}","roles":[{{string.Join(',', roles)}}],"emojis":[],"stickers":[],"features":[]}""")
            .On(HttpMethod.Get, $"/guilds/{id}/members/{FakeDiscordHandler.BotId}", member);
    }

    private static async Task<(int Exit, string Report)> RunAsync(FakeDiscordHandler discord, Action<ChordlyOptions>? configure = null)
    {
        var options = new ChordlyOptions();
        configure?.Invoke(options);
        var policy = Policies.From(options);
        using StringWriter output = new();

        var exit = await new Doctor(discord.CreateClient(policy), options, policy, new ToolFilter(options.Tools), output).RunAsync(TestContext.Current.CancellationToken);

        Assert.All(discord.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
        return (exit, output.ToString());
    }

    [Fact]
    public async Task A_good_setup_passes_and_only_reads()
    {
        var discord = Server(Discord(guilds: (Home, "Home")), Home, "Home", s_everything);

        var (exit, report) = await RunAsync(discord);

        Assert.Equal(0, exit);
        Assert.Contains("signed in as bot 'chordly'", report, StringComparison.Ordinal);
        Assert.Contains("Message Content intent: on.", report, StringComparison.Ordinal);
        Assert.Contains("Server Members intent: on.", report, StringComparison.Ordinal);
        Assert.Contains("Servers: the bot is in 1.", report, StringComparison.Ordinal);
        Assert.Contains($"Server 'Home' ({Home})", report, StringComparison.Ordinal);
        Assert.Contains($"every one the {ExpectedTools.Count} offered tool(s) always need", report, StringComparison.Ordinal);
        Assert.Contains("'Chordly' is the highest role", report, StringComparison.Ordinal);
        Assert.Contains("0 problem(s), 0 warning(s). Nothing was changed.", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_rejected_token_is_the_only_thing_checked()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/users/@me", """{"code":0,"message":"401: Unauthorized"}""", HttpStatusCode.Unauthorized);

        var (exit, report) = await RunAsync(discord);

        Assert.Equal(1, exit);
        Assert.Contains("PROBLEM  Token: Discord rejected it", report, StringComparison.Ordinal);
        Assert.Single(discord.Requests);
    }

    [Fact]
    public async Task An_unreachable_discord_is_reported_not_thrown()
    {
        var discord = new FakeDiscordHandler { Override = _ => throw new HttpRequestException("no route") };

        var (exit, report) = await RunAsync(discord);

        Assert.Equal(1, exit);
        Assert.Contains("could not be reached", report, StringComparison.Ordinal);
        Assert.Contains("no route", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Intents_that_are_off_are_warnings()
    {
        var discord = Server(Discord(flags: 0, guilds: (Home, "Home")), Home, "Home", s_everything);

        var (exit, report) = await RunAsync(discord);

        Assert.Equal(0, exit);
        Assert.Contains("warning  Message Content intent: off.", report, StringComparison.Ordinal);
        Assert.Contains("warning  Server Members intent: off.", report, StringComparison.Ordinal);
        Assert.Contains("0 problem(s), 2 warning(s).", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Intents_are_not_asked_about_for_tools_that_are_not_offered()
    {
        var discord = Server(Discord(flags: 0, guilds: (Home, "Home")), Home, "Home", s_everything);

        var (_, report) = await RunAsync(discord, o => o.Tools.Groups = "Emojis");

        Assert.DoesNotContain("intent", report, StringComparison.Ordinal);
        Assert.DoesNotContain("Role position", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Intents_that_cannot_be_read_are_a_warning()
    {
        var discord = Server(Discord(guilds: (Home, "Home")), Home, "Home", s_everything)
            .On(HttpMethod.Get, "/applications/@me", """{"code":0,"message":"500"}""", HttpStatusCode.InternalServerError);

        var (exit, report) = await RunAsync(discord);

        Assert.Equal(0, exit);
        Assert.Contains("warning  Intents: could not be read", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_bot_in_no_server_is_a_problem()
    {
        var (exit, report) = await RunAsync(Discord());

        Assert.Equal(1, exit);
        Assert.Contains("PROBLEM  Servers: the bot is in none.", report, StringComparison.Ordinal);
        Assert.Contains($"oauth2/authorize?client_id={FakeDiscordHandler.BotId}&scope=bot&permissions=", report, StringComparison.Ordinal);
        Assert.DoesNotContain("guild_id=", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_server_list_that_cannot_be_read_is_a_problem()
    {
        var discord = Discord().On(HttpMethod.Get, "/users/@me/guilds", """{"code":0,"message":"500"}""", HttpStatusCode.InternalServerError);

        var (exit, report) = await RunAsync(discord);

        Assert.Equal(1, exit);
        Assert.Contains("PROBLEM  Servers: could not be listed", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_default_server_the_bot_is_not_in_is_a_problem()
    {
        var discord = Discord(guilds: (Other, "Other"));

        var (exit, report) = await RunAsync(discord, o => o.DefaultGuildId = Home.ToString());

        Assert.Equal(1, exit);
        Assert.Contains($"PROBLEM  Default server {Home} (CHORDLY_DISCORD_GUILD_ID): the bot is not in it.", report, StringComparison.Ordinal);
        Assert.DoesNotContain("Server 'Other'", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_default_server_is_the_one_looked_into()
    {
        var discord = Server(Discord(guilds: [(Home, "Home"), (Other, "Other")]), Home, "Home", s_everything);

        var (exit, report) = await RunAsync(discord, o => o.DefaultGuildId = Home.ToString());

        Assert.Equal(0, exit);
        Assert.Contains("Server 'Home'", report, StringComparison.Ordinal);
        Assert.DoesNotContain("Server 'Other'", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_a_server_list_only_those_servers_are_read_and_a_missing_one_is_named()
    {
        const ulong Gone = 500000000000000003;
        var discord = Server(Discord(guilds: [(Home, "Home"), (Other, "Other")]), Home, "Home", s_everything);

        var (exit, report) = await RunAsync(discord, o => o.AllowedGuildIds = $"{Home},{Gone}");

        Assert.Equal(1, exit);
        Assert.Contains($"PROBLEM  Allowed server {Gone} (CHORDLY_ALLOWED_GUILD_IDS): the bot is not in it.", report, StringComparison.Ordinal);
        Assert.Contains("Server 'Home'", report, StringComparison.Ordinal);
        Assert.DoesNotContain("Server 'Other'", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_permissions_are_named_with_the_tools_that_need_them()
    {
        var discord = Server(Discord(guilds: (Home, "Home")), Home, "Home", (ulong)Permissions.ViewChannel);

        var (exit, report) = await RunAsync(discord);

        Assert.Equal(1, exit);
        Assert.Contains("PROBLEM  Permission missing: Manage Roles. Needed by ", report, StringComparison.Ordinal);
        Assert.Contains("PROBLEM  Permission missing: Send Messages. Needed by ", report, StringComparison.Ordinal);
        Assert.Contains(" more.", report, StringComparison.Ordinal);
        Assert.DoesNotContain("Permission missing: View Channels", report, StringComparison.Ordinal);
        Assert.DoesNotContain("Permission missing: Administrator", report, StringComparison.Ordinal);
        Assert.Contains("Some uses of some tools also need: ", report, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_link_asks_for_what_the_offered_tools_need_and_keeps_what_the_bots_own_role_holds(bool managed)
    {
        var discord = Server(Discord(guilds: (Home, "Home")), Home, "Home", (ulong)(Permissions.ViewChannel | Permissions.ManageNicknames), managed: managed);

        var (_, report) = await RunAsync(discord, o =>
        {
            o.Tools.Groups = "Messages";
            o.Tools.ReadOnly = true;
            o.Commands.Enabled = true;
        });

        // Read-only message tools need no more than viewing and history; the role's own extra is kept, another role's is not asked for.
        var expected = Permissions.ViewChannel | Permissions.ReadMessageHistory | (managed ? Permissions.ManageNicknames : 0);
        Assert.Contains(
            $"client_id={FakeDiscordHandler.BotId}&scope=bot%20applications.commands&permissions={(ulong)expected}&guild_id={Home}&disable_guild_select=true",
            report,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, (ulong)Permissions.ViewChannel, true)]
    [InlineData(-1, (ulong)Permissions.ViewChannel, false)]
    [InlineData(1, (ulong)Permissions.Administrator, false)]
    public async Task A_bot_that_is_timed_out_is_a_problem(int days, ulong permissions, bool reported)
    {
        var discord = Server(Discord(guilds: (Home, "Home")), Home, "Home", permissions, timedOutUntil: DateTimeOffset.UtcNow.AddDays(days));

        var (_, report) = await RunAsync(discord);

        Assert.Equal(reported, report.Contains("PROBLEM  The bot is timed out until ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_default_server_is_looked_into_however_far_down_the_list_it_is()
    {
        var guilds = Enumerable.Range(0, Doctor.MaxServers + 2).Select(i => (Id: Home + (ulong)i, Name: $"s{i}")).ToArray();
        var discord = Discord(guilds: guilds);
        foreach (var (id, name) in guilds)
        {
            Server(discord, id, name, s_everything);
        }

        var last = guilds[^1];
        var (_, report) = await RunAsync(discord, o =>
        {
            o.AllowedGuildIds = string.Join(',', guilds.Select(g => g.Id));
            o.DefaultGuildId = last.Id.ToString();
        });

        Assert.Contains($"Server '{last.Name}'", report, StringComparison.Ordinal);
        Assert.Contains("make it the default server", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_default_server_past_the_first_page_of_servers_is_found()
    {
        static string Page(ulong first, int count) => "[" + string.Join(',', Enumerable.Range(0, count).Select(i => "{\"id\":\"" + (first + (ulong)i) + "\",\"name\":\"s\"}")) + "]";
        var far = Home + 200;
        var discord = Server(Discord(), far, "Far", s_everything)
            .On(HttpMethod.Get, "/users/@me/guilds", request => (HttpStatusCode.OK, request.PathAndQuery.Contains("after=", StringComparison.Ordinal) ? Page(far, 1) : Page(Home, 200)));

        var (exit, report) = await RunAsync(discord, o => o.DefaultGuildId = far.ToString());

        Assert.Equal(0, exit);
        Assert.Contains("Servers: the bot is in 201.", report, StringComparison.Ordinal);
        Assert.Contains("Server 's'", report, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 0)]
    public async Task Pictures_the_server_would_set_at_start_up_are_loaded(bool applied, int problems)
    {
        var text = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(text, "not a picture", TestContext.Current.CancellationToken);
            var discord = Server(Discord(guilds: (Home, "Home")), Home, "Home", s_everything);

            var (exit, report) = await RunAsync(discord, o =>
            {
                o.DefaultGuildId = Home.ToString();
                o.Identity.ApplyOnStartup = applied;
                o.Identity.AvatarPath = Path.Combine(Path.GetTempPath(), "no-such-picture-" + Guid.NewGuid().ToString("N"));
                o.Identity.BannerPath = text;
            });

            Assert.Equal(problems == 0 ? 0 : 1, exit);
            Assert.Contains($"{problems} problem(s)", report, StringComparison.Ordinal);
            Assert.Equal(applied, report.Contains("PROBLEM  Bot picture (CHORDLY_BOT_AVATAR_PATH): ", StringComparison.Ordinal));
            Assert.Equal(applied, report.Contains("PROBLEM  Bot picture (CHORDLY_BOT_BANNER_PATH): ", StringComparison.Ordinal));
        }
        finally
        {
            File.Delete(text);
        }
    }

    [Fact]
    public async Task A_picture_that_loads_is_fine()
    {
        var picture = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(picture, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0], TestContext.Current.CancellationToken);
            var discord = Server(Discord(guilds: (Home, "Home")), Home, "Home", s_everything);

            var (exit, report) = await RunAsync(discord, o =>
            {
                o.DefaultGuildId = Home.ToString();
                o.Identity.ApplyOnStartup = true;
                o.Identity.AvatarPath = picture;
            });

            Assert.Equal(0, exit);
            Assert.DoesNotContain("Bot picture", report, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(picture);
        }
    }

    [Fact]
    public async Task Only_the_offered_tools_count()
    {
        var discord = Server(Discord(guilds: (Home, "Home")), Home, "Home", (ulong)(Permissions.ViewChannel | Permissions.ReadMessageHistory));

        var (exit, report) = await RunAsync(discord, o =>
        {
            o.Tools.Groups = "Messages";
            o.Tools.ReadOnly = true;
        });

        Assert.Equal(0, exit);
        Assert.DoesNotContain("Permission missing", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Administrator_is_a_warning()
    {
        var discord = Server(Discord(guilds: (Home, "Home")), Home, "Home", (ulong)Permissions.Administrator);

        var (exit, report) = await RunAsync(discord);

        Assert.Equal(0, exit);
        Assert.Contains("warning  Permissions: the bot holds Administrator", report, StringComparison.Ordinal);
        Assert.DoesNotContain("Permission missing", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Roles_above_the_bot_are_named()
    {
        var discord = Server(Discord(guilds: (Home, "Home")), Home, "Home", s_everything, above: ["Helper", "Mod", "Senior", "Admin", "Owner"]);

        var (exit, report) = await RunAsync(discord);

        Assert.Equal(0, exit);
        Assert.Contains("above its role 'Chordly': Owner, Admin, Senior, Mod and 1 more.", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_bot_with_no_role_is_a_problem()
    {
        var discord = Server(Discord(guilds: (Home, "Home")), Home, "Home", s_everything, hasRole: false);

        var (exit, report) = await RunAsync(discord);

        Assert.Equal(1, exit);
        Assert.Contains("PROBLEM  Role position: the bot has no role of its own", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Role_position_does_not_matter_when_nothing_offered_changes_anything()
    {
        var discord = Server(Discord(guilds: (Home, "Home")), Home, "Home", s_everything, hasRole: false);

        var (_, report) = await RunAsync(discord, o => o.Tools.ReadOnly = true);

        Assert.DoesNotContain("Role position", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_server_that_cannot_be_read_is_a_problem()
    {
        var discord = Discord(guilds: (Home, "Home"));

        var (exit, report) = await RunAsync(discord);

        Assert.Equal(1, exit);
        Assert.Contains("PROBLEM  It could not be read:", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_bot_in_many_servers_has_the_first_ones_looked_into()
    {
        var guilds = Enumerable.Range(0, Doctor.MaxServers + 2).Select(i => (Id: Home + (ulong)i, Name: $"s{i}")).ToArray();
        var discord = Discord(guilds: guilds);
        foreach (var (id, name) in guilds)
        {
            Server(discord, id, name, s_everything);
        }

        var (exit, report) = await RunAsync(discord);

        Assert.Equal(0, exit);
        Assert.Contains($"Only the first {Doctor.MaxServers} of {Doctor.MaxServers + 2} servers", report, StringComparison.Ordinal);
        Assert.DoesNotContain($"Server 's{Doctor.MaxServers}'", report, StringComparison.Ordinal);
    }
}
