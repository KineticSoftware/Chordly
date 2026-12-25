using Chordly.Configuration;
using Chordly.Images;
using System.Text;
using Chordly.Access;
using Chordly.Channels;
using Chordly.Common;
using Chordly.Messages;
using Chordly.Tests.Support;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Common;

/// <summary>
/// Allocation budgets for the formatting that runs on every message and list tool (R-071). Bytes are counted on the calling
/// thread after a warm-up pass, so they measure our code and not the JSON parsing that created the Discord objects.
/// </summary>
public class AllocationTests
{
    private static async Task<List<RestMessage>> MessagesAsync(int count)
    {
        var json = "[" + string.Join(',', Enumerable.Range(1, count).Select(i =>
            FakeDiscordHandler.MessageJson(
                (ulong)(900000000000000000 + i), ChannelId, $"message number {i} with `some` text", extra: null,
                attachments: """[{"id":"5","filename":"cat.png","size":2048,"url":"https://cdn.example/cat.png","proxy_url":"https://cdn.example/cat.png","content_type":"image/png"}]"""))) + "]";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages", json);
        return await MessageReader.ScanRecentAsync(discord.CreateClient(), new(ChannelId), count, "test", TestContext.Current.CancellationToken);
    }

    // The lowest of several rounds, because the counter can read high: when a background GC finishes marking, the runtime takes
    // back this thread's allocation buffer and still counts the unused part, up to about 8 KB, as allocated by the thread. That
    // lands in one round; what the code allocates lands in every round.
    private static long PerCall(Action action, int iterations = 200)
    {
        action();
        var lowest = long.MaxValue;
        for (var round = 0; round < 5; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < iterations; i++)
            {
                action();
            }

            lowest = Math.Min(lowest, (GC.GetAllocatedBytesForCurrentThread() - before) / iterations);
        }

        return lowest;
    }

    [Fact]
    public async Task Formatting_a_hundred_messages_allocates_nothing_beyond_the_builder()
    {
        var messages = await MessagesAsync(100);
        StringBuilder sb = new(64 * 1024);

        var bytes = PerCall(() =>
        {
            sb.Clear();
            MessageFormatter.AppendAll(sb, messages);
        });

        // Was 17,640 bytes per call (176 per message) before the direct appends.
        Assert.True(bytes <= 64, $"AppendAll(100 messages) allocated {bytes} bytes per call");
    }

    [Fact]
    public async Task A_list_of_five_hundred_channels_costs_little_more_than_the_text_itself()
    {
        var json = "[" + string.Join(',', Enumerable.Range(1, 500).Select(i => FakeDiscordHandler.ChannelJson((ulong)(800000000000000000 + i), 0, GuildId, $"channel-{i}", position: 500 - i))) + "]";
        var rest = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/channels", json).CreateClient();
        var channels = await rest.GetGuildChannelsAsync(GuildId, cancellationToken: TestContext.Current.CancellationToken);
        var text = ChannelDescriptions.List(channels);

        var bytes = PerCall(() => ChannelDescriptions.List(channels), 50);

        // Was about 212,000 bytes (LINQ ordering, a string per line, then string.Join). Now: the final string plus the two small
        // arrays that order the channels (62,000 measured for 52,800 bytes of text).
        Assert.True(bytes <= (text.Length * 2) + 16_000, $"List(500 channels) allocated {bytes} bytes for {text.Length * 2} bytes of text");
        Assert.StartsWith("Retrieved 500 channels:\n- TEXT channel: channel-500 ", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_list_of_two_hundred_fifty_roles_costs_little_more_than_the_text_itself()
    {
        var json = "[" + string.Join(',', Enumerable.Range(1, 250).Select(i => FakeDiscordHandler.RoleJson((ulong)(700000000000000000 + i), $"role {i}", color: 255, position: i, permissions: 1024))) + "]";
        var rest = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/roles", json).CreateClient();
        var roles = await rest.GetGuildRolesAsync(GuildId, cancellationToken: TestContext.Current.CancellationToken);
        var text = Chordly.Roles.RoleText.List(roles);

        var bytes = PerCall(() => Chordly.Roles.RoleText.List(roles), 50);

        // Was about 133,800 bytes.
        Assert.True(bytes <= (text.Length * 2) + 8_000, $"Describe(250 roles) allocated {bytes} bytes for {text.Length * 2} bytes of text");
        Assert.Contains("role 250", text.Split('\n')[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_answer_after_saving_a_role_costs_little_more_than_the_text_itself()
    {
        var json = $"[{FakeDiscordHandler.RoleJson(700000000000000001, "role", color: 255, permissions: 1024)}]";
        var rest = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/roles", json).CreateClient();
        var role = (await rest.GetGuildRolesAsync(GuildId, cancellationToken: TestContext.Current.CancellationToken))[0];
        var text = Chordly.Roles.RoleText.Saved("updated", role);

        var bytes = PerCall(() => Chordly.Roles.RoleText.Saved("updated", role));

        // The final string only; an interpolated string around a second builder took more than twice that.
        Assert.True(bytes <= (text.Length * 2) + 64, $"Saved allocated {bytes} bytes for {text.Length * 2} bytes of text");
    }

    [Fact]
    public void A_list_of_sounds_costs_little_more_than_the_text_and_the_values_it_reads()
    {
        var json = "[" + string.Join(',', Enumerable.Range(1, 50).Select(i => $$"""{"name":"sound {{i}}","sound_id":"{{700000000000000000 + i}}","volume":0.5,"emoji_name":"x"}""")) + "]";
        var sounds = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsArray();
        var text = Chordly.Emojis.ExpressionText.Sounds("soundboard sounds", sounds);

        var bytes = PerCall(() => Chordly.Emojis.ExpressionText.Sounds("soundboard sounds", sounds), 50);

        // Besides the final string: the array copy of the sounds and a string for each value read from the JSON.
        Assert.True(bytes <= (text.Length * 2) + 20_000, $"Sounds(50) allocated {bytes} bytes for {text.Length * 2} bytes of text");
    }

    [Fact]
    public void A_sound_upload_builds_its_data_uri_once()
    {
        var audio = new byte[300 * 1024];
        "OggS"u8.CopyTo(audio);
        var length = Chordly.Emojis.Soundboard.DataUri(audio).Length;

        var bytes = PerCall(() => Chordly.Emojis.Soundboard.DataUri(audio), 5);

        Assert.True(bytes <= (length * 2) + 1_000, $"DataUri allocated {bytes} bytes for {length * 2} bytes of text");
    }

    [Fact]
    public async Task A_list_of_events_costs_little_more_than_the_text_and_what_NetCord_builds_on_reading()
    {
        var rule = """{"start":"2027-01-15T18:00:00+00:00","frequency":2,"interval":1,"by_weekday":[4],"by_n_weekday":null,"by_month":null,"by_month_day":null}""";
        var json = "[" + string.Join(',', Enumerable.Range(1, 50).Select(i => FakeDiscordHandler.EventJson((ulong)i, $"event {i}", recurrenceRule: rule))) + "]";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{McpTestHelpers.GuildId}/scheduled-events", json);
        var events = await discord.CreateClient().GetGuildScheduledEventsAsync(McpTestHelpers.GuildId, cancellationToken: TestContext.Current.CancellationToken);
        var text = Chordly.Events.EventText.List(events);

        var bytes = PerCall(() => Chordly.Events.EventText.List(events), 50);

        // Besides the final string: 32 B an event for the start time, until the JIT has fully optimised its formatting.
        Assert.True(bytes <= (text.Length * 2) + 5_000, $"EventText.List(50) allocated {bytes} bytes for {text.Length * 2} bytes of text");
    }

    [Fact]
    public async Task A_list_of_invites_costs_little_more_than_the_text()
    {
        var json = "[" + string.Join(',', Enumerable.Range(1, 50).Select(i => FakeDiscordHandler.InviteJson($"code{i}", 5))) + "]";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{McpTestHelpers.GuildId}/invites", json);
        var invites = (await discord.CreateClient().GetGuildInvitesAsync(McpTestHelpers.GuildId, cancellationToken: TestContext.Current.CancellationToken)).ToList();
        var text = Chordly.Invites.InviteText.List(invites);

        var bytes = PerCall(() => Chordly.Invites.InviteText.List(invites), 50);

        // Nothing is built besides the final string.
        Assert.True(bytes <= (text.Length * 2) + 1_000, $"InviteText.List(50) allocated {bytes} bytes for {text.Length * 2} bytes of text");
    }

    [Fact]
    public async Task A_list_of_webhooks_costs_little_more_than_the_text()
    {
        var json = "[" + string.Join(',', Enumerable.Range(1, 50).Select(i => FakeDiscordHandler.WebhookJson((ulong)i, 5, $"hook {i}"))) + "]";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{McpTestHelpers.GuildId}/webhooks", json);
        var webhooks = await discord.CreateClient().GetGuildWebhooksAsync(McpTestHelpers.GuildId, cancellationToken: TestContext.Current.CancellationToken);
        var list = webhooks.ToList();
        var text = Chordly.Webhooks.WebhookText.List(list);

        var bytes = PerCall(() => Chordly.Webhooks.WebhookText.List(list), 50);

        // Nothing is built besides the final string.
        Assert.True(bytes <= (text.Length * 2) + 1_000, $"WebhookText.List(50) allocated {bytes} bytes for {text.Length * 2} bytes of text");
    }

    [Fact]
    public async Task A_list_of_entitlements_costs_little_more_than_the_text()
    {
        var json = "[" + string.Join(',', Enumerable.Range(1, 50).Select(i => $$"""{"id":"{{i}}","sku_id":"3","application_id":"1","user_id":"5","type":8,"deleted":false,"starts_at":"2026-01-01T00:00:00+00:00","ends_at":null}""")) + "]";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/applications/1/entitlements", json);
        var entitlements = await discord.CreateClient().GetEntitlementsAsync(1).Take(50).ToListAsync(TestContext.Current.CancellationToken);
        var text = Chordly.Monetization.MonetizationText.Entitlements(entitlements);

        var bytes = PerCall(() => Chordly.Monetization.MonetizationText.Entitlements(entitlements), 50);

        // Besides the final string: about 80 B a line while tier-0 code still boxes the enum and the start date (these have no end date).
        Assert.True(bytes <= (text.Length * 2) + 6_000, $"MonetizationText.Entitlements(50) allocated {bytes} bytes for {text.Length * 2} bytes of text");
    }

    [Fact]
    public async Task A_list_of_subscriptions_costs_little_more_than_the_text()
    {
        var json = "[" + string.Join(',', Enumerable.Range(1, 50).Select(i => $$"""{"id":"{{i}}","user_id":"5","sku_ids":["7","8"],"entitlement_ids":[],"current_period_start":"2026-01-01T00:00:00+00:00","current_period_end":"2026-02-01T00:00:00+00:00","status":0}""")) + "]";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/skus/3/subscriptions", json);
        var subscriptions = await discord.CreateClient().GetSkuSubscriptionsAsync(3).Take(50).ToListAsync(TestContext.Current.CancellationToken);
        var text = Chordly.Monetization.MonetizationText.Subscriptions(subscriptions);

        var bytes = PerCall(() => Chordly.Monetization.MonetizationText.Subscriptions(subscriptions), 50);

        // Besides the final string: about 110 B a line while tier-0 code still boxes the enum and the two dates.
        Assert.True(bytes <= (text.Length * 2) + 7_000, $"MonetizationText.Subscriptions(50) allocated {bytes} bytes for {text.Length * 2} bytes of text");
    }

    // These helpers run on every tool call. Budgets are measured on the calling thread after a warm-up pass, and are set a little
    // above what the code allocates today so an accidental regression (a Split, a LINQ chain, a per-call dictionary) fails here.
    // The figure is the lowest of several rounds: a regression allocates in every round, but a one-off cost that lands in a round
    // on a busy machine (a late tier-up, a lazily built table) does not, so the check no longer depends on how loaded the machine is.

    private static long Allocated(Action action, int iterations = 1000)
    {
        for (var i = 0; i < 100; i++)
        {
            action(); // warm-up: JIT and its tier-up, lazy tables, caches
        }

        var lowest = long.MaxValue;
        for (var round = 0; round < 5; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < iterations; i++)
            {
                action();
            }

            lowest = Math.Min(lowest, (GC.GetAllocatedBytesForCurrentThread() - before) / iterations);
        }

        return lowest;
    }

    [Fact]
    public void Parsing_permission_names_does_not_allocate()
    {
        var bytes = Allocated(() => Assert.NotNull(PermissionNames.ParseNames("VIEW_CHANNEL, MESSAGE_SEND , Manage Messages", "p")));
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void Parsing_ids_and_bitfields_does_not_allocate()
    {
        var bytes = Allocated(() =>
        {
            Assert.True(SnowflakeParser.TryParse(" 123456789012345678 ", out _));
            Assert.NotNull(PermissionNames.ParseRaw(" 1024 ", "p"));
        });
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void Logging_a_tool_calls_arguments_costs_little_more_than_the_line_itself()
    {
        using var typical = System.Text.Json.JsonDocument.Parse("""{"channelId":"700000000000000001","content":"hello there, this is a message of moderate length for the log","guildId":"123456789012345678"}""");
        var typicalArgs = typical.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);

        // Was 1,688 bytes: a string per argument, a copy per cut, a builder and its final string. What is left is the final string and the dictionary enumerator.
        var bytes = Allocated(() => Chordly.Hosting.Logging.ToolCallLog.FormatArguments(typicalArgs));
        Assert.True(bytes <= 400, $"FormatArguments(3 arguments) allocated {bytes} bytes per call");
    }

    [Fact]
    public void A_huge_image_argument_is_measured_without_turning_it_into_a_string()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("{\"name\":\"x\",\"image\":\"" + new string('A', 300_000) + "\"}");
        var args = doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);

        // Was 600,424 bytes: the whole image decoded to a string only to print its length.
        var bytes = Allocated(() => Chordly.Hosting.Logging.ToolCallLog.FormatArguments(args), 20);
        Assert.True(bytes <= 400, $"FormatArguments(300 KB image) allocated {bytes} bytes per call");
    }

    [Fact]
    public void Matching_a_choice_word_does_not_allocate()
    {
        // Was 248 bytes per call: a string per choice, built by Replace and ToLowerInvariant.
        var picked = 0;
        Assert.Equal(0, Allocated(() => picked = ToolArguments.Choice("last_message_time", "sortBy", ("relevance", 1), ("creation_time", 2), ("last_message_time", 3), ("archive_time", 4))));
        Assert.Equal(3, picked);
    }

    [Fact]
    public void Walking_a_comma_separated_list_allocates_nothing()
    {
        var total = 0;
        Assert.Equal(0, Allocated(() =>
        {
            total = 0;
            foreach (var word in ToolArguments.EnumerateWords("servers, application ,, extra"))
            {
                total += word.Length;
            }
        }));
        Assert.Equal(7 + 11 + 5, total);
    }

    [Fact]
    public void Reading_a_list_of_ids_allocates_only_the_result()
    {
        // Was about 440 bytes: the words array, a string per word, a list and the result.
        ulong[] ids = [];
        var bytes = Allocated(() => ids = ToolArguments.Ids("111111111111111111, 222222222222222222, 333333333333333333", "ids"));

        Assert.Equal(3, ids.Length);
        Assert.InRange(bytes, 1, 64);
    }

    [Fact]
    public void Making_a_name_safe_allocates_at_most_the_new_name()
    {
        // Was up to three strings (one per Replace); now the one result, which is 22 + 2 * 17 = 56 bytes for 17 characters.
        var safe = string.Empty;
        var bytes = Allocated(() => safe = MessageFormatter.Name("na`me\r\nwith`ticks"));

        Assert.Equal("na'me  with'ticks", safe);
        Assert.InRange(bytes, 1, 72);
        Assert.Equal(0, Allocated(() => safe = MessageFormatter.Name("plain name")));
    }

    [Fact]
    public void Checking_an_http_request_against_the_guard_does_not_allocate()
    {
        var guard = new Chordly.Hosting.Http.HttpGuard("http://127.0.0.1:8085", new HttpAccessOptions { Token = "0123456789abcdef0123" });

        // Was 40 bytes per request: the host name without its port was a new string.
        var status = -1;
        Assert.Equal(0, Allocated(() => status = guard.Check("/mcp", "localhost:8085", null, "Bearer 0123456789abcdef0123")));
        Assert.Equal(0, status);
        Assert.Equal(403, guard.Check("/mcp", "evil.example:8085", null, "Bearer 0123456789abcdef0123"));
    }

    [Fact]
    public void Writing_a_log_line_allocates_nothing_for_the_time_stamp()
    {
        var formatter = new Chordly.Hosting.Logging.ConsoleLineFormatter();
        var writer = new StringWriter();
        var entry = new Microsoft.Extensions.Logging.Abstractions.LogEntry<string>(
            Microsoft.Extensions.Logging.LogLevel.Information, Chordly.Hosting.Logging.ToolCallLog.Category, default, "send_message write -> ok 12 ms, 40 chars", null, (s, _) => s);

        // Was 40 bytes per line: DateTime.ToString.
        var bytes = Allocated(() =>
        {
            writer.GetStringBuilder().Clear();
            formatter.Write(entry, null, writer);
        });
        Assert.Equal(0, bytes);
    }
    [Fact]
    public void The_public_address_check_does_not_allocate()
    {
        var v4 = System.Net.IPAddress.Parse("8.8.8.8");
        var v6 = System.Net.IPAddress.Parse("2606:4700:4700::1111");
        Assert.Equal(0, Allocated(() => Assert.True(RemoteImage.IsPublic(v4) && RemoteImage.IsPublic(v6))));
    }

    [Fact]
    public void Clean_names_pass_through_without_a_copy()
    {
        const string clean = "alice";
        Assert.Equal(0, Allocated(() => Assert.True(ReferenceEquals(clean, MessageFormatter.Name(clean)))));
        Assert.Equal("a b 'c'", MessageFormatter.Name("a\nb `c`"));
    }

    [Fact]
    public void Reading_an_audit_log_action_name_does_not_allocate()
    {
        Assert.Equal(NetCord.AuditLogEvent.AutoModerationBlockMessage, Chordly.Server.AuditLogReader.ParseAction("automoderation_block_message"));

        var bytes = Allocated(() => Chordly.Server.AuditLogReader.ParseAction("AutoModerationBlockMessage"));

        Assert.Equal(0, bytes);
    }

    [Fact]
    public void Naming_permissions_allocates_only_the_list_it_returns()
    {
        var some = NetCord.Permissions.ViewChannel | NetCord.Permissions.SendMessages | NetCord.Permissions.ManageMessages;
        Assert.Equal(3, PermissionCatalog.Labels(some).Count);

        var bytes = Allocated(() => PermissionCatalog.Labels(some));

        Assert.True(bytes <= 128, $"Labels allocated {bytes} bytes; the list and its array need about 100.");
    }
}
