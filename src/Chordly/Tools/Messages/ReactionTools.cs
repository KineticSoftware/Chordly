using System.ComponentModel;
using System.Globalization;
using Chordly.Access;
using Chordly.Common;
using Chordly.Emojis;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Messages;

/// <summary>Adding, removing and listing the reactions on a message.</summary>
[McpServerToolType]
[ToolGroup("Messages")]
public sealed class ReactionTools(RestClient rest)
{
    /// <summary>
    /// Add a reaction (emoji) to a message. Use a Unicode emoji, or a custom server emoji as name:id
    /// </summary>
    /// <param name="channelId">Discord channel ID</param>
    /// <param name="messageId">Discord message ID</param>
    /// <param name="emoji">Emoji: a Unicode character, or name:id for a custom emoji</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "add_reaction", Title = "Add reaction", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = true)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.ReadMessageHistory | Permissions.AddReactions, Optional = Permissions.UseExternalEmojis, When = "Add Reactions is needed only for an emoji that is not on the message yet; Use External Emojis for a custom emoji from another server")]
    [Description("Add a reaction (emoji) to a message. Use a Unicode emoji, or a custom server emoji as name:id")]
    public async Task<string> AddReaction(
        [Description("Discord channel ID")] string channelId,
        [Description("Discord message ID")] string messageId,
        [Description("Emoji: a Unicode character, or name:id for a custom emoji")] string emoji,
        CancellationToken cancellationToken = default)
    {
        var channel = ChannelId.Require(channelId, nameof(channelId));
        var message = MessageId.Require(messageId, nameof(messageId));
        var parsed = EmojiParser.Parse(emoji);

        await DiscordErrors.RunAsync(() => rest.AddMessageReactionAsync(channel.Value, message.Value, parsed, cancellationToken: cancellationToken));
        return $"Added reaction {emoji.Trim()} to message {message.ToString(CultureInfo.InvariantCulture)}.";
    }

    /// <summary>
    /// Remove reactions from a message. scope: own (default; the bot's own reaction), user (one user's reaction, needs userId), emoji
    /// (everyone's reactions with this emoji), all (every reaction on the message; leave emoji out)
    /// </summary>
    /// <param name="channelId">Discord channel ID</param>
    /// <param name="messageId">Discord message ID</param>
    /// <param name="emoji">Emoji: a Unicode character, or name:id for a custom emoji (not for scope all)</param>
    /// <param name="scope">own, user, emoji or all (default own)</param>
    /// <param name="userId">Discord user ID, for scope user</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "remove_reaction", Title = "Remove reactions", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = true)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.ReadMessageHistory, Optional = Permissions.ManageMessages, When = "Manage Messages is needed to remove other people's reactions (scopes user, emoji and all)")]
    [Description("Remove reactions from a message. scope: own (default; the bot's own reaction), user (one user's reaction, needs userId), emoji (everyone's reactions with this emoji), all (every reaction on the message; leave emoji out)")]
    public async Task<string> RemoveReaction(
        [Description("Discord channel ID")] string channelId,
        [Description("Discord message ID")] string messageId,
        [Description("Emoji: a Unicode character, or name:id for a custom emoji (not for scope all)")] string? emoji = null,
        [Description("own, user, emoji or all (default own)")] string scope = "own",
        [Description("Discord user ID, for scope user")] string? userId = null,
        CancellationToken cancellationToken = default)
    {
        var channel = ChannelId.Require(channelId, nameof(channelId));
        var message = MessageId.Require(messageId, nameof(messageId));
        var mode = (scope ?? "own").Trim().ToLowerInvariant();
        var shown = message.ToString(CultureInfo.InvariantCulture);

        switch (mode)
        {
            case "own":
                var own = EmojiParser.Parse(emoji);
                await DiscordErrors.RunAsync(() => rest.DeleteCurrentUserMessageReactionAsync(channel.Value, message.Value, own, cancellationToken: cancellationToken));
                return $"Removed the bot's reaction {emoji.Trim()} from message {shown}.";
            case "user":
                var user = UserId.Require(userId, nameof(userId));
                var theirs = EmojiParser.Parse(emoji);
                await DiscordErrors.RunAsync(() => rest.DeleteUserMessageReactionAsync(channel.Value, message.Value, theirs, user.Value, cancellationToken: cancellationToken));
                return $"Removed {emoji.Trim()} by user {user.ToString(CultureInfo.InvariantCulture)} from message {shown}.";
            case "emoji":
                var every = EmojiParser.Parse(emoji);
                await DiscordErrors.RunAsync(() => rest.DeleteAllMessageReactionsForEmojiAsync(channel.Value, message.Value, every, cancellationToken: cancellationToken));
                return $"Removed every {emoji.Trim()} reaction from message {shown}.";
            case "all":
                await DiscordErrors.RunAsync(() => rest.DeleteAllMessageReactionsAsync(channel.Value, message.Value, cancellationToken: cancellationToken));
                return $"Removed all reactions from message {shown}.";
            default:
                throw new McpException("scope must be own, user, emoji or all.");
        }
    }

    /// <summary>
    /// List who reacted to a message with a given emoji: with a normal reaction (the default) or a super reaction
    /// </summary>
    /// <param name="channelId">Discord channel ID</param>
    /// <param name="messageId">Discord message ID</param>
    /// <param name="emoji">Emoji: a Unicode character, or name:id for a custom emoji</param>
    /// <param name="count">Maximum users to return (1-100, default 25)</param>
    /// <param name="type">normal (the default) or super: which kind of reaction to list</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "get_reactions", Title = "Get reactions", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.ReadMessageHistory)]
    [Description("List who reacted to a message with a given emoji: with a normal reaction (the default) or a super reaction (type)")]
    public async Task<string> GetReactions(
        [Description("Discord channel ID")] string channelId,
        [Description("Discord message ID")] string messageId,
        [Description("Emoji: a Unicode character, or name:id for a custom emoji")] string emoji,
        [Description("Maximum users to return (1-100, default 25)")] int count = 25,
        [Description("normal (the default) or super: which kind of reaction to list")] string? type = null,
        CancellationToken cancellationToken = default)
    {
        var channel = ChannelId.Require(channelId, nameof(channelId));
        var message = MessageId.Require(messageId, nameof(messageId));
        var parsed = EmojiParser.Parse(emoji);
        ToolArguments.Range(count, 1, 100, nameof(count));
        var kind = type is null ? ReactionType.Normal : ToolArguments.Choice(type, nameof(type), ("normal", ReactionType.Normal), ("super", ReactionType.Burst), ("burst", ReactionType.Burst));
        var label = kind == ReactionType.Burst ? "users who sent a super reaction with" : "users who reacted with";

        var users = await DiscordErrors.RunAsync(async () => await rest.GetMessageReactionsAsync(channel.Value, message.Value, parsed, new MessageReactionsPaginationProperties { Type = kind }).Take(count).ToListAsync(cancellationToken));
        return users.Count == 0
            ? $"Nobody reacted with {emoji.Trim()}{(kind == ReactionType.Burst ? " as a super reaction" : string.Empty)}."
            : ListText.Build($"{label} {emoji.Trim()}", users.Count, users, static (sb, u) => sb.Append("- ").Append(u.Username).Append(" (ID: ").Append(u.Id).Append(')'));
    }
}
