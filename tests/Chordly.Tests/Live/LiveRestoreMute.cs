using System.Text.Json.Nodes;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// The lifting of a server mute or deafen. Discord lifts them only while the account is in a voice channel; when it has said so, a
/// warning stands in place of the change, so that it does not hold up every run after this one.
/// </summary>
/// <param name="discord">The test bot that lifts it.</param>
/// <param name="guild">ID of the server.</param>
/// <param name="user">ID of the member.</param>
/// <param name="who">What the member is called in the report, such as "the bot".</param>
/// <param name="warnings">Where warnings go.</param>
internal sealed class LiveRestoreMute(LiveRestoreDiscord discord, ulong guild, ulong user, string who, ISet<string> warnings)
{
    /// <summary>Discord's code for a voice change to a member who is in no voice channel.</summary>
    private const int NotInVoice = 40032;

    /// <summary>Whether Discord would not unmute the member, as it is in no voice channel.</summary>
    private bool _isNotInVoice;

    /// <summary>Adds the change, when the member is muted or deafened.</summary>
    /// <param name="found">Where the change goes.</param>
    /// <param name="now">The member as Discord has it.</param>
    public void Add(List<LiveFix> found, JsonObject now)
    {
        if ((bool?)now["mute"] != true && (bool?)now["deaf"] != true)
        {
            return;
        }

        if (_isNotInVoice)
        {
            warnings.Add($"{char.ToUpperInvariant(who[0])}{who[1..]} is still server muted or deafened. Discord lifts that only while it is in a voice channel, which the live test joins.");
            return;
        }

        found.Add(new($"{who}'s server mute or deafen", async () =>
        {
            try
            {
                await discord.SendAsync(HttpMethod.Patch, $"/guilds/{guild}/members/{user}", new JsonObject { ["mute"] = false, ["deaf"] = false });
            }
            catch (RestException e) when (e.Error?.Code == NotInVoice)
            {
                // Not a change that was made, so it is thrown on; the next look warns in its place.
                _isNotInVoice = true;
                throw;
            }
        }));
    }
}
