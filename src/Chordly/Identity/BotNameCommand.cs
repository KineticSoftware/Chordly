using Chordly.Access;
using System.Globalization;
using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Identity;

/// <summary>
/// The <c>/botname</c> slash command: <c>set</c>, <c>reset</c>, <c>show</c> and <c>bio</c>. This class holds the rules and
/// the effects (so they can be tested without a gateway); <c>BotNameService</c> only moves interactions in and out.
/// </summary>
public sealed class BotNameCommand(RestClient rest, IdentityService identity, IdentityStore store, AccessPolicy access)
{
    public const string Name = "botname";
    public const string SetName = "set";
    public const string ResetName = "reset";
    public const string ShowName = "show";
    public const string BioName = "bio";
    public const string NameOption = "name";
    public const string TextOption = "text";

    /// <summary>The permission that may use the command. Discord's own setting (which a server admin can loosen) is not relied on.</summary>
    public const Permissions Required = Permissions.ManageGuild;

    /// <summary>The slash command as registered with Discord: <c>/botname</c> with its sub-commands.</summary>
    /// <returns>The command definition.</returns>
    public static SlashCommandProperties Definition() => new(Name, "Change how this bot is named in this server")
    {
        DefaultGuildPermissions = Required,
        Contexts = [InteractionContextType.Guild],
        IntegrationTypes = [ApplicationIntegrationType.GuildInstall],
        Options =
        [
            new(ApplicationCommandOptionType.SubCommand, SetName, "Give the bot a new name in this server")
            {
                Options = [new(ApplicationCommandOptionType.String, NameOption, "The new name (1 to 32 characters)") { Required = true, MinLength = 1, MaxLength = IdentityService.MaxNicknameLength }],
            },
            new(ApplicationCommandOptionType.SubCommand, ResetName, "Go back to the bot's own name in this server"),
            new(ApplicationCommandOptionType.SubCommand, ShowName, "Show the bot's current name and what is remembered"),
            new(ApplicationCommandOptionType.SubCommand, BioName, "Set the bot's profile bio in this server (leave the text out to clear it)")
            {
                Options = [new(ApplicationCommandOptionType.String, TextOption, "The bio (up to 190 characters)") { Required = false, MaxLength = IdentityService.MaxBioLength }],
            },
        ],
    };

    /// <summary>True when the member who ran the command may use it. Administrators hold every permission bit in an interaction, but are named anyway.</summary>
    /// <param name="invoker">The invoker's permissions in the server.</param>
    /// <returns>True when the invoker holds Manage Server or Administrator.</returns>
    public static bool IsAllowed(Permissions invoker) => invoker.HasFlag(Required) || invoker.HasFlag(Permissions.Administrator);

    /// <summary>
    /// Runs one command and returns the reply to show the invoker. Never throws for a Discord or validation problem: those
    /// become the reply text, because the invoker has nowhere else to see them.
    /// </summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="invoker">The invoker's permissions in the server.</param>
    /// <param name="invokerName">The invoker's name, written to the audit log reason.</param>
    /// <param name="invokerId">The invoker's user ID.</param>
    /// <param name="subcommand"><c>set</c>, <c>reset</c>, <c>show</c> or <c>bio</c>.</param>
    /// <param name="value">The new name or bio, when the sub-command takes one.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text to show the invoker.</returns>
    public async Task<string> RunAsync(ulong guild, Permissions invoker, string invokerName, ulong invokerId, string subcommand, string? value, CancellationToken cancellationToken)
    {
        if (!access.AllowsServer(guild))
        {
            return "I am not set up to act in this server.";
        }

        if (!IsAllowed(invoker))
        {
            return "You need the Manage Server permission to change how the bot is named.";
        }

        var reason = $"/botname {subcommand} by {Clean(invokerName)} ({invokerId.ToString(CultureInfo.InvariantCulture)})";
        try
        {
            return subcommand switch
            {
                SetName => await SetAsync(guild, value, reason, cancellationToken),
                ResetName => await ResetAsync(guild, reason, cancellationToken),
                ShowName => await ShowAsync(guild, cancellationToken),
                BioName => await BioAsync(guild, value, reason, cancellationToken),
                _ => "That sub-command is not known.",
            };
        }
        catch (McpException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>Sets the bot's nickname in the server.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="value">The requested name.</param>
    /// <param name="reason">Reason for the audit log.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The reply text.</returns>
    private async Task<string> SetAsync(ulong guild, string? value, string reason, CancellationToken cancellationToken)
    {
        var nickname = IdentityService.ValidateNickname(value);
        if (nickname.Length == 0)
        {
            return "Give the new name, or use /botname reset to go back to the bot's own name.";
        }

        var (shown, remembered) = await identity.SetNicknameAsync(guild, nickname, reason, cancellationToken);
        return $"The bot is now called **{Escape(shown ?? nickname)}** in this server.{(remembered ? string.Empty : NotSaved)}";
    }

    /// <summary>Gives the bot its own name back in the server.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="reason">Reason for the audit log.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The reply text.</returns>
    private async Task<string> ResetAsync(ulong guild, string reason, CancellationToken cancellationToken)
    {
        var remembered = await identity.ResetAsync(guild, reason, cancellationToken);
        return $"The bot shows its own name again in this server.{(remembered ? string.Empty : NotSaved)}";
    }

    /// <summary>Sets or clears the bot's bio in the server.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="value">The requested bio; empty clears it.</param>
    /// <param name="reason">Reason for the audit log.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The reply text.</returns>
    private async Task<string> BioAsync(ulong guild, string? value, string reason, CancellationToken cancellationToken)
    {
        var bio = IdentityService.ValidateBio(value);
        var remembered = await identity.SetBioAsync(guild, bio, reason, cancellationToken);
        return (bio.Length == 0 ? "The bot's bio was cleared in this server." : "The bot's bio was updated in this server.") + (remembered ? string.Empty : NotSaved);
    }

    /// <summary>Describes how the bot is named in the server and what is remembered for it.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The reply text.</returns>
    private async Task<string> ShowAsync(ulong guild, CancellationToken cancellationToken)
    {
        var me = await DiscordErrors.RunAsync(() => rest.GetCurrentUserAsync(cancellationToken: cancellationToken), "EditBotIdentity");
        var member = await DiscordErrors.RunAsync(() => rest.GetGuildUserAsync(guild, me.Id, cancellationToken: cancellationToken), "EditBotIdentity");
        var kept = store.Get(guild);

        return $"Shown as **{Escape(member.Nickname ?? me.GlobalName ?? me.Username)}** in this server" +
               (member.Nickname is null ? " (its own name)." : ".") +
               (kept is null
                   ? " Nothing is remembered for this server."
                   : $" Remembered: name {(kept.Nickname is null ? "none" : $"**{Escape(kept.Nickname)}**")}, bio {(kept.Bio is null ? "none" : "set")}.");
    }

    private const string NotSaved = " It could not be saved, so a restart will not bring this name back (the server's data folder is not writable).";

    /// <summary>Audit-log reasons are a header: keep one line and drop anything that is not plain text.</summary>
    /// <param name="name">The name to shorten.</param>
    /// <returns>The name on one line, cut to 60 characters.</returns>
    private static string Clean(string name)
    {
        var line = name.ReplaceLineEndings(" ");
        return line.Length > 60 ? line[..60] : line;
    }

    /// <summary>Stops a name from turning into markdown or a mention when it is echoed back.</summary>
    /// <param name="text">The text to echo back.</param>
    /// <returns>The text with markdown characters escaped.</returns>
    private static string Escape(string text)
        => text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("*", "\\*", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal)
            .Replace("`", "\\`", StringComparison.Ordinal)
            .Replace("~", "\\~", StringComparison.Ordinal)
            .Replace("|", "\\|", StringComparison.Ordinal)
            .Replace("@", "@​", StringComparison.Ordinal)
            .Replace("<", "\\<", StringComparison.Ordinal);
}
