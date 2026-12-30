namespace Chordly.Tests.Live;

/// <summary>One more server over stdio, which does not contact Discord here.</summary>
public class LiveServerTests
{
    [Fact]
    public async Task It_has_its_own_settings_and_data_folder_and_leaves_nothing_behind()
    {
        var folder = string.Empty;
        var server = await LiveServer.StartAsync(
            "chordly-test",
            data => LiveRun.EnvironmentWith(LiveProcessTests.Environment(data), [("CHORDLY_READONLY", "true")]),
            prepare: data =>
            {
                folder = data;
                File.WriteAllText(Path.Combine(data, "prepared"), string.Empty);
            },
            arguments: "--no-startup-check");
        var tools = await server.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        var started = await server.Log.WaitAsync("Application started", TimeSpan.FromMinutes(1));

        Assert.True(File.Exists(Path.Combine(folder, "prepared")));
        await server.DisposeAsync();

        Assert.Contains(tools, tool => tool.Name == "read_messages");
        Assert.DoesNotContain(tools, tool => tool.Name == "send_message");
        Assert.NotNull(started);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task A_server_that_does_not_start_leaves_no_folder()
    {
        var folder = string.Empty;

        await Assert.ThrowsAnyAsync<Exception>(() => LiveServer.StartAsync(
            "chordly-test",
            data => LiveRun.EnvironmentWith(LiveProcessTests.Environment(folder = data), [("CHORDLY_TRANSPORT", "carrier-pigeon")])));

        Assert.NotEmpty(folder);
        Assert.False(Directory.Exists(folder));
    }
}
