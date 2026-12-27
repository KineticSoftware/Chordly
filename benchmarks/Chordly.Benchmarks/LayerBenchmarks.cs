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
    private List<RestMessage> _scanned = null!;
    private IReadOnlyList<IGuildChannel> _channels = null!;
    private IReadOnlyList<NetCord.Role> _roles = null!;
    private List<NetCord.GuildUser> _members = null!;

    [GlobalSetup]
    public async Task Setup()
    {
        _messages = await FetchMessages();
        _scanned = [.. Enumerable.Range(0, 5).SelectMany(_ => _messages)];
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
    [BenchmarkCategory("channels_100")]
    public async Task<IReadOnlyList<IGuildChannel>> FetchChannels() => await _rest.GetGuildChannelsAsync(Fixtures.GuildId);

    [Benchmark]
    [BenchmarkCategory("channels_100")]
    public string FormatChannels() => ChannelDescriptions.Filtered(_channels, _guild, null, null, null);

    [Benchmark]
    [BenchmarkCategory("roles_50")]
    public async Task<IReadOnlyList<NetCord.Role>> FetchRoles() => await _rest.GetGuildRolesAsync(Fixtures.GuildId);

    [Benchmark]
    [BenchmarkCategory("roles_50")]
    public string FormatRoles() => RoleText.List(_roles);

    [Benchmark]
    [BenchmarkCategory("members_100")]
    public async Task<List<NetCord.GuildUser>> FetchMembers()
        => await _rest.GetGuildUsersAsync(Fixtures.GuildId, new PaginationProperties<ulong> { BatchSize = 100 }).Take(100).ToListAsync();

    [Benchmark]
    [BenchmarkCategory("members_100")]
    public string FormatMembers() => MemberText.List("members", _members);

    [Benchmark]
    [BenchmarkCategory("search_channel_500")]
    public string MatchScanned() => MessageListText.Matches(_scanned, "green");
}

/// <summary>Chordly's own work on every tool call, and the server-wide search, which reads Discord's JSON itself.</summary>
[MemoryDiagnoser]
public class PerCallBenchmarks
{
    private readonly RestClient _rest = CannedDiscord.CreateClient();
    private readonly MessageSearch _search = MessageSearch.Parse(new MessageSearchArguments { SearchText = "green" });
    private Dictionary<string, JsonElement> _arguments = null!;

    [GlobalSetup]
    public void Setup()
        => _arguments = JsonElement.Parse("""{"channelId":"333333333333333333","content":"hello there, this is a message of moderate length","count":100}""")
            .EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value);

    [Benchmark]
    public string LogArguments() => ToolCallLog.FormatArguments(_arguments);

    [Benchmark]
    public Task SearchFetch() => _search.RunAsync(_rest, new GuildId(Fixtures.GuildId), Fixtures.SearchHits, CancellationToken.None);

    /// <summary>With the fetch, because the JSON becomes objects when it is first read: formatting one page again and again would not show that.</summary>
    [Benchmark]
    public async Task<string> SearchFetchAndFormat()
        => MessageListText.Found(await _search.RunAsync(_rest, new GuildId(Fixtures.GuildId), Fixtures.SearchHits, CancellationToken.None), "green", 0);
}
