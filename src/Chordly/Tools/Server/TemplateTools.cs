using System.ComponentModel;
using Chordly.Access;
using Chordly.Common;
using Chordly.Server;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Server;

/// <summary>Server templates: save, update and delete.</summary>
[McpServerToolType]
[ToolGroup("Server")]
public sealed class TemplateTools(RestClient rest, GuildResolver guilds)
{
    /// <summary>
    /// Create a server template (leave code out and give name), change one (give code and name or description) or update it from the
    /// server's current state (give code and sync true). A server has at most one template. get_server with include templates lists them
    /// </summary>
    /// <param name="code">Code of the template to edit or sync. Leave out to create one</param>
    /// <param name="guildId">Discord server ID (optional when a default server is configured)</param>
    /// <param name="name">Template name (1-100 characters; required when creating)</param>
    /// <param name="description">Template description (up to 120 characters)</param>
    /// <param name="sync">Copy the server's current channels, roles and settings into the template</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "save_template", Title = "Create, edit or sync server template", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ManageGuild, When = "Creating and syncing also need the bot to view every channel of the server")]
    [Description("Create a server template (leave code out and give name), change one (give code and name or description) or update it from the server's current state (give code and sync true). A server has at most one template. get_server with include templates lists them")]
    public async Task<string> SaveTemplate(
        [Description("Code of the template to edit or sync. Leave out to create one")] string? code = null,
        [Description("Discord server ID (optional when a default server is configured)")] string? guildId = null,
        [Description("Template name (1-100 characters; required when creating)")] string? name = null,
        [Description("Template description (up to 120 characters)")] string? description = null,
        [Description("Copy the server's current channels, roles and settings into the template")] bool sync = false,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        if (name is not null)
        {
            ToolArguments.Range(name.Trim().Length, 1, 100, "name length");
        }

        if (description is { Length: > 120 })
        {
            throw new McpException($"description is {description.Length} characters; Discord allows at most 120.");
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            ToolArguments.RequireText(name, nameof(name));
            var created = await DiscordErrors.RunAsync(() => rest.CreateGuildTemplateAsync(
                guild.Value, new GuildTemplateProperties(name.Trim()) { Description = description }, cancellationToken: cancellationToken),
                refusedNote: DiscordErrors.TemplateAccessNote);
            return $"Created template **{created.Name}** (code {created.Code}). Link: https://discord.new/{created.Code}";
        }

        var templateCode = TemplateCodes.Parse(code);
        if (name is null && description is null && !sync)
        {
            throw new McpException("Nothing to change: give name, description or sync.");
        }

        // The change and the sync are reported apart: only a sync needs every channel, and a refused one leaves the change saved.
        GuildTemplate? template = null;
        if (name is not null || description is not null)
        {
            template = await DiscordErrors.RunAsync(() => rest.ModifyGuildTemplateAsync(
                guild.Value,
                templateCode,
                options =>
                {
                    options.Name = name?.Trim();
                    options.Description = description;
                },
                cancellationToken: cancellationToken));
        }

        if (sync)
        {
            var saved = template is not null;
            try
            {
                template = await DiscordErrors.RunAsync(
                    () => rest.SyncGuildTemplateAsync(guild.Value, templateCode, cancellationToken: cancellationToken),
                    refusedNote: DiscordErrors.TemplateAccessNote);
            }
            catch (McpException failed) when (saved)
            {
                throw new McpException(failed.Message + " The change to the name or description was saved.", failed.InnerException);
            }
        }

        if (template is null)
        {
            throw new InvalidOperationException("Neither a change nor a sync was asked for.");
        }

        return $"Updated template **{template.Name}** (code {template.Code}){(sync ? ", synced with the server" : string.Empty)}.";
    }

    /// <summary>
    /// Delete a server template. Its link stops working; the server itself is not affected
    /// </summary>
    /// <param name="code">Code of the template to delete</param>
    /// <param name="guildId">Discord server ID (optional when a default server is configured)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "delete_template", Title = "Delete server template", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ManageGuild)]
    [Description("Delete a server template. Its link stops working; the server itself is not affected")]
    public async Task<string> DeleteTemplate(
        [Description("Code of the template to delete")] string code,
        [Description("Discord server ID (optional when a default server is configured)")] string? guildId = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        ToolArguments.RequireText(code, nameof(code));
        var templateCode = TemplateCodes.Parse(code);
        var deleted = await DiscordErrors.RunAsync(() => rest.DeleteGuildTemplateAsync(guild.Value, templateCode, cancellationToken: cancellationToken));
        return $"Deleted template **{deleted.Name}** (code {deleted.Code}).";
    }
}
