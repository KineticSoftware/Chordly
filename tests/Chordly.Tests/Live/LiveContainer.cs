using System.Globalization;
using System.Text.RegularExpressions;

namespace Chordly.Tests.Live;

/// <summary>
/// The container image, run as docs/CONTAINER.md and docker-compose.yml say: read-only, with no capabilities, and reachable from this
/// machine only. The image has to be here already; none is ever pulled. The container is removed with the object.
/// </summary>
internal sealed partial class LiveContainer : IAsyncDisposable
{
    private readonly string _name;

    private LiveContainer(string name, Uri address)
    {
        _name = name;
        Address = address;
    }

    /// <summary>Where it can be reached.</summary>
    public Uri Address { get; }

    /// <summary>Starts a container.</summary>
    /// <param name="image">The image.</param>
    /// <param name="environment">What the server in it is started with, from <see cref="EnvironmentFor"/>.</param>
    /// <returns>The container.</returns>
    /// <exception cref="InvalidOperationException">Docker did not start it.</exception>
    public static async Task<LiveContainer> StartAsync(string image, IReadOnlyDictionary<string, string?> environment)
    {
        var name = "chordly-live-" + Guid.NewGuid().ToString("N");
        try
        {
            var started = await LiveProcess.RunAsync("docker", RunArguments(name, image, environment), environment);
            var port = started.Code == 0 ? await DockerAsync("port", name, "8085/tcp") : started;
            return AddressIn(port.Output) is { } address
                ? new LiveContainer(name, address)
                : throw new InvalidOperationException("Docker did not start the container.");
        }
        catch
        {
            await RemoveAsync(name);
            throw;
        }
    }

    /// <summary>Runs the image's own health check inside the container, as Docker does for the compose file.</summary>
    /// <returns>Its exit code; 0 is healthy.</returns>
    public async Task<int> HealthCheckAsync() => (await DockerAsync("exec", _name, "dotnet", "/app/Chordly.dll", "--healthcheck")).Code;

    public async ValueTask DisposeAsync() => await RemoveAsync(_name);

    /// <summary>
    /// What Docker is given to start the container. A variable is only named here and its value is read from Docker's own environment,
    /// so that no token is on a command line, where every user of the machine could read it.
    /// </summary>
    /// <param name="name">The container's name.</param>
    /// <param name="image">The image.</param>
    /// <param name="environment">The variables to pass on.</param>
    /// <returns>The arguments.</returns>
    internal static string[] RunArguments(string name, string image, IReadOnlyDictionary<string, string?> environment) =>
    [
        "run", "--detach", "--pull", "never", "--name", name, "--publish", "127.0.0.1::8085", "--volume", "/home/app",
        "--read-only", "--tmpfs", "/tmp", "--cap-drop", "ALL", "--security-opt", "no-new-privileges:true",
        .. environment.Where(variable => variable.Value is not null).SelectMany(variable => new[] { "--env", variable.Key }),
        image,
    ];

    /// <summary>
    /// What the server in the container is started with: as the others, but how it listens and where it keeps its data are left to the
    /// image, and it gets the tokens themselves, as a file's path would mean nothing inside.
    /// </summary>
    /// <param name="server">What a server outside is started with.</param>
    /// <param name="botToken">The test bot's token.</param>
    /// <param name="httpToken">The bearer token it asks for.</param>
    /// <returns>The variables.</returns>
    internal static Dictionary<string, string?> EnvironmentFor(IReadOnlyDictionary<string, string?> server, string botToken, string httpToken)
        => new(server)
        {
            ["CHORDLY_DATA_DIR"] = null,
            ["CHORDLY_TRANSPORT"] = null,
            ["CHORDLY_HTTP_URL"] = null,
            ["CHORDLY_DISCORD_TOKEN_FILE"] = null,
            ["CHORDLY_DISCORD_TOKEN"] = botToken,
            ["CHORDLY_HTTP_TOKEN_FILE"] = null,
            ["CHORDLY_HTTP_TOKEN"] = httpToken,
        };

    /// <summary>The address in what <c>docker port</c> answers.</summary>
    /// <param name="answer">The answer.</param>
    /// <returns>The address, or null.</returns>
    internal static Uri? AddressIn(string answer)
        => LocalPort().Match(answer) is { Success: true } found ? new Uri(string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{found.Groups[1].Value}")) : null;

    /// <summary>Removes the container, also when the run was cancelled: it holds the bot's token.</summary>
    private static Task RemoveAsync(string name) => LiveStop.PutBackAsync(() => DockerAsync("rm", "--force", "--volumes", name));

    /// <summary>Runs Docker for something that needs no token, and gives it none.</summary>
    /// <param name="arguments">Its command line.</param>
    /// <returns>The exit code and what it wrote.</returns>
    private static Task<LiveExit> DockerAsync(params string[] arguments) => DockerAsync(LiveProcess.RunAsync, arguments);

    /// <summary>Runs Docker for something that needs no token, and gives it none.</summary>
    /// <param name="start">Starts a program with its command line and what its environment differs in.</param>
    /// <param name="arguments">Docker's command line.</param>
    /// <returns>The exit code and what it wrote.</returns>
    internal static Task<LiveExit> DockerAsync(Func<string, string[], IReadOnlyDictionary<string, string?>, Task<LiveExit>> start, string[] arguments)
        => start("docker", arguments, LiveTestBot.NoTokens());

    [GeneratedRegex(@"^127\.0\.0\.1:(\d+)\s*$", RegexOptions.Multiline)]
    private static partial Regex LocalPort();
}
