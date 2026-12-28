using System.Text.Json;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using Chordly.Benchmarks.Harness;
using Chordly.Channels;
using Chordly.Common;
using Chordly.Hosting.Logging;
using Chordly.Members;
using Chordly.Messages;
using Chordly.Roles;
using NetCord;
using NetCord.Rest;

namespace Chordly.Benchmarks;

/// <summary>
/// The two halves of the read tools apart: "Fetch" is NetCord (request, then JSON to objects), "Format" is Chordly (objects to
/// text). What is left of a whole call in <see cref="ToolCallBenchmarks"/> is the MCP library, the filters and logging.
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class LayerBenchmarks
{
    private readonly GuildId _guild = new(Fixtures.GuildId);
    private readonly RestClient _rest = CannedDiscord.CreateClient();
    private IReadOnlyList<RestMessage> _messages = null!;
    private IReadOnlyList<IGuildChannel> _channels = null!;
    private IReadOnlyList<NetCord.Role> _roles = null!;
    private List<NetCord.GuildUser> _members = null!;

    [GlobalSetup]
    public async Task Setup()
    {
        _messages = await FetchMessages();
        _channels = await FetchChannels();
        _roles = await FetchRoles();
        _members = await FetchMembers();
    }

    [Benchmark]
    [BenchmarkCategory("messages_100")]
    public async Task<List<RestMessage>> FetchMessages()
        => await _rest.GetMessagesAsync(Fixtures.ChannelId, new PaginationProperties<ulong> { BatchSize = 100 }).Take(100).ToListAsync();

    [Benchmark]
    [BenchmarkCategory("messages_100")]
    public string FormatMessages()
    {
        var sb = StringBuilders.Rent();
        MessageFormatter.AppendAll(sb, _messages);
        return StringBuilders.ToStringAndReturn(sb);
    }

    [Benchmark]
    [BenchmarkCategory("channels_500")]
    public async Task<IReadOnlyList<IGuildChannel>> FetchChannels() => await _rest.GetGuildChannelsAsync(Fixtures.GuildId);

    [Benchmark]
    [BenchmarkCategory("channels_500")]
    public string FormatChannels() => ChannelDescriptions.Filtered(_channels, _guild, null, null, null);

    [Benchmark]
    [BenchmarkCategory("roles_150")]
    public async Task<IReadOnlyList<NetCord.Role>> FetchRoles() => await _rest.GetGuildRolesAsync(Fixtures.GuildId);

    [Benchmark]
    [BenchmarkCategory("roles_150")]
    public string FormatRoles() => RoleText.List(_roles);

    [Benchmark]
    [BenchmarkCategory("members_100")]
    public async Task<List<NetCord.GuildUser>> FetchMembers()
        => await _rest.GetGuildUsersAsync(Fixtures.GuildId, new PaginationProperties<ulong> { BatchSize = 100 }).Take(100).ToListAsync();

    [Benchmark]
    [BenchmarkCategory("members_100")]
    public string FormatMembers() => MemberText.List("members", _members);
}

/// <summary>Chordly's own work on every tool call, and the two searches, which read Discord's JSON themselves.</summary>
[MemoryDiagnoser]
public class PerCallBenchmarks
{
    /// <summary>One page of Discord's search, which is also what the tool asks for when no limit is given.</summary>
    private const int SearchHits = 25;

    private readonly RestClient _rest = CannedDiscord.CreateClient();
    private readonly MessageSearch _search = MessageSearch.Parse(new MessageSearchArguments { SearchText = MessageFixtures.Searched });
    private Dictionary<string, JsonElement> _arguments = null!;

    [GlobalSetup]
    public void Setup()
        => _arguments = JsonElement.Parse("""{"channelId":"333333333333333333","content":"hello there, this is a message of moderate length","count":100}""")
            .EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value);

    [Benchmark]
    public string LogArguments() => ToolCallLog.FormatArguments(_arguments);

    [Benchmark]
    public async Task<int> SearchFetch()
    {
        using var page = await FetchHits();
        return page.Messages.Count;
    }

    /// <summary>With the fetch, because the hits are read from memory that belongs to it.</summary>
    [Benchmark]
    public async Task<string> SearchFetchAndFormat()
    {
        using var page = await FetchHits();
        return MessageListText.Found(page, MessageFixtures.Searched, 0);
    }

    /// <summary>A search through 500 messages of one channel, which reads each page in place.</summary>
    [Benchmark]
    public Task<string> SearchChannel()
        => ChannelSearch.RunAsync(_rest, new ChannelId(Fixtures.ChannelId), MessageFixtures.Searched, 500, CancellationToken.None);

    private Task<SearchPage> FetchHits() => _search.RunAsync(_rest, new GuildId(Fixtures.GuildId), SearchHits, CancellationToken.None);
}
