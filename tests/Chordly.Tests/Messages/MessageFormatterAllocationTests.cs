using System.Text;
using Chordly.Messages;
using Chordly.Tests.Support;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Messages;

/// <summary>Allocation budgets for formatting messages and names (R-071). The messages are parsed before measuring.</summary>
public class MessageFormatterAllocationTests
{
    private static async Task<List<RestMessage>> MessagesAsync(int count)
    {
        var json = "[" + string.Join(',', Enumerable.Range(1, count).Select(i =>
            FakeDiscordHandler.MessageJson(
                (ulong)(900000000000000000 + i), ChannelId, $"message number {i} with `some` text", extra: null,
                attachments: """[{"id":"5","filename":"cat.png","size":2048,"url":"https://cdn.example/cat.png","proxy_url":"https://cdn.example/cat.png","content_type":"image/png"}]"""))) + "]";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages", json);
        return await discord.CreateClient().GetMessagesAsync(ChannelId, new() { BatchSize = 100 }).Take(count).ToListAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Formatting_a_hundred_messages_allocates_nothing_beyond_the_builder()
    {
        var messages = await MessagesAsync(100);
        StringBuilder sb = new(64 * 1024);

        var bytes = AllocationMeter.PerCall(() =>
        {
            sb.Clear();
            MessageFormatter.AppendAll(sb, messages);
        });

        // Was 17,640 bytes per call (176 per message) before the direct appends.
        Assert.True(bytes <= 64, $"AppendAll(100 messages) allocated {bytes} bytes per call");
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
