using Chordly.Access;
using Chordly.Common;
using Chordly.Configuration;
using Chordly.Hosting.Http;
using Chordly.Hosting.Logging;
using Chordly.Hosting.Settings;
using Chordly.Hosting.Setup;
using Chordly.Hosting;
using Chordly.Identity;
using Chordly.Invites;
using Microsoft.Extensions.Options;
using System.Text;
using NetCord.Rest;

// Every CHORDLY_ setting may also be given as an option (--discord-token-file for CHORDLY_DISCORD_TOKEN_FILE); an option wins.
var commandLine = CommandLineSettings.Parse(args);
if (commandLine.HelpRequested)
{
    commandLine.WriteHelp(Console.Out);
    return 0;
}

// These two answer even next to an option that is wrong.
if (commandLine.Has(CommandLineSettings.ShowVersionOption))
{
    Console.Out.WriteLine(BuildInfo.Text);
    return 0;
}

if (commandLine.Has(CommandLineSettings.PrintToolPermissionsOption))
{
    return PermissionDump.Run(Console.Out);
}

if (commandLine.Problem is { } badArguments)
{
    await Console.Error.WriteLineAsync($"ERROR: {badArguments}");
    return 2;
}

var settings = commandLine.Over(Environment.GetEnvironmentVariable);

// .NET ends the process with a stack trace on a content root that is not there, and reads a relative one from the program's folder.
if (commandLine.HostValue("contentRoot") is { } contentRoot && !Directory.Exists(Path.Combine(AppContext.BaseDirectory, contentRoot)))
{
    await Console.Error.WriteLineAsync("ERROR: --contentRoot does not name a folder.");
    return 2;
}

// What .NET's configuration reader is given, for the settings written in its own form (Discord__..., --Discord:...).
var hostArgs = commandLine.HostArguments;

// Before any command: a token in another setting would be repeated, printed or shown on Discord.
if ((MisplacedToken.Problem(commandLine, settings)
    ?? MisplacedToken.Problem(new ConfigurationBuilder().AddEnvironmentVariables().AddCommandLine(hostArgs).Build())) is { } misplaced)
{
    await Console.Error.WriteLineAsync($"ERROR: {misplaced}");
    return 2;
}

if (commandLine.Has(CommandLineSettings.HealthCheckOption))
{
    return await HealthCheck.RunAsync(commandLine, settings, Console.Error);
}

if (commandLine.Has(CommandLineSettings.PrintInviteOption))
{
    return InviteCommand.Run(commandLine.InviteRequest(), settings, Console.Out, Console.Error);
}

// The two commands below print names and values as they are, so they write UTF-8: a code page would turn an emoji into "??".
if (commandLine.Has(CommandLineSettings.ClientConfigOption) || commandLine.Has(CommandLineSettings.DoctorOption))
{
    Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
}

// Before the secret files are read: the settings are printed without ever seeing a token.
if (commandLine.Has(CommandLineSettings.ClientConfigOption))
{
    // Read the way the host reads them.
    var host = new ConfigurationBuilder().AddEnvironmentVariables().AddCommandLine(hostArgs).Build();
    return ClientConfigCommand.Run(commandLine, settings, host, Console.Out, Console.Error, OperatingSystem.IsWindows());
}

if (commandLine.Has(CommandLineSettings.DoctorOption))
{
    return await DoctorCommand.RunAsync(commandLine, settings, Console.Out, CancellationToken.None);
}

if (SecretFiles.Problem(settings) is { } secretProblem)
{
    await Console.Error.WriteLineAsync($"ERROR: {secretProblem}");
    return 2;
}

LaunchOptions launch;
try
{
    launch = LaunchOptions.Parse(commandLine, settings);
}
catch (ArgumentException ex)
{
    await Console.Error.WriteLineAsync($"ERROR: {ex.Message}");
    return 2;
}

return launch.Transport == TransportKind.Http
    ? await RunHttpAsync(hostArgs, launch, settings)
    : await RunStdioAsync(hostArgs, launch, settings);

static async Task<int> RunStdioAsync(string[] args, LaunchOptions launch, Func<string, string?> settings)
{
    var builder = Host.CreateApplicationBuilder(args);
    builder.Configuration.AddDiscordEnvironmentAliases(settings).AddDiscordLogDefaults();

    // Before anything reads the configuration: a setting of the wrong kind would otherwise end the process with a stack trace.
    if (SettingKinds.Problem(builder.Configuration) is { } kindProblem)
    {
        await Console.Error.WriteLineAsync($"ERROR: {kindProblem}");
        return 1;
    }

    // Again with everything the host read, such as appsettings.json and DOTNET_ variables.
    if (MisplacedToken.Problem(builder.Configuration) is { } tokenProblem)
    {
        await Console.Error.WriteLineAsync($"ERROR: {tokenProblem}");
        return 2;
    }

    // stdout carries the MCP protocol; every log line must go to stderr.
    builder.Logging.AddDiscordConsole(toStandardError: true);

    builder.Services.AddChordlyCore();
    builder.Services.AddBotNameCommand(builder.Configuration, TransportKind.Stdio, Console.Error);
    builder.Services
        .AddMcpServer(options => options.ServerInstructions = ServiceCollectionExtensions.InstructionsFor(builder.Configuration))
        .WithStdioServerTransport()
        .WithDiscordTools();

    using var host = builder.Build();
    return await VerifyAndRunAsync(host, launch, () => host.RunAsync());
}

static async Task<int> RunHttpAsync(string[] args, LaunchOptions launch, Func<string, string?> settings)
{
    var builder = WebApplication.CreateBuilder(args);
    builder.Configuration.AddDiscordEnvironmentAliases(settings).AddDiscordLogDefaults();
    if (SettingKinds.Problem(builder.Configuration) is { } kindProblem)
    {
        await Console.Error.WriteLineAsync($"ERROR: {kindProblem}");
        return 1;
    }

    // Again with everything the host read, such as appsettings.json and DOTNET_ variables.
    if (MisplacedToken.Problem(builder.Configuration) is { } tokenProblem)
    {
        await Console.Error.WriteLineAsync($"ERROR: {tokenProblem}");
        return 2;
    }

    builder.Logging.AddDiscordConsole(toStandardError: false);
    builder.WebHost.UseUrls(launch.HttpUrl);

    // The guard judges the listen addresses once, so it and the web server read one copy that a later edit to a settings file
    // cannot change. Reload stays on, which is what picks up a renewed certificate file.
    var kestrelSettings = new ConfigurationBuilder().AddInMemoryCollection(builder.Configuration.GetSection("Kestrel").AsEnumerable()).Build();
    builder.WebHost.ConfigureKestrel(kestrel => kestrel.Configure(kestrelSettings.GetSection("Kestrel"), reloadOnChange: true));

    builder.Services.AddChordlyCore();
    builder.Services.AddBotNameCommand(builder.Configuration, TransportKind.Http, Console.Error);
    builder.Services
        .AddMcpServer(options => options.ServerInstructions = ServiceCollectionExtensions.InstructionsFor(builder.Configuration))
        .WithHttpTransport(options => options.Stateless = true)
        .WithDiscordTools();

    await using var app = builder.Build();

    // Reading the options runs their validation; report a bad setting as a message, not as a crash.
    HttpAccessOptions access;
    try
    {
        access = app.Services.GetRequiredService<IOptions<ChordlyOptions>>().Value.Http;
    }
    catch (OptionsValidationException ex)
    {
        await Console.Error.WriteLineAsync($"ERROR: {string.Join(' ', ex.Failures)}");
        return 1;
    }

    var listen = HttpGuard.ListenAddresses(launch.HttpUrl, kestrelSettings);
    if (HttpGuard.StartupProblem(listen, access.Token) is { } problem)
    {
        await Console.Error.WriteLineAsync($"ERROR: {problem}");
        return 2;
    }

    var guard = new HttpGuard(listen, access);
    app.Use(async (context, next) =>
    {
        var request = context.Request;
        if (guard.Check(request.Path.Value ?? string.Empty, request.Headers.Host, request.Headers.Origin, request.Headers.Authorization) is var status and not 0)
        {
            HttpGuardLog.Refused(app.Logger, request.Method, request.Path.Value, context.Connection.RemoteIpAddress?.ToString(), status);
            context.Response.StatusCode = status;
            if (status == StatusCodes.Status401Unauthorized)
            {
                context.Response.Headers.WWWAuthenticate = "Bearer";
            }

            return;
        }

        await next(context);
    });
    app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));
    if (access.ToolsPage)
    {
        // Built from the registered tools on first use, then kept: the tool set does not change while the server runs.
        var toolsPage = new Lazy<string>(() => ToolsPage.Render(app.Services.GetServices<ModelContextProtocol.Server.McpServerTool>(), app.Services.GetRequiredService<ToolFilter>()));
        app.MapGet(ToolsPage.Path, (HttpContext context) =>
        {
            context.Response.Headers.ContentSecurityPolicy = ToolsPage.ContentSecurityPolicy;
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers.CacheControl = "no-store";
            return Results.Content(toolsPage.Value, "text/html; charset=utf-8");
        });
    }

    app.MapMcp("/mcp");
    return await VerifyAndRunAsync(app, launch, () => app.RunAsync());
}

static async Task<int> VerifyAndRunAsync(IHost host, LaunchOptions launch, Func<Task> run)
{
    try
    {
        // Resolve eagerly so a missing or malformed token fails here with a readable message.
        var options = host.Services.GetRequiredService<IOptions<ChordlyOptions>>().Value;
        var rest = host.Services.GetRequiredService<RestClient>();
        if (!launch.SkipStartupCheck)
        {
            if (!await new StartupCheck(rest, Console.Error).RunAsync(CancellationToken.None))
            {
                return 1;
            }

            if (options.Identity.ApplyOnStartup && SnowflakeParser.TryParse(options.DefaultGuildId, out var guildId))
            {
                await new IdentityApplier(rest, host.Services.GetRequiredService<IdentityStore>(), Console.Error).ApplyAsync(guildId, options.Identity, CancellationToken.None);
            }

            await StartupSummary.LogAsync(host.Services, launch, CancellationToken.None);
        }
    }
    catch (OptionsValidationException ex)
    {
        await Console.Error.WriteLineAsync($"ERROR: {string.Join(' ', ex.Failures)}");
        return 1;
    }
    catch (ArgumentException ex)
    {
        await Console.Error.WriteLineAsync($"ERROR: CHORDLY_DISCORD_TOKEN is not a valid bot token ({ex.Message}). Remove quotes and surrounding spaces.");
        return 1;
    }

    await run();
    return 0;
}
