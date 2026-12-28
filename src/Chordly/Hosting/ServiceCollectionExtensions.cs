using Chordly.Access;
using Chordly.Channels;
using Chordly.Common;
using Chordly.Configuration;
using Chordly.Hosting.Filters;
using Chordly.Hosting.Logging;
using Chordly.Hosting.Settings;
using Chordly.Identity;
using Chordly.Messages;
using Chordly.Presence;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NetCord.Gateway;
using NetCord.Hosting.Rest;
using NetCord.Rest;

namespace Chordly.Hosting;

internal static class ServiceCollectionExtensions
{
    /// <summary>The server instructions for a configuration: the fixed text plus the persona when one is on.</summary>
    /// <param name="configuration">The server's configuration.</param>
    /// <returns>The instructions text.</returns>
    internal static string InstructionsFor(IConfiguration configuration)
        => ServerPersona.Instructions(configuration.GetSection($"{ChordlyOptions.SectionName}:Persona").Get<PersonaOptions>() ?? new PersonaOptions());

    /// <summary>Registers Discord REST access, options and shared services (transport-independent).</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddChordlyCore(this IServiceCollection services)
    {
        services.AddOptions<ChordlyOptions>()
            .BindConfiguration(ChordlyOptions.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<ChordlyOptions>, ChordlyOptionsValidator>();

        // With a server list or a direct message limit, every request to Discord goes through the guard; in preview mode, through
        // the preview handler behind it.
        services.AddDiscordRest((options, provider) =>
        {
            var policy = provider.GetRequiredService<AccessPolicy>();
            var preview = provider.GetRequiredService<IOptions<ChordlyOptions>>().Value.Preview;
            if (preview || policy.Restricts)
            {
                IRestRequestHandler handler = new RestRequestHandler();
                options.RequestHandler = GuardedRequestHandler.Wrap(preview ? new PreviewRequestHandler(handler) : handler, policy);
            }
        });
        return services.AddDiscordToolServices();
    }

    /// <summary>
    /// Starts the gateway connection for <c>/botname</c> when <c>Discord:Commands:Enabled</c> is on; otherwise adds nothing, so a
    /// server that does not use the command opens no gateway connection at all.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The server's configuration.</param>
    /// <param name="transport">The transport in use.</param>
    /// <param name="log">Where the services write their console messages.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddBotNameCommand(this IServiceCollection services, IConfiguration configuration, TransportKind transport, TextWriter log)
    {
        services.TryAddSingleton<GatewayFactory>();
        var presence = configuration.GetSection($"{ChordlyOptions.SectionName}:Presence").Get<PresenceOptions>() ?? new PresenceOptions();
        PresenceProperties? presenceProperties = null;
        if (presence.Enabled)
        {
            PresenceService.TryBuild(presence, out presenceProperties, out _);
            services.AddSingleton<PresenceLink>();
            if (presenceProperties is not null && !PresenceService.HasFixedText(presence))
            {
                // No fixed text: the status follows what the bot is doing.
                var status = PresenceService.StatusOf(presence);
                services.AddHostedService(sp => new PresenceUpdater(sp.GetRequiredService<PresenceActivity>(), sp.GetRequiredService<PresenceLink>(), status, TimeSpan.FromSeconds(presence.HoldSeconds), sp.GetRequiredService<ILogger<PresenceUpdater>>()));
            }
        }

        if (!configuration.GetValue<bool>($"{ChordlyOptions.SectionName}:Commands:Enabled"))
        {
            // No command, so the only reason for a gateway connection is the presence.
            return presenceProperties is null
                ? services
                : services
                    .AddSingleton(log)
                    .AddSingleton(sp => new PresenceService(sp.GetRequiredService<IOptions<ChordlyOptions>>(), presenceProperties, sp.GetRequiredService<PresenceLink>(), log, sp.GetRequiredService<GatewayFactory>()))
                    .AddHostedService(sp => sp.GetRequiredService<PresenceService>());
        }

        if (transport == TransportKind.Stdio)
        {
            log.WriteLine("WARNING: /botname is enabled on the stdio transport. The command only answers while this process is running, " +
                          "which for stdio is only while a client has it open. Use --transport http for a server that stays up.");
        }

        return services
            .AddSingleton(log)
            .AddSingleton(sp => presenceProperties is null
                ? ActivatorUtilities.CreateInstance<BotNameService>(sp)
                : ActivatorUtilities.CreateInstance<BotNameService>(sp, presenceProperties))
            .AddHostedService(sp => sp.GetRequiredService<BotNameService>());
    }

    /// <summary>Registers the MCP server with its instructions and every tool; the caller adds the transport. The benchmarks use this too, so they measure the real wiring.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The server's configuration.</param>
    /// <returns>The MCP server builder.</returns>
    internal static IMcpServerBuilder AddChordlyMcpServer(this IServiceCollection services, IConfiguration configuration)
    {
        // Built here, once: over HTTP the callback runs for every request, and the persona is a file.
        var instructions = InstructionsFor(configuration);
        return services
            .AddMcpServer(options => options.ServerInstructions = instructions)
            .WithDiscordTools();
    }

    /// <summary>Adds every tool, with the operator's tool filter and the per-call time limit. Tests use this too, so they run the real wiring.</summary>
    /// <param name="builder">The MCP server builder.</param>
    /// <returns>The same builder.</returns>
    internal static IMcpServerBuilder WithDiscordTools(this IMcpServerBuilder builder)
        => builder
            .WithToolsFromAssembly(typeof(ServiceCollectionExtensions).Assembly)
            .WithDiscordCallLog()
            .WithDiscordPresenceActivity()
            .WithDiscordToolFilter()
            .WithDiscordConfirmation()
            .WithDiscordProgress()
            .WithDiscordCallLimits()
            .WithDiscordBindingMessages();

    /// <summary>The services the tools take in their constructors. Tests register these too, so a new one cannot be forgotten there.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    internal static IServiceCollection AddDiscordToolServices(this IServiceCollection services)
    {
        services.AddSingleton(sp => AccessPolicy.TryCreate(sp.GetRequiredService<IOptions<ChordlyOptions>>().Value, out var policy, out var problem)
            ? policy
            : throw new OptionsValidationException(Options.DefaultName, typeof(ChordlyOptions), [problem]));
        services.AddSingleton<GuildResolver>();
        services.AddSingleton<BotUser>();
        services.AddSingleton<IdentityStore>();
        services.AddSingleton<IdentityService>();
        services.AddSingleton<BotNameCommand>();
        services.AddSingleton<MessageContentGate>();
        services.AddSingleton<ChannelServers>();
        services.AddSingleton<PresenceActivity>();
        services.AddSingleton(sp => new ToolFilter(sp.GetRequiredService<IOptions<ChordlyOptions>>().Value.Tools));
        return services;
    }
}
