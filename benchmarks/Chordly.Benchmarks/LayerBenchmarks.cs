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
/// text). A member page is read as JSON, so its "Fetch" is the request and the parsing. What is left of a whole call in <see cref="ToolCallBenchmarks"/> is the MCP library, the filters and logging.
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class LayerBenchmarks
{
    private readonly RestClient _rest = CannedDiscord.CreateClient();
    private IReadOnlyList<NetCord.Role> _roles = null!;
    private PooledJson _members = null!;

    [GlobalSetup]
    public async Task Setup()
    {
        _roles = await FetchRoles();
        _members = await ReadMembersAsync();
    }

    [GlobalCleanup]
    public void Cleanup() => _members.Dispose();

    [Benchmark]
    [BenchmarkCategory("roles_150")]
    public async Task<IReadOnlyList<NetCord.Role>> FetchRoles() => await _rest.GetGuildRolesAsync(Fixtures.GuildId);

    [Benchmark]
    [BenchmarkCategory("roles_150")]
    public string FormatRoles() => RoleText.List(_roles);

    [Benchmark]
    [BenchmarkCategory("members_100")]
    public async Task<int> FetchMembers()
    {
        using var page = await ReadMembersAsync();
        return page.Root.GetArrayLength();
    }

    [Benchmark]
    [BenchmarkCategory("members_100")]
    public string FormatMembers() => MemberText.List("members", _members.Root);

    private Task<PooledJson> ReadMembersAsync()
        => RawRest.GetGuildListAsync(_rest, $"/guilds/{Fixtures.GuildId}/members", new(Fixtures.GuildId), default, "?limit=100");
}

/// <summary>Chordly's own work on every tool call, and the reads that take Discord's JSON as it is.</summary>
[MemoryDiagnoser]
public class PerCallBenchmarks
{
    /// <summary>One page of Discord's search, which is also what the tool asks for when no limit is given.</summary>
    private const int SearchHits = 25;

    private readonly RestClient _rest = CannedDiscord.CreateClient();
    private readonly ChannelId _channel = new(Fixtures.ChannelId);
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

    /// <summary>The 500 channels of the server.</summary>
    [Benchmark]
    public Task<string> ListChannels()
        => ChannelList.ReadAsync(_rest, new GuildId(Fixtures.GuildId), null, null, null, CancellationToken.None);

    /// <summary>The newest 100 messages of one channel.</summary>
    [Benchmark]
    public Task<string> ReadChannel()
        => MessageReader.ReadAsync(_rest, _channel, 100, null, null, null, nameof(ReadChannel), CancellationToken.None);

    /// <summary>A search through 500 messages of one channel, which reads each page in place.</summary>
    [Benchmark]
    public Task<string> SearchChannel()
        => ChannelSearch.RunAsync(_rest, _channel, MessageFixtures.Searched, 500, CancellationToken.None);

    private Task<SearchPage> FetchHits() => _search.RunAsync(_rest, new GuildId(Fixtures.GuildId), SearchHits, CancellationToken.None);
}
