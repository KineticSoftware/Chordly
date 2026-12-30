using System.Text.Json.Nodes;
using Chordly.Common;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>What the channel steps need beyond the usual calls.</summary>
internal sealed partial class LiveRun
{
    /// <summary>
    /// As <see cref="RefusalAsync"/>, through the server in preview mode: for a refusal that keeps the bot from locking itself out.
    /// If the refusal were ever missing, nothing would be sent.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="why">Why the refusal is meant to happen, for the report.</param>
    /// <param name="expected">The texts the error must hold.</param>
    /// <param name="arguments">The tool's arguments.</param>
    public async Task SafeRefusalAsync(string tool, string step, string why, string[] expected, params (string Name, object? Value)[] arguments)
    {
        var (isError, text) = await RawAsync(_preview, tool, arguments);
        var (outcome, note) = JudgeRefusal(isError, text, why, expected);
        Record(tool, step, outcome, note);
    }

    /// <summary>
    /// As <see cref="RefusalAsync"/>, for a server the bot is not in. The allow-list of the usual process would refuse that before
    /// Discord is asked, so this one has none and is read-only.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="why">Why the refusal is meant to happen, for the report.</param>
    /// <param name="expected">The texts the error must hold.</param>
    /// <param name="arguments">The tool's arguments.</param>
    public async Task OutsideRefusalAsync(string tool, string step, string why, string[] expected, params (string Name, object? Value)[] arguments)
    {
        await using var client = await ConnectAsync("chordly-outside", EnvironmentForServerList(_guildId, _dataDirectory, TokenFile));
        var (isError, text) = await RawAsync(client, tool, arguments);
        var (outcome, note) = JudgeRefusal(isError, text, why, expected);
        Record(tool, step, outcome, note);
    }

    /// <summary>Checks what a tool did by asking Discord itself, for the settings no tool shows.</summary>
    /// <param name="tool">The tool that is checked.</param>
    /// <param name="step">What was checked.</param>
    /// <param name="rest">The test bot's client.</param>
    /// <param name="route">What to read, such as a channel.</param>
    /// <param name="expected">The fields the answer must hold.</param>
    public async Task KeptAsync(string tool, string step, RestClient rest, FormattableString route, JsonObject expected)
    {
        try
        {
            var difference = LiveJson.Difference(await RawRest.GetAsync(rest, route, TestContext.Current.CancellationToken), expected);
            Check(tool, step, difference is null, "Discord has something else: " + difference);
        }
        catch (Exception e) when (e is RestException or HttpRequestException)
        {
            Fail(tool, step, "Discord could not be asked: " + e.Message);
        }
    }
}
