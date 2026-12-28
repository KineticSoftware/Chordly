using Chordly.Benchmarks.Harness;
using Chordly.Common;
using Chordly.Messages;
using Chordly.Tests.Support;
using NetCord.Rest;

namespace Chordly.Tests.Messages;

/// <summary>Allocation budgets for reading a channel's history (R-071), against the benchmarks' made-up server.</summary>
public sealed class MessageReaderAllocationTests : IDisposable
{
    private readonly RestClient _rest = CannedDiscord.CreateClient();

    public void Dispose() => _rest.Dispose();

    [Fact]
    public async Task Writing_a_page_allocates_only_its_text()
    {
        using var page = await RawRest.GetChannelListAsync(
            _rest, $"/channels/{Fixtures.ChannelId}/messages", new(Fixtures.ChannelId), TestContext.Current.CancellationToken, "?limit=100");
        var length = 0;

        var bytes = AllocationMeter.PerHotCall(() => length = MessageListText.History(page.Root).Length, calls: 20);

        // The room above the text is for other tests, which use the same text builders at the same time.
        Assert.True(bytes <= (length * sizeof(char)) + 10_000, $"a text of {length} characters allocated {bytes} bytes");
    }

    [Fact]
    public void Reading_a_hundred_messages_allocates_its_request_and_its_answer()
    {
        var length = 0;
        var bytes = AllocationMeter.PerCall(
            () =>
            {
                // The made-up server answers at once, so the whole read runs on this thread, where it is measured.
                var read = MessageReader.ReadAsync(_rest, new(Fixtures.ChannelId), 100, null, null, null, "ReadMessages", CancellationToken.None);
                Assert.True(read.IsCompletedSuccessfully);
                length = read.Result.Length;
            },
            calls: 20);

        Assert.True(length > 50_000, $"the answer is only {length} characters");
        Assert.True(bytes <= (length * sizeof(char)) + 10_000, $"an answer of {length} characters allocated {bytes} bytes");
    }
}
