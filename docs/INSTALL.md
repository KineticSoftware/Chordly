# Install and run

Chordly runs three ways. Pick the one that fits.

| Way | Good for |
|---|---|
| The `dnx` package | Using it. No clone and no build. |
| From source | Changing the code. |
| A container | A bot that stays online. See [CONTAINER.md](CONTAINER.md). The image is published at `ghcr.io/kineticsoftware/chordly`. |

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) for the first two. You also need a bot token and a bot in your server. [DISCORD-SETUP.md](DISCORD-SETUP.md) covers that.

Every setting is an environment variable that starts with `CHORDLY_`. Each one can also be passed as a command-line option. [CONFIGURATION.md](CONFIGURATION.md) lists them all.

## As a package with dnx

The package is on [nuget.org](https://www.nuget.org/packages/Chordly). It is also listed in the MCP registry as `io.github.KineticSoftware/chordly`.

```powershell
claude mcp add discord -- dnx Chordly --yes
```

Give `CHORDLY_DISCORD_TOKEN` to the client's environment as usual. Clients other than Claude Code are covered in [CLIENTS.md](CLIENTS.md).

The first start downloads the package, so it takes a few seconds. If a client can't find `dnx`, use `dotnet dnx` instead.

## From source

Set the token (no quotes). You can also set a default server, so `guildId` can be left out of tool calls.

```powershell
$env:CHORDLY_DISCORD_TOKEN = "YOUR_DISCORD_BOT_TOKEN"
$env:CHORDLY_DISCORD_GUILD_ID = "OPTIONAL_DEFAULT_SERVER_ID"
```

**stdio (the default).** The MCP client starts the server:

```powershell
claude mcp add discord -- dotnet run --project C:\path\to\chordly\src\Chordly
```

**HTTP.** A long-running local server on `http://127.0.0.1:8085/mcp`, with a health check at `/healthz`:

```powershell
dotnet run --project src/Chordly -- --transport http
claude mcp add discord --transport http http://127.0.0.1:8085/mcp
```

The HTTP server is locked down by default. [HTTP-SERVER.md](HTTP-SERVER.md) explains how, and how to open it up safely.

## Try your own build

Pack it and run it from a local folder:

```powershell
dotnet pack src/Chordly --output C:\nupkgs
claude mcp add discord -- dnx Chordly --source C:\nupkgs --version 0.2.0 --yes
```

NuGet keeps an unpacked copy of every version it has run. If you change the code and pack the same version again, `dnx` still runs the old copy. The same goes for a local pack of a version that is also on nuget.org. The cached copy wins until you delete it.

You have two ways around that. Pack a new version each time:

```powershell
dotnet pack src/Chordly --output C:\nupkgs -p:Version=0.2.1-dev1
```

Then pass `--version 0.2.1-dev1`. Or stop the server and delete `%USERPROFILE%\.nuget\packages\chordly\0.2.0`.

## Launch options

- `--transport stdio|http` (or `CHORDLY_TRANSPORT`) chooses how clients connect.
- `--url http://127.0.0.1:8085` (or `CHORDLY_HTTP_URL`) sets the address of the HTTP server.
- `--version` prints the version and the commit it was built from. The server logs both when it starts.
- `--help` lists every option and exits.

At start-up the server checks the token with Discord and explains any failure on stderr.

Two options help with setup and then exit:

- `--doctor` checks the token, the intents, the servers and the bot's permissions, and changes nothing. See [DISCORD-SETUP.md](DISCORD-SETUP.md#check-your-setup).
- `--client-config <client>` prints the settings for your MCP client without the token. See [CLIENTS.md](CLIENTS.md#print-your-settings).
