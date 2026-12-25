using Chordly.Access;
using Chordly.Common;
using Chordly.Configuration;
using Chordly.Presence;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using NetCord.Gateway;
using NetCord.Rest;
using NetCord;

namespace Chordly.Identity;

/// <summary>
/// Keeps a gateway connection open, with no intents at all, only to receive the <c>/botname</c> interactions. It registers the
/// command with Discord, answers each use within Discord's three seconds (an immediate deferred, private reply, then the
/// result), and, if asked to, puts stored identities back at startup. Nothing here runs unless
/// <c>Discord:Commands:Enabled</c> is on.
/// </summary>
internal sealed class BotNameService(
    IOptions<ChordlyOptions> options,
    RestClient rest,
    BotNameCommand command,
    IdentityService identity,
    IdentityStore store,
    TextWriter log,
    GatewayFactory gateways,
    PresenceProperties? presence = null,
    PresenceLink? link = null) : IHostedService, IAsyncDisposable
{
    private GatewayClient? _gateway;

    /// <summary>Registers the <c>/botname</c> command with Discord, puts stored identities back when that is switched on, and starts listening for the command; a failure is written to the console and the server carries on.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        try
        {
            if (store.SetAsidePath is { } aside)
            {
                await log.WriteLineAsync($"WARNING: the identity store could not be read and was set aside as {aside}.");
            }

            var application = await rest.GetCurrentApplicationAsync(cancellationToken: cancellationToken);
            var registered = false;
            try
            {
                await rest.BulkOverwriteGlobalApplicationCommandsAsync(application.Id, [BotNameCommand.Definition()], cancellationToken: cancellationToken);
                registered = true;
            }
            catch (McpException) when (settings.Preview)
            {
                // The command's whole definition would be of no use in the log. A command registered earlier still answers.
                await log.WriteLineAsync("WARNING: the /botname command was not registered, because preview mode (CHORDLY_PREVIEW) is on.");
            }

            _gateway = gateways.Create(settings.RequireToken(), presence);
            _gateway.InteractionCreate += OnInteraction;
            await _gateway.StartAsync(cancellationToken: cancellationToken);
            if (link is not null)
            {
                link.Client = _gateway;
            }

            await log.WriteLineAsync(registered
                ? "The /botname command is registered and listening (gateway, no intents)."
                : "Listening for the /botname command (gateway, no intents).");

            if (settings.Commands.EnforceIdentity)
            {
                var applied = await identity.EnforceAsync(log.WriteLineAsync, cancellationToken);
                await log.WriteLineAsync($"Restored the stored bot identity in {applied} server(s).");
            }
        }
        catch (Exception ex) when (ex is RestException or HttpRequestException or InvalidOperationException or OperationCanceledException { })
        {
            // The MCP tools do not depend on the command, so a failure here is reported and the server carries on.
            var detail = ex is RestException rest ? DiscordErrors.Describe(rest) : ex.Message;
            await log.WriteLineAsync($"WARNING: the /botname command could not be started: {detail}");
        }
    }

    /// <summary>Stops listening for the command and closes the gateway connection.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_gateway is { } gateway)
        {
            _gateway = null;
            if (link is not null)
            {
                link.Client = null;
            }

            gateway.InteractionCreate -= OnInteraction;
            await GatewayFactory.CloseAsync(gateway, cancellationToken);
        }
    }

    /// <summary>Stops the service when it is disposed.</summary>
    public async ValueTask DisposeAsync() => await StopAsync(CancellationToken.None);

    /// <summary>Receives every interaction from the gateway and hands a <c>/botname</c> command to its own task so the gateway loop is never held up.</summary>
    /// <param name="interaction">The interaction Discord sent.</param>
    private ValueTask OnInteraction(Interaction interaction)
    {
        // Answered on its own task so the gateway loop is never held up by a slow Discord call.
        if (interaction is SlashCommandInteraction { Data.Name: BotNameCommand.Name } slash)
        {
            _ = HandleAsync(slash);
        }

        return default;
    }

    /// <summary>Answers one <c>/botname</c> use: first with a private "thinking" reply within Discord's three seconds, then with the result.</summary>
    /// <param name="interaction">The slash command that was used.</param>
    private async Task HandleAsync(SlashCommandInteraction interaction)
    {
        try
        {
            // The first answer must reach Discord within three seconds, so it comes before any work.
            await interaction.SendResponseAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

            var reply = await ReplyAsync(interaction);
            await rest.ModifyInteractionResponseAsync(interaction.ApplicationId, interaction.Token, m => m.WithContent(reply).WithAllowedMentions(AllowedMentionsProperties.None));
        }
        catch (Exception ex) when (ex is RestException or HttpRequestException or OperationCanceledException)
        {
            await log.WriteLineAsync($"WARNING: could not answer /botname: {ex.Message}");
        }
    }

    /// <summary>Works out the text to answer with, checking the command was used in a server and by someone allowed to.</summary>
    /// <param name="interaction">The slash command that was used.</param>
    /// <returns>The reply text.</returns>
    private async Task<string> ReplyAsync(SlashCommandInteraction interaction)
    {
        if (interaction.GuildId is not { } guild || interaction.User is not GuildInteractionUser member)
        {
            return "This command only works inside a server.";
        }

        var sub = interaction.Data.Options.Count > 0 ? interaction.Data.Options[0] : null;
        if (sub is null)
        {
            return "Choose set, reset, show or bio.";
        }

        var value = sub.Options is { Count: > 0 } ? sub.Options[0].Value : null;
        return await command.RunAsync(new GuildId(guild), member.Permissions, member.Username, new UserId(member.Id), sub.Name, value, CancellationToken.None);
    }
}
