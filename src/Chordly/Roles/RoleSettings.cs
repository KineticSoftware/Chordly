using System.Text;
using System.Text.Json.Nodes;
using Chordly.Access;
using Chordly.Common;
using Chordly.Images;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Roles;

/// <summary>
/// What one <c>save_role</c> call asks a role to be. <see cref="ReadAsync"/> checks it; <see cref="CreateAsync"/> and
/// <see cref="ModifyAsync"/> send it.
/// </summary>
internal sealed record RoleSettings
{
    /// <summary>The name, or null to leave it.</summary>
    public string? Name { get; private init; }

    /// <summary>The main colour, or null.</summary>
    public int? Color { get; private init; }

    /// <summary>The second colour of a gradient, or null.</summary>
    public int? SecondaryColor { get; private init; }

    /// <summary>The third colour of a holographic style, or null.</summary>
    public int? TertiaryColor { get; private init; }

    /// <summary>The role picture, or null.</summary>
    public ImageProperties? Picture { get; private init; }

    /// <summary>The emoji beside the role, or null.</summary>
    public string? Emoji { get; private init; }

    /// <summary>Whether the picture is to be taken away.</summary>
    public bool ClearPicture { get; private init; }

    /// <summary>Whether the emoji is to be taken away.</summary>
    public bool ClearEmoji { get; private init; }

    /// <summary>Whether the role is listed separately, or null.</summary>
    public bool? Hoist { get; private init; }

    /// <summary>Whether anyone can mention the role, or null.</summary>
    public bool? Mentionable { get; private init; }

    /// <summary>The permissions, or null.</summary>
    public Permissions? Permissions { get; private init; }

    /// <summary>Whether the call gives nothing that an edit could change.</summary>
    public bool ChangesNothing => !Removes && !Modifies;

    /// <summary>Whether something is to be taken away, which NetCord cannot say.</summary>
    private bool Removes => ClearPicture || ClearEmoji;

    /// <summary>Whether something is to be set.</summary>
    private bool Modifies
        => Name is not null || Color is not null || SecondaryColor is not null || TertiaryColor is not null || Picture is not null || Emoji is not null
            || Hoist is not null || Mentionable is not null || Permissions is not null;

    /// <summary>Checks the arguments of a role, loading its picture when one is given.</summary>
    /// <param name="name">The name, or null.</param>
    /// <param name="color">The main colour, or null.</param>
    /// <param name="secondaryColor">The second colour, or null.</param>
    /// <param name="tertiaryColor">The third colour, or null.</param>
    /// <param name="icon">The picture as base64 or a data URI, empty to remove it, or null.</param>
    /// <param name="iconUrl">The picture's https address, empty to remove it, or null.</param>
    /// <param name="unicodeEmoji">The emoji, empty to remove it, or null.</param>
    /// <param name="hoist">Listed separately, or null.</param>
    /// <param name="mentionable">Mentionable, or null.</param>
    /// <param name="permissionNames">Permissions as names, or null.</param>
    /// <param name="permissions">Permissions as a bitfield, or null.</param>
    /// <param name="cancellationToken">Cancels loading the picture.</param>
    /// <returns>The settings.</returns>
    public static async Task<RoleSettings> ReadAsync(
        string? name, int? color, int? secondaryColor, int? tertiaryColor, string? icon, string? iconUrl, string? unicodeEmoji, bool? hoist, bool? mentionable,
        string? permissionNames, string? permissions, CancellationToken cancellationToken)
    {
        var bits = RefuseAdministrator(PermissionNames.Combine(permissions, nameof(permissions), permissionNames, nameof(permissionNames)));
        var rgb = RgbOf(color, nameof(color));
        var second = RgbOf(secondaryColor, nameof(secondaryColor));
        var third = RgbOf(tertiaryColor, nameof(tertiaryColor));

        var emoji = RoleEmoji(unicodeEmoji);
        var hasPicture = !string.IsNullOrWhiteSpace(icon) || !string.IsNullOrWhiteSpace(iconUrl);
        if (hasPicture && emoji is not null)
        {
            throw new McpException("A role has a picture (icon) or an emoji (unicodeEmoji), not both.");
        }

        var picture = hasPicture ? await LoadIconAsync(icon, iconUrl, cancellationToken) : (ImageProperties?)null;
        if (name is not null)
        {
            ToolArguments.RequireText(name, nameof(name));
        }

        return new()
        {
            Name = name?.Trim(),
            Color = rgb,
            SecondaryColor = second,
            TertiaryColor = third,
            Picture = picture,
            Emoji = emoji,

            // An empty value (and no picture given) takes the picture or emoji away.
            ClearPicture = !hasPicture && (icon is "" || iconUrl is ""),
            ClearEmoji = unicodeEmoji is "",
            Hoist = hoist,
            Mentionable = mentionable,
            Permissions = bits,
        };
    }

    /// <summary>Creates a role with these settings.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The new role.</returns>
    public Task<Role> CreateAsync(RestClient rest, GuildId guild, string? reason, CancellationToken cancellationToken)
        => rest.CreateGuildRoleAsync(
            guild.Value,
            new RoleProperties
            {
                Name = Name,
                Colors = BuildColors(Color, SecondaryColor, TertiaryColor, current: null),
                Hoist = Hoist,
                Icon = Picture,
                UnicodeIcon = Emoji,
                Mentionable = Mentionable,
                Permissions = Permissions,
            },
            ToolArguments.Reason(reason),
            cancellationToken);

    /// <summary>
    /// Changes a role to these settings. NetCord cannot send a null, so taking the picture or emoji away is a request of its own.
    /// </summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="role">ID of the role.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The role as it is now.</returns>
    public async Task<Role> ModifyAsync(RestClient rest, GuildId guild, RoleId role, string? reason, CancellationToken cancellationToken)
    {
        var current = await RoleLookup.FindAsync(rest, guild, role, cancellationToken);
        if (Removes)
        {
            var removal = new JsonObject();
            if (ClearPicture)
            {
                removal["icon"] = null;
            }

            if (ClearEmoji)
            {
                removal["unicode_emoji"] = null;
            }

            await RawRest.SendAsync(rest, HttpMethod.Patch, $"/guilds/{guild}/roles/{role}", removal, ToolArguments.Reason(reason), cancellationToken);
            if (!Modifies)
            {
                return await RoleLookup.FindAsync(rest, guild, role, cancellationToken);
            }
        }

        return await rest.ModifyGuildRoleAsync(guild.Value, role.Value, options => Fill(options, current.Colors), ToolArguments.Reason(reason), cancellationToken);
    }

    /// <summary>
    /// Builds the colours to send. Discord replaces the whole colours object, so a colour left out is carried over from the role being
    /// edited, and giving only a secondary or tertiary colour on an edit keeps the primary one.
    /// </summary>
    /// <param name="primary">The new main colour, or null.</param>
    /// <param name="secondary">The new second colour, or null.</param>
    /// <param name="tertiary">The new third colour, or null.</param>
    /// <param name="current">The role's colours now, or null when the role is being created.</param>
    /// <returns>The colours, or null when none were given.</returns>
    internal static RoleColorsProperties? BuildColors(int? primary, int? secondary, int? tertiary, RoleColors? current)
    {
        if (primary is null && secondary is null && tertiary is null)
        {
            return null;
        }

        var main = primary ?? current?.PrimaryColor.RawValue
            ?? throw new McpException("secondaryColor and tertiaryColor need color as well.");
        var second = secondary ?? current?.SecondaryColor?.RawValue;
        var third = tertiary ?? current?.TertiaryColor?.RawValue;
        return new RoleColorsProperties(new Color(main))
        {
            SecondaryColor = second is { } b ? new Color(b) : null,
            TertiaryColor = third is { } c ? new Color(c) : null,
        };
    }

    /// <summary>Checks a role emoji: one Unicode emoji, not a <c>:shortcode:</c> and not plain ASCII text.</summary>
    /// <param name="text">The text the tool was given, or null.</param>
    /// <returns>The trimmed emoji, or null when none was given or the text is empty (which removes the emoji).</returns>
    internal static string? RoleEmoji(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var emoji = text.Trim();
        if (emoji.Length is 0 or > 32 || Ascii.IsValid(emoji))
        {
            throw new McpException("unicodeEmoji must be one Unicode emoji such as 🦊, not text or a :shortcode:.");
        }

        return emoji;
    }

    /// <summary>The bot is never meant to hold Administrator, so it must not hand it out either (a hostile prompt could otherwise mint an admin role).</summary>
    /// <param name="bits">The permissions being given, or null.</param>
    /// <returns>The permissions unchanged.</returns>
    private static Permissions? RefuseAdministrator(Permissions? bits)
        => bits is { } value && value.HasFlag(NetCord.Permissions.Administrator)
            ? throw new McpException("Refusing to give a role the Administrator permission. Grant the specific permissions it needs instead.")
            : bits;

    /// <summary>Checks that a colour, when given, is a 24-bit RGB number.</summary>
    /// <param name="value">The colour number, or null.</param>
    /// <param name="name">The tool parameter name for the error message.</param>
    /// <returns>The colour.</returns>
    private static int? RgbOf(int? value, string name)
        => value is < 0 or > 0xFFFFFF ? throw new McpException($"{name} must be between 0 and 16777215 (0xFFFFFF).") : value;

    /// <summary>Loads the role picture from base64 or an https address, at most 256 KB.</summary>
    /// <param name="icon">The base64 or data-URI text, or null.</param>
    /// <param name="iconUrl">An https address, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The picture with its detected format.</returns>
    private static async Task<ImageProperties> LoadIconAsync(string? icon, string? iconUrl, CancellationToken cancellationToken)
    {
        var bytes = await RemoteImage.LoadBytesAsync(icon, iconUrl, handler: null, RemoteImage.MaxBytes, "role icons", cancellationToken, nameof(icon), nameof(iconUrl));
        try
        {
            return new ImageProperties(ImageLoader.Detect(bytes, "The role icon"), bytes);
        }
        catch (ArgumentException ex)
        {
            throw new McpException(ex.Message, ex);
        }
    }

    /// <summary>Puts the settings into the options of an edit; what is null is left as it is.</summary>
    /// <param name="options">The options of the edit.</param>
    /// <param name="colors">The role's colours now.</param>
    private void Fill(RoleOptions options, RoleColors colors)
    {
        options.Name = Name;
        options.Colors = BuildColors(Color, SecondaryColor, TertiaryColor, colors);
        options.Icon = Picture;
        options.UnicodeIcon = Emoji;
        options.Hoist = Hoist;
        options.Mentionable = Mentionable;
        options.Permissions = Permissions;
    }
}
