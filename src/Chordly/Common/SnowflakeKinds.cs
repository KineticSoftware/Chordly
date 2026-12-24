namespace Chordly.Common;

/// <summary>Marks what a <see cref="Snowflake{TKind}"/> names. The markers hold nothing; only their types matter.</summary>
public interface ISnowflakeKind;

/// <summary>A server.</summary>
public readonly struct GuildKind : ISnowflakeKind;

/// <summary>A channel, thread, forum post or category.</summary>
public readonly struct ChannelKind : ISnowflakeKind;

/// <summary>A user or server member, bots included.</summary>
public readonly struct UserKind : ISnowflakeKind;

/// <summary>A role.</summary>
public readonly struct RoleKind : ISnowflakeKind;

/// <summary>A message.</summary>
public readonly struct MessageKind : ISnowflakeKind;

/// <summary>A custom emoji.</summary>
public readonly struct EmojiKind : ISnowflakeKind;

/// <summary>A sticker.</summary>
public readonly struct StickerKind : ISnowflakeKind;

/// <summary>A soundboard sound.</summary>
public readonly struct SoundKind : ISnowflakeKind;

/// <summary>A scheduled event.</summary>
public readonly struct EventKind : ISnowflakeKind;

/// <summary>One changed or cancelled occurrence of a repeating event.</summary>
public readonly struct EventExceptionKind : ISnowflakeKind;

/// <summary>A webhook.</summary>
public readonly struct WebhookKind : ISnowflakeKind;
