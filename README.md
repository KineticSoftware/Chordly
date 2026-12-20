<!-- mcp-name: io.github.KineticSoftware/chordly -->
# Chordly

A [Model Context Protocol](https://modelcontextprotocol.io) server for Discord, written for .NET 10 with
[NetCord](https://netcord.dev) (REST only) and the official
[C# MCP SDK](https://github.com/modelcontextprotocol/csharp-sdk). It lets MCP clients such as Claude read and
send messages, manage channels and roles, and moderate a server. No Docker is required.

> Chordly is an independent open-source project. It is not affiliated with, endorsed by or sponsored by Discord Inc.;
> "Discord" is a trademark of Discord Inc. A bot that uses it must follow Discord's
> [Developer Policy](https://support-dev.discord.com/hc/en-us/articles/8563934450327-Discord-Developer-Policy) and
> [Developer Terms of Service](https://support-dev.discord.com/hc/en-us/articles/8562894815383-Discord-Developer-Terms-of-Service).

> **Status: 0.1.0, the first release.** 70 tools cover the Discord REST API (docs/API-COVERAGE.md accounts for every operation; read, change and
> delete are separate tools, so a client can ask for approval only on the destructive ones). It runs over stdio or
> HTTP, in a container or as a `dnx` tool, and the tools are listed at `/tools`. The map of tools to NetCord methods is in
> [docs/TOOLS.md](docs/TOOLS.md). MCP resources and subscriptions for incoming messages are parked (the server is
> REST-only). The plan is in [PLAN.md](PLAN.md); requirements and research notes are in
> [docs/REQUIREMENTS.md](docs/REQUIREMENTS.md) and [docs/FINDINGS.md](docs/FINDINGS.md).
## Quickstart

Four steps from nothing to an MCP client that can use your Discord server. You need the [.NET 10 SDK](https://dotnet.microsoft.com/download), which provides the `dnx` command that downloads and runs the package from [nuget.org](https://www.nuget.org/packages/Chordly).

**1. Create a bot and copy its token.** In the [Discord Developer Portal](https://discord.com/developers/applications) choose *New Application*, open the *Bot* page and choose *Reset Token*. Discord shows the token once: copy it. It is a password for the bot, so keep it out of git and never paste it into a chat. On the same page, switch on *Message Content Intent* if you want the bot to read what other people write (without it Discord blanks that text).

**2. Invite the bot to your server.** Give the token to the command (it is only read to find the bot's application ID, nothing is sent to Discord) and open the link it prints. It asks for the least permissions the tools need, never Administrator. Pick the tool groups you use:

```powershell
$env:CHORDLY_DISCORD_TOKEN = "YOUR_DISCORD_BOT_TOKEN"
dnx Chordly --yes -- --print-invite --groups Messages,Channels
```

On macOS or Linux, set the variable with `export CHORDLY_DISCORD_TOKEN="YOUR_DISCORD_BOT_TOKEN"` instead.

**3. Add the server to your MCP client** (this example is Claude Code; [Connect a client](#connect-a-client) has Claude Desktop, Cursor, Codex and n8n):

```powershell
claude mcp add discord --env CHORDLY_DISCORD_TOKEN=YOUR_DISCORD_BOT_TOKEN -- dnx Chordly --yes
```

The client stores that token in its own settings. To keep it in a file instead, set `CHORDLY_DISCORD_TOKEN_FILE` to the file's path (see [Tokens from files](#tokens-from-files)).

**4. Try it.** Restart the client and ask it something harmless, such as "list the channels in my Discord server". `dnx Chordly --yes -- --version` prints the installed version, and the server logs a start-up summary to stderr, including whether the token was accepted.

The first start downloads the package, so it takes a few seconds. If a client cannot find `dnx`, use `dotnet dnx` instead.

## Requirements

- .NET 10 SDK
- A Discord bot token ([create a bot](https://discordjs.guide/legacy/preparations/app-setup)) and the bot
  invited to your server with the permissions the tools need.

## Run it locally

Every setting is an environment variable starting with `CHORDLY_`, and can also be given as a command-line option (see [Settings as command-line options](#settings-as-command-line-options)).

Set the token (no quotes) and, optionally, a default server so `guildId` can be omitted:

```powershell
$env:CHORDLY_DISCORD_TOKEN = "YOUR_DISCORD_BOT_TOKEN"
$env:CHORDLY_DISCORD_GUILD_ID = "OPTIONAL_DEFAULT_SERVER_ID"
```

**stdio (default)**, started by the MCP client:

```powershell
claude mcp add discord -- dotnet run --project C:\path\to\chordly\src\Chordly
```

**HTTP**, a long-running local server on `http://127.0.0.1:8085/mcp` (health check at `/healthz`):

```powershell
dotnet run --project src/Chordly -- --transport http
claude mcp add discord --transport http http://127.0.0.1:8085/mcp
```

**As a package with `dnx`** (.NET 10; no clone or build of the source needed). The package is on [nuget.org](https://www.nuget.org/packages/Chordly) and listed in the MCP registry as `io.github.KineticSoftware/chordly`:

```powershell
claude mcp add discord -- dnx Chordly --yes
```

Pass `CHORDLY_DISCORD_TOKEN` to the client's environment as usual. To try a build of your own, pack it and run it from a local folder:

```powershell
dotnet pack src/Chordly --output C:\nupkgs
claude mcp add discord -- dnx Chordly --source C:\nupkgs --version 0.1.0 --yes
```
NuGet keeps an unpacked copy of every version it has run, so after you change the code and pack the same version again, `dnx` still runs the old copy (the same goes for a local pack of a version that is also on nuget.org: the cached copy wins until you delete it). Either pack a new version (`dotnet pack src/Chordly --output C:\nupkgs -p:Version=0.1.1-dev1`, then `--version 0.1.1-dev1`) or stop the server and delete `%USERPROFILE%\.nuget\packages\chordly\0.1.0`.

Options: `--transport stdio|http` (or `CHORDLY_TRANSPORT`), `--url http://127.0.0.1:8085` (or `CHORDLY_HTTP_URL`). `--version` prints the version and the commit it was built from, and the server logs both when it starts.
The server verifies the token with Discord at startup and explains failures on stderr.

### Settings as command-line options

Every `CHORDLY_` variable can be passed as an option instead: drop the prefix, write the name in lower case and use dashes (only that spelling works: `--Tool-Groups` and `--tool_groups` are refused). An option wins over the variable of the same name.

| Variable | Option |
|---|---|
| `CHORDLY_DISCORD_TOKEN_FILE` | `--discord-token-file C:\secrets\bot-token` |
| `CHORDLY_PERSONA_FILE` | `--persona-file C:\voices\persona.md` |
| `CHORDLY_READONLY` | `--readonly` (no value means `true`; `--readonly=false` turns it off) |
| `CHORDLY_TOOL_GROUPS` | `--tool-groups Messages,Channels` |

The value follows the option or is attached with `=` (`--persona-file=persona.md`). So a client can be added without any environment variables:

```powershell
claude mcp add discord -- dnx Chordly --yes --discord-token-file C:\secrets\bot-token --persona-file C:\voices\persona.md
```

An option that is not a setting is refused at start-up (`Unknown option '--read-only'`), so a typo cannot silently leave a setting off. Put the token in a file (`--discord-token-file`) rather than passing it as `--discord-token`: command lines are visible in process listings. The options that run commands (`--print-invite`, `--healthcheck`, `--version`, ...) and the host's own `--Section:Key=value` settings work as before.
### Securing the HTTP transport

The tools can ban members and delete channels, so the HTTP server is locked down by default:

- It listens on loopback and only answers requests whose `Host` is a loopback name (this stops DNS rebinding from a web page).
- A request carrying an `Origin` header (a browser) is refused unless the origin is in `CHORDLY_HTTP_ALLOWED_ORIGINS` (comma separated). MCP clients send no `Origin`.
- To listen beyond loopback (a container, another machine) you must set `CHORDLY_HTTP_TOKEN` (16 characters or more); the server refuses to start otherwise. Clients then send `Authorization: Bearer <token>`. Use `CHORDLY_HTTP_ALLOWED_HOSTS` to also pin the accepted `Host` names, for example behind a reverse proxy. `/healthz` never needs a token.
- Put TLS in front (a reverse proxy) when the traffic leaves the machine: the bearer token is sent in clear over plain HTTP.

**Where the token comes from:** you invent it. Discord does not issue it. It is a shared secret that you give to the server and to each client. Generate a strong one (48 hex characters):

```powershell
[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24)).ToLower()
```

Give it to the server (`$env:CHORDLY_HTTP_TOKEN = "<token>"`, or the container's environment or env file) and to the client:

```powershell
claude mcp add discord --transport http http://127.0.0.1:8085/mcp --header "Authorization: Bearer <token>"
```

Keep it out of git, like the bot token. On a loopback-only server for your own use it is optional.

### Tokens from files

Either token can come from a file instead of the environment, which keeps it out of `docker inspect`, process listings and shell history:

| Variable | Meaning |
|---|---|
| `CHORDLY_DISCORD_TOKEN_FILE` | Path of a file holding the bot token (used instead of `CHORDLY_DISCORD_TOKEN`) |
| `CHORDLY_HTTP_TOKEN_FILE` | Path of a file holding the HTTP bearer token (used instead of `CHORDLY_HTTP_TOKEN`) |

Set a variable or its `_FILE` twin, not both. A trailing newline and surrounding quotes in the file are ignored. A file that is missing, unreadable or empty stops the server at start-up with a message naming the variable and the path (never the contents). The file is read once, when the server starts, so restart it after changing a token. Docker and Kubernetes secrets are files in `/run/secrets`, and the compose file uses them (see "Running in a container").

### Viewing the tools in a browser

With the HTTP transport, `http://127.0.0.1:8085/tools` shows a read-only page listing every tool the server offers, grouped by area (Channels, Emojis, Identity, Members and so on) and, inside each area, into Read, Write and Destructive tools, with what each does, the Discord permissions it needs and its parameters. It is built from the running server's own tool list, so it always matches the code (and respects `CHORDLY_TOOL_GROUPS` and `CHORDLY_READONLY`). It lists metadata only: no Discord data, and nothing on it can be called. To try a tool, use an MCP client.

A browser cannot send a bearer header, so `/tools` is served without `CHORDLY_HTTP_TOKEN`, like `/healthz`. The Host and Origin checks still apply, the page sends a Content-Security-Policy that forbids scripts, and everything else still needs the token. In the container image and the compose file it is on by default (open `http://127.0.0.1:8085/tools` once the container is up). Set `CHORDLY_HTTP_TOOLS_PAGE=false` to remove the page (it then needs the token like any other path), for example when the port is open beyond your own machine.

### Offering fewer tools

70 tools is a lot for a small model's context. `CHORDLY_TOOL_GROUPS=Messages,Channels` offers only those groups (names as in [docs/PERMISSIONS.md](docs/PERMISSIONS.md)), and `CHORDLY_READONLY=true` offers only tools that change nothing. A hidden tool is not listed and a call to it by name is refused.

## Connect a client

Every client needs the same two things: how to start the server (stdio, the `dnx` command) or where it is (HTTP, `http://127.0.0.1:8085/mcp` with the bearer token from `CHORDLY_HTTP_TOKEN`), and the bot token as `CHORDLY_DISCORD_TOKEN`. Keep tokens out of files you commit.

**Claude Code**

```powershell
claude mcp add discord --env CHORDLY_DISCORD_TOKEN=YOUR_BOT_TOKEN -- dnx Chordly --yes
```

**Claude Desktop** (`claude_desktop_config.json`)

```json
{
  "mcpServers": {
    "chordly": {
      "command": "dnx",
      "args": ["Chordly", "--yes"],
      "env": { "CHORDLY_DISCORD_TOKEN": "YOUR_BOT_TOKEN" }
    }
  }
}
```

**Cursor** (`.cursor/mcp.json`, or the global `~/.cursor/mcp.json`)

```json
{
  "mcpServers": {
    "chordly": {
      "command": "dnx",
      "args": ["Chordly", "--yes"],
      "env": { "CHORDLY_DISCORD_TOKEN": "YOUR_BOT_TOKEN" }
    }
  }
}
```

**Codex** (`~/.codex/config.toml`)

```toml
[mcp_servers.chordly]
command = "dnx"
args = ["Chordly", "--yes"]

[mcp_servers.chordly.env]
CHORDLY_DISCORD_TOKEN = "YOUR_BOT_TOKEN"
```

**n8n** (the MCP Client Tool node) talks to a running HTTP server: set the endpoint to `http://HOST:8085/mcp`, the transport to HTTP Streamable, and the authentication to a Bearer token holding `CHORDLY_HTTP_TOKEN`. If n8n runs in a container, `HOST` is usually `host.docker.internal`; the server only answers host names listed in `CHORDLY_HTTP_ALLOWED_HOSTS`, so add that name there.

Client settings change between releases; if a field is not where this says, the client's own MCP documentation wins. The server side stays the same.
## Confirming destructive tools

By default a destructive tool (delete, ban, kick, prune and the like) relies on your MCP client's own approval prompt, which the tool annotations drive. `CHORDLY_CONFIRM_DESTRUCTIVE=true` adds a second check made by the server: before a destructive tool runs, the server asks you through MCP elicitation, naming the tool and its arguments, and runs nothing unless you accept. A client that does not support elicitation is not asked and the call runs as usual, so this only adds a prompt where one can be shown.

## Progress of long scans

A few tools scan a lot of data: the members of a role (`get_members` with `roleId`), the audit log filtered by `targetId`, and the history search or reply search in one channel. When your client sends a progress token with the call, these tools report how far they are as MCP progress notifications (at most four a second). A cancelled call stops the scan at once, and every call still ends at the time limit (`Discord:ToolCallTimeoutSeconds`).


## Permissions: no Administrator needed

The bot never needs Administrator. Every tool lists the exact Discord permissions it uses in [docs/PERMISSIONS.md](docs/PERMISSIONS.md), and the OAuth2 scope is `bot` only. Print an invite link that asks only for the tool groups you use:

```powershell
dotnet run --project src/Chordly -- --print-invite --groups Messages,Channels --guild YOUR_SERVER_ID
```

Adding `--include-optional` also asks for the permissions some tools use only in special cases (for example Manage Messages to delete other people's messages). Open the link again with a different set at any time to widen or shrink the bot's rights.

## Message content and rate limits

- **Message Content intent:** to read what other people wrote, enable "Message Content Intent" on the Bot page of the Developer Portal. Without it Discord blanks the text, embeds and attachments of other people's messages, and the message tools add a notice saying so.
- **Rate limits:** the library waits out Discord's rate limits and retries. Each tool call is limited to `Discord__ToolCallTimeoutSeconds` seconds (default 120, 0 turns the limit off); if it is reached the call returns a retryable error instead of hanging.

## Using it within Discord's Developer Policy

You run Chordly with your own bot, so the bot's owner is responsible for following [Discord's Developer Policy](https://support-dev.discord.com/hc/en-us/articles/8563934450327-Discord-Developer-Policy). The rules most relevant here:

- **Do not use message content to train AI models.** The policy forbids it without Discord's express permission. Chordly passes messages to your MCP client so it can answer you; do not use a client, plugin or workflow that trains or fine-tunes a model on them.
- **Use the data only for what the bot does.** Do not mine or scrape servers, profile users, or pass what you read to data brokers, advertisers or anyone who monetises it.
- **Contact people only with their permission.** Direct messages (`send_private_message`) must relate to what the bot is for; do not send unsolicited or promotional messages, or contact people outside Discord with data from the API.
- **Do not inflate activity.** Do not automate messages to keep a server looking active or to pad membership.
- **Respect Discord's safety features.** The bot must accept being blocked or removed, and members' privacy settings (for example direct messages that are turned off) are not to be worked around.
- **Give people a way to report problems** with your bot, and act on the reports.

This is a summary, not legal advice; the policy and the Developer Terms of Service are what count, and they can change.

## What the console shows

At startup the server prints its transport (with the HTTP transport, also the address of the `/tools` page when it is enabled), how many tools it offers (and any group or read-only filter), whether the bot is shown online, which servers the bot is in, and which is the default. After that there is one line per tool call: the time, the tool, whether it only reads, writes or can destroy data, the arguments (long values cut short; webhook URLs and anything named like a token, secret or password are never printed), how it ended and how long it took:

```
11:59:27 INFO  get_members read query="cres" limit=5 -> ok 243 ms, 108 chars
11:59:27 WARN  get_channel read channelId="1" -> ERROR 274 ms: Discord API error 404: Unknown Channel ...
11:59:28 WARN  delete_channel DESTRUCTIVE channelId="1" -> ERROR 295 ms: ...
```

Requests the HTTP guard refuses (wrong token, wrong origin or host) are logged as warnings with the caller's address. Details of each Discord request, and waits for Discord's rate limits, come from the Discord client: set `Logging__LogLevel__NetCord=Debug` to see every request. `Logging__LogLevel__Chordly.Tools=Warning` shows only failures. With stdio all log lines go to stderr, because stdout carries the protocol.

## Running in a container

The image is built with the .NET SDK's own container support, so there is no Dockerfile. It uses the small "chiseled" ASP.NET base image (no shell), runs as a non-root user and serves HTTP on port 8085. It goes to your local Docker; nothing is pushed anywhere.

```powershell
dotnet publish src/Chordly -t:PublishContainer
```

Put the Discord bot token in a file named `.bot-token` and a bearer token for clients in `.mcp-http-token`, both next to `docker-compose.yml` (git ignores them). The server listens on all addresses inside the container, so it refuses to start without that bearer token (16 characters or more; `openssl rand -hex 24` makes a good one). Compose hands both files to the container as Docker secrets, so they are mounted read-only under `/run/secrets` and appear neither in `docker inspect` nor in the container's environment. Other settings go in an optional `.env` (see `.env.example`). Then:

```powershell
docker compose up -d
claude mcp add discord --transport http http://127.0.0.1:8085/mcp --header "Authorization: Bearer <contents of .mcp-http-token>"
```

On a Linux host the container user (1654) must be able to read the two files, for example `chmod 444 .bot-token .mcp-http-token`.

`docker-compose.yml` publishes the port on loopback only, restarts the container unless you stop it, keeps the bot name and profile settings in a named volume (`chordly-data`, mounted on the app user's home folder so it is writable), and runs with a read-only filesystem and no extra capabilities. Docker's health check runs `dotnet /app/Chordly.dll --healthcheck`, because the image has no curl; that flag asks the server's own `/healthz` and exits 0 when it answers, and works the same way outside Docker. After a code change, build the image again and run `docker compose up -d`.

Without compose: `docker run -d -p 127.0.0.1:8085:8085 -e CHORDLY_DISCORD_TOKEN_FILE=/run/secrets/discord_token -e CHORDLY_HTTP_TOKEN_FILE=/run/secrets/mcp_http_token -v ${PWD}/.bot-token:/run/secrets/discord_token:ro -v ${PWD}/.mcp-http-token:/run/secrets/mcp_http_token:ro -v chordly-data:/home/app chordly` (or pass `-e CHORDLY_DISCORD_TOKEN=... -e CHORDLY_HTTP_TOKEN=...` instead). Every setting in this README is an environment variable, so any of them can be passed with `-e`. With a bind mount instead of a volume, the folder must be writable by user 1654.

## Showing the bot as online

Discord lists a bot as online only while it holds a gateway connection, and the tools use REST alone, so without one the bot appears offline in the member list even while the server works. The server therefore opens a gateway connection with no intents (nothing privileged, no events), used only to carry the status. It is on by default for both transports; with stdio the bot is online only while a client has the server open, so use `--transport http` for a bot that stays online.

The bot's status is a small cute message that follows what it is doing, never the name of the tool: idle ("mrrp… waiting for headpats :3"), reading ("sniffing through the chat, nya~ 👀"), writing ("typing with tiny paws ✍️ nya~") and handling something destructive ("claws out… careful paws 😼"). Each kind has several phrases and the bot picks one at random. A shown mood is kept for 30 seconds before a different one replaces it, so the status does not flicker when an agent alternates reads and writes; a destructive call still changes it at once (never closer than five seconds after the last change, which keeps within Discord's presence rate limit). The bot goes back to idle 20 seconds after the last call.

| Variable | Meaning |
|---|---|
| `CHORDLY_PRESENCE_ENABLED` | `false` to keep the server REST-only (the bot then shows offline); default `true` |
| `CHORDLY_PRESENCE_STATUS` | `online` (default), `idle` or `dnd` |
| `CHORDLY_PRESENCE_HOLD_SECONDS` | Seconds a shown mood is kept before a different one replaces it (default `30`, `0` to turn the hold off, at most `3600`) |
| `CHORDLY_PRESENCE_ACTIVITY` | A fixed custom status, up to 128 characters, instead of the changing one |

## Giving the agent a writing voice

MCP lets a server send `instructions` when a client connects, and clients such as Claude Code add them to the agent's context. The server uses this to tell the agent how to write the text it posts to Discord.

The text is the file `persona.md` that ships next to the app (in the container, `/app/persona.md`). It asks for a clear, professional and friendly voice; it keeps to the tone (facts, mentions, IDs, numbers and moderation notices stay exact and plain, formal records such as audit summaries stay professional) and leaves the agent's replies to you alone. It is only an example: write your own (a playful voice, a house style, another language) and point `CHORDLY_PERSONA_FILE` at it. Edit it in place and restart the server to apply the change. With compose, copy it next to `docker-compose.yml` and uncomment the mount line to edit it without rebuilding the image. Delete it, or set `CHORDLY_PERSONA_ENABLED=false`, to run without a persona.

| Variable | Meaning |
|---|---|
| `CHORDLY_PERSONA_FILE` | Path of your own persona file (up to 2000 characters) instead of the shipped `persona.md`; read once when the server starts |
| `CHORDLY_PERSONA_ENABLED` | `false` to send no persona even when a file is present |

A configured file that is missing, unreadable, empty or over 2000 characters stops the server with a clear message. This is a request, not a guarantee: the protocol has no way to require it, a client may ignore the instructions, and they rank below the user's own instructions. Start-up logs show `persona on` or `persona off`.

## Custom bot name and profile

Like larger bots, the server can present its own name in your server. Use the `edit_bot_identity` (nickname and bio) and `get_bot_identity` tools, or apply it at startup (off by default):

| Variable | Meaning |
|---|---|
| `CHORDLY_BOT_APPLY_IDENTITY` | `true` to apply the values below to `CHORDLY_DISCORD_GUILD_ID` at startup |
| `CHORDLY_BOT_NICKNAME` | Nickname in the server (up to 32 characters) |
| `CHORDLY_BOT_BIO` | Server profile bio (up to 190 characters) |
| `CHORDLY_BOT_AVATAR_PATH`, `CHORDLY_BOT_BANNER_PATH` | Local PNG, JPEG or GIF files (up to 8 MB) |

Avatar and banner come only from these operator settings, never from tool arguments.

### The `/botname` slash command (opt-in, for a server that stays up)

Members with **Manage Server** can rename the bot with `/botname set <name>`, `/botname reset`, `/botname show` and `/botname bio [text]`. The reply is private to the person who ran it, the audit log names them, and the name is remembered per server in `identities.json` (so it survives restarts). A name set with the tools above goes into the same file; a name chosen in a server wins over `CHORDLY_BOT_NICKNAME`.

It is off by default because it needs a gateway connection (no intents, so no privileged intent either) and only answers while the server is running, which suits `--transport http` or a container.

| Variable | Meaning |
|---|---|
| `CHORDLY_COMMANDS_ENABLED` | `true` to register `/botname` and listen for it |
| `CHORDLY_COMMANDS_ENFORCE_IDENTITY` | `true` to put every remembered name back at startup if Discord shows something else (off by default) |
| `CHORDLY_DATA_DIR` | Folder for `identities.json` (default: `Chordly` in the local application data folder; a container needs a volume here) |

The bot-only invite is enough: a server added with `scope=bot` alone shows the global `/botname` command (tested live), so you do not need to re-invite a bot that is already there. If you would rather grant the scope explicitly, `dotnet run --project src/Chordly -- --print-invite --commands` adds `applications.commands`.

## Develop

```powershell
dotnet build Chordly.slnx
dotnet test --solution Chordly.slnx
```

Tests run the real tools against a fake Discord HTTP layer, so they need no token or network. A few also run the built server as a child process (command-line flags, stdio, an HTTP server on a free port) with the start-up check skipped, and the coverage run includes those child processes.

**Coverage.** `dotnet test` can measure how much of the code the tests run, with no paid tool: add `--coverage --coverage-output-format cobertura --coverage-settings <full path of tests/coverage.settings.xml>` (the settings leave out code the compiler generates, so the figure counts hand-written code only), then turn the result into a browsable report with the pinned local tool (ReportGenerator):

```powershell
dotnet test --solution Chordly.slnx --coverage --coverage-output-format cobertura --coverage-settings (Resolve-Path tests\coverage.settings.xml) --results-directory .\TestResults
dotnet tool restore
dotnet reportgenerator "-reports:.\TestResults\**\*.cobertura.xml" "-targetdir:.\TestResults\report" "-reporttypes:Html" "-assemblyfilters:+Chordly" "-filefilters:-*.g.cs"
```

Open `TestResults\report\index.html`. In GitHub Actions the `Test` workflow does the same on every pull request: the run page shows a per-test summary (the testing platform's GitHub reporter, `--report-gh`, which also annotates failures) and the coverage summary, and the HTML report is attached to the run as the `coverage-report` artifact. The workflow fails if line coverage (hand-written code) on Linux drops below 95%.

## Licence

MIT licensed. See [LICENSE](LICENSE).
