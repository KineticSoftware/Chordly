using NetCord;

namespace Chordly.Access;

/// <summary>
/// Declares the exact Discord permissions a tool needs. This is the single source of truth for
/// <c>docs/PERMISSIONS.md</c>, the <c>--print-invite</c> command and the hint shown when Discord answers 403.
/// Every tool must carry it (a unit test enforces this); use no argument for tools that need no permission.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class RequiresDiscordPermissionsAttribute(Permissions required = 0) : Attribute
{
    /// <summary>Permissions the bot always needs for this tool.</summary>
    public Permissions Required { get; } = required;

    /// <summary>Permissions that are needed only for some uses (see <see cref="When"/>).</summary>
    public Permissions Optional { get; init; }

    /// <summary>Plain-language note on when the optional permissions apply, or on other conditions.</summary>
    public string? When { get; init; }
}
