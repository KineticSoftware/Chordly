using System.Net.Http.Headers;
using System.Text;
using Chordly.Access;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Tests.Access;

/// <summary>What preview mode sends, and how it describes what it holds back (R-117).</summary>
public class PreviewRequestHandlerTests
{
    private const string Api = "https://discord.com/api/v10/";

    [Theory]
    [InlineData("GET", "channels/5/messages?limit=5")]
    [InlineData("POST", "users/@me/channels")]
    [InlineData("PATCH", "webhooks/1/token/messages/@original")]
    public async Task What_nobody_else_sees_is_sent(string method, string path)
    {
        var inner = new FakeDiscordHandler { Override = _ => new HttpResponseMessage() };
        using var preview = new PreviewRequestHandler(inner);
        using var request = new HttpRequestMessage(new HttpMethod(method), Api + path);

        using var response = await preview.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Single(inner.Requests);
    }

    [Theory]
    [InlineData("DELETE", "channels/5")]
    [InlineData("PUT", "guilds/1/bans/2")]
    [InlineData("PATCH", "users/@me")]
    [InlineData("DELETE", "users/@me/channels")]
    [InlineData("POST", "webhooks/1/token")]
    [InlineData("DELETE", "webhooks/1/token/messages/@original")]
    [InlineData("PATCH", "webhooks/1/token/more/messages/@original")]
    [InlineData("PATCH", "channels/1/messages/@original")]
    public async Task A_change_is_not_sent(string method, string path)
    {
        var (text, inner) = await ReportAsync(new HttpMethod(method), path);

        Assert.StartsWith("Preview mode (CHORDLY_PREVIEW): nothing was changed.", text, StringComparison.Ordinal);
        Assert.Contains($"\n{method} ", text, StringComparison.Ordinal);
        Assert.EndsWith("A tool that makes several changes shows only the first.", text, StringComparison.Ordinal);
        Assert.Empty(inner.Requests);
    }

    [Fact]
    public async Task A_path_without_an_api_version_counts_as_a_change()
    {
        var inner = new FakeDiscordHandler();
        using var preview = new PreviewRequestHandler(inner);
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://discord.com/users/@me/channels");

        await Assert.ThrowsAsync<McpException>(() => preview.SendAsync(request, TestContext.Current.CancellationToken));

        Assert.Empty(inner.Requests);
    }

    [Theory]
    [InlineData("webhooks/1/secretpart", "webhooks/1/<hidden>")]
    [InlineData("webhooks/1/secretpart?wait=true", "webhooks/1/<hidden>?wait=true")]
    [InlineData("webhooks/1/secretpart/messages/2", "webhooks/1/<hidden>/messages/2")]
    [InlineData("interactions/1/secretpart/callback", "interactions/1/<hidden>/callback")]
    [InlineData("webhooks/1", "webhooks/1")]
    [InlineData("channels/1/messages?around=2", "channels/1/messages?around=2")]
    public async Task A_token_in_the_path_is_hidden(string path, string shown)
    {
        var (text, _) = await ReportAsync(HttpMethod.Post, path);

        Assert.Contains($"\nPOST {shown}\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("secretpart", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_body_is_shown_with_secrets_hidden_and_files_described()
    {
        var body = """{"name":"caf\u00e9","avatar":"data:image/png;base64,AAAA","access_token":"abc","nested":[{"client_secret":"def","Password":"ghi","note":null}]}""";

        var (text, _) = await ReportAsync(HttpMethod.Patch, "guilds/1", Json(body));

        Assert.Contains("""{"name":"café","avatar":"<file, 26 characters of base64>","access_token":"<hidden>","nested":[{"client_secret":"<hidden>","Password":"<hidden>","note":null}]}""", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("plain words")]
    [InlineData("{not json")]
    [InlineData("""["a","b"]""")]
    public async Task A_body_that_is_not_an_object_is_shown_as_it_is(string body)
    {
        var (text, _) = await ReportAsync(HttpMethod.Post, "channels/1", new StringContent(body));

        Assert.Contains($"\n{body}\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_long_body_is_cut_and_its_length_given()
    {
        var body = new string('x', PreviewRequestHandler.MaxBodyLength + 10);

        var (text, _) = await ReportAsync(HttpMethod.Post, "channels/1", new StringContent(body));

        Assert.Contains($"{new string('x', PreviewRequestHandler.MaxBodyLength)}... ({body.Length} characters in all)", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_audit_log_reason_is_shown_as_it_was_given()
    {
        var inner = new FakeDiscordHandler();
        using var preview = new PreviewRequestHandler(inner);
        using var request = new HttpRequestMessage(HttpMethod.Delete, Api + "channels/1");
        request.Headers.Add("X-Audit-Log-Reason", Uri.EscapeDataString("spam, again"));

        var refused = await Assert.ThrowsAsync<McpException>(() => preview.SendAsync(request, TestContext.Current.CancellationToken));

        Assert.Contains("\nAudit log reason: spam, again\n", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_form_shows_its_fields_and_names_its_binary_files()
    {
        var picture = new ByteArrayContent([1, 2, 3]);
        picture.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        // As NetCord sends an invite's users: no content type, from a stream whose length is not known.
        var list = new StreamContent(new Unmeasured("5\r\n6\r\n"u8.ToArray()));
        var unknown = new StreamContent(new Unmeasured([1]));
        unknown.Headers.ContentType = new MediaTypeHeaderValue("image/gif");
        var notes = new StringContent("hello", Encoding.UTF8, "text/plain");
        var form = new MultipartFormDataContent { { new StringContent("wave"), "name" }, { picture, "file", "wave.png" }, { list, "target_users_file", "target_users_file" }, { unknown, "moving", "a.gif" }, { notes, "notes", "n.txt" } };

        var (text, _) = await ReportAsync(HttpMethod.Post, "guilds/1/stickers", form);

        Assert.Contains("\nname: wave\nfile: file wave.png (3 bytes)\ntarget_users_file: 5\r\n6\r\n\nmoving: file a.gif\nnotes: hello\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Headers_and_disposal_reach_the_handler_behind()
    {
        var inner = new Recording();
        var preview = new PreviewRequestHandler(inner);

        preview.AddDefaultHeader("Authorization", ["x"]);
        preview.Dispose();

        Assert.Equal(["Authorization: x", "disposed"], inner.Calls);
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static async Task<(string Text, FakeDiscordHandler Inner)> ReportAsync(HttpMethod method, string path, HttpContent? content = null)
    {
        var inner = new FakeDiscordHandler();
        using var preview = new PreviewRequestHandler(inner);
        using var request = new HttpRequestMessage(method, Api + path) { Content = content };

        var refused = await Assert.ThrowsAsync<McpException>(() => preview.SendAsync(request, TestContext.Current.CancellationToken));

        return (refused.Message, inner);
    }

    /// <summary>A stream that cannot say how long it is.</summary>
    private sealed class Unmeasured(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }

    private sealed class Recording : IRestRequestHandler
    {
        public List<string> Calls { get; } = [];

        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public void AddDefaultHeader(string name, IEnumerable<string> values) => Calls.Add($"{name}: {string.Join(',', values)}");

        public void Dispose() => Calls.Add("disposed");
    }
}
