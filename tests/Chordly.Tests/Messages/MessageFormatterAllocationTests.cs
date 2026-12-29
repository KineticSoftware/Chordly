using System.Text;
using System.Text.Json;
using Chordly.Messages;
using Chordly.Tests.Support;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Messages;

/// <summary>Allocation budgets for formatting messages and names (R-071). The messages are parsed before measuring.</summary>
public class MessageFormatterAllocationTests
{
    private static string Page(int count)
        => "[" + string.Join(',', Enumerable.Range(1, count).Select(i =>
            FakeDiscordHandler.MessageJson(
                (ulong)(900000000000000000 + i), ChannelId, $"message number {i} with `some` text",
                extra: ""","reactions":[{"emoji":{"id":null,"name":"x"},"count":3,"count_details":{"burst":0,"normal":3},"burst_colors":[],"me":false,"me_burst":false},{"emoji":{"id":"750000000000000000","name":"party"},"count":1,"count_details":{"burst":0,"normal":1},"burst_colors":[],"me":false,"me_burst":false}]""",
                embeds: $$"""[{"author":{"name":"log"},"footer":{"text":"footer"},"title":"Post {{i}}","url":"https://example.com/{{i}}","description":"{{new string('e', 400)}}","fields":[{"name":"a","value":"1"},{"name":"b","value":"2"}]},{"title":"two"},{"title":"three"},{"title":"four"}]""",
                attachments: """[{"id":"5","filename":"cat.png","size":2048,"url":"https://cdn.example/cat.png","proxy_url":"https://cdn.example/cat.png","content_type":"image/png"}]"""))) + "]";

    private static async Task<List<RestMessage>> MessagesAsync(int count)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages", Page(count));
        return await discord.CreateClient().GetMessagesAsync(ChannelId, new() { BatchSize = 100 }).Take(count).ToListAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Formatting_a_hundred_messages_allocates_nothing_beyond_the_builder()
    {
        var messages = await MessagesAsync(100);
        var page = JsonElement.Parse(Page(100));
        StringBuilder sb = new(256 * 1024);

        var bytes = AllocationMeter.PerCall(() =>
        {
            sb.Clear();
            MessageFormatter.AppendAll(sb, messages);
        });
        var read = AllocationMeter.PerCall(() =>
        {
            sb.Clear();
            foreach (var message in page.EnumerateArray())
            {
                MessageFormatter.AppendJson(sb, message);
            }
        });

        // Was 17,640 bytes per call (176 per message) before the direct appends.
        Assert.Contains("Reactions: x 3, party:750000000000000000 1", sb.ToString(), StringComparison.Ordinal);
        Assert.Contains("Embed: ```Post 100```", sb.ToString(), StringComparison.Ordinal);
        Assert.Contains("+1 more embeds", sb.ToString(), StringComparison.Ordinal);
        Assert.True(bytes <= 64, $"AppendAll(100 messages) allocated {bytes} bytes per call");
        Assert.True(read <= 64, $"AppendJson(100 messages) allocated {read} bytes per call");
    }

    [Fact]
    public async Task Forwards_allocate_nothing_beyond_the_builder_from_objects_or_JSON()
    {
        const string files = """[{"id":"5","filename":"cat.png","size":2048,"url":"https://cdn.example/cat.png","content_type":"image/png"}]""";
        var json = "[" + string.Join(',', Enumerable.Range(1, 100).Select(i =>
            FakeDiscordHandler.ForwardJson((ulong)(900000000000000000 + i), ChannelId, $"forwarded number {i} with `some` text", files))) + "]";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages", json);
        using var rest = discord.CreateClient();
        var messages = await rest.GetMessagesAsync(ChannelId, new() { BatchSize = 100 }).Take(100).ToListAsync(TestContext.Current.CancellationToken);
        var page = JsonElement.Parse(json);
        StringBuilder sb = new(64 * 1024);

        var objects = AllocationMeter.PerCall(() =>
        {
            sb.Clear();
            MessageFormatter.AppendAll(sb, messages);
        });
        var read = AllocationMeter.PerCall(() =>
        {
            sb.Clear();
            foreach (var message in page.EnumerateArray())
            {
                MessageFormatter.AppendJson(sb, message);
            }
        });

        Assert.Contains("forwarded number 100", sb.ToString(), StringComparison.Ordinal);
        Assert.True(objects <= 64, $"AppendAll(100 forwards) allocated {objects} bytes per call");
        Assert.True(read <= 64, $"AppendJson(100 forwards) allocated {read} bytes per call");
    }

    [Fact]
    public void Making_a_name_safe_allocates_at_most_the_new_name()
    {
        // Was up to three strings (one per Replace); now the one result, which is 22 + 2 * 17 = 56 bytes for 17 characters.
        var safe = string.Empty;
        var bytes = AllocationMeter.PerHotCall(() => safe = MessageFormatter.Name("na`me\r\nwith`ticks"));

        Assert.Equal("na'me  with'ticks", safe);
        Assert.InRange(bytes, 1, 72);
        Assert.Equal(0, AllocationMeter.PerHotCall(() => safe = MessageFormatter.Name("plain name")));
    }

    [Fact]
    public void Clean_names_pass_through_without_a_copy()
    {
        const string clean = "alice";
        Assert.Equal(0, AllocationMeter.PerHotCall(() => Assert.True(ReferenceEquals(clean, MessageFormatter.Name(clean)))));
        Assert.Equal("a b 'c'", MessageFormatter.Name("a\nb `c`"));
    }
}
