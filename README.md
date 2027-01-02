<!-- mcp-name: io.github.KineticSoftware/chordly -->
# Chordly

[![M8ven Score](https://m8ven.ai/badge/mcp/kineticsoftware-chordly-3c3xx7?v=b2db6d6b4ff9dabc7fbb0811cfb36614&variant=verified)](https://m8ven.ai/mcp/kineticsoftware-chordly-3c3xx7?s=readme)

Chordly is a [Model Context Protocol](https://modelcontextprotocol.io) server for Discord. It lets an MCP client such as Claude read and send messages, manage channels and roles, and moderate a server.

It is written for .NET 10 with [NetCord](https://netcord.dev) (REST only) and the official [C# MCP SDK](https://github.com/modelcontextprotocol/csharp-sdk). You can run it with one command, and you don't need Docker.

> Chordly is an independent open-source project. It is not affiliated with, endorsed by or sponsored by Discord Inc. "Discord" is a trademark of Discord Inc. A bot that uses Chordly must follow Discord's [Developer Policy](https://support-dev.discord.com/hc/en-us/articles/8563934450327-Discord-Developer-Policy) and [Developer Terms of Service](https://support-dev.discord.com/hc/en-us/articles/8562894815383-Discord-Developer-Terms-of-Service).

## What you get

- **70 tools** that cover the Discord REST API. [API-COVERAGE.md](https://github.com/KineticSoftware/Chordly/blob/main/docs/API-COVERAGE.md) accounts for every operation.
- **Read, change and delete are separate tools.** A client can ask for approval only on the destructive ones.
- **Least-privilege permissions.** The bot never needs Administrator. Every tool lists the permissions it uses.
- **Two ways to connect:** stdio, or HTTP. It runs as a `dnx` tool or as a container image from `ghcr.io`.
- **A tool list in your browser** at `/tools` when the HTTP server is running.

Status: this is version 0.3.0. MCP resources and subscriptions for incoming messages are parked, because the server is REST only.

## Quickstart

Four steps take you from nothing to an MCP client that can use your Discord server. You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). It provides the `dnx` command, which downloads and runs the package from [nuget.org](https://www.nuget.org/packages/Chordly).

**1. Create a bot and copy its token.** In the [Discord Developer Portal](https://discord.com/developers/applications), choose *New Application*. Open the *Bot* page and choose *Reset Token*. Discord shows the token once, so copy it. It is a password for the bot. Keep it out of git and never paste it into a chat.

On the same page, switch on *Message Content Intent* if you want the bot to read what other people write. Without it, Discord blanks that text.

**2. Invite the bot to your server.** Give the token to the command below and open the link it prints. The command only reads the bot's application ID from the token. Nothing is sent to Discord. The link asks for the least permissions the tools need, and never Administrator. Pick the tool groups you use:

```powershell
$env:CHORDLY_DISCORD_TOKEN = "YOUR_DISCORD_BOT_TOKEN"
dnx Chordly --yes -- --print-invite --groups Messages,Channels
```

On macOS or Linux, set the variable with `export CHORDLY_DISCORD_TOKEN="YOUR_DISCORD_BOT_TOKEN"` instead.

**3. Add the server to your MCP client.** This example is Claude Code:

```powershell
claude mcp add discord --env CHORDLY_DISCORD_TOKEN=YOUR_DISCORD_BOT_TOKEN -- dnx Chordly --yes
```

The client stores that token in its own settings. To keep it in a file instead, use `--discord-token-file`:

```powershell
claude mcp add discord -- dnx Chordly --yes --discord-token-file C:\secrets\bot-token
```

Claude Desktop, Cursor, Codex and n8n are covered in [CLIENTS.md](https://github.com/KineticSoftware/Chordly/blob/main/docs/CLIENTS.md).

**4. Try it.** Restart the client and ask it something harmless, such as "list the channels in my Discord server". `dnx Chordly --yes -- --version` prints the installed version. The server also logs a start-up summary to stderr, including whether Discord accepted the token.

If something does not work, `dnx Chordly --yes -- --doctor` says what is wrong with the setup and changes nothing. `dnx Chordly --yes -- --client-config claude-desktop` prints a client's settings without the token.

The first start downloads the package, so it takes a few seconds. If a client can't find `dnx`, use `dotnet dnx` instead.

## Guides

| Read this | To learn about |
|---|---|
| [INSTALL.md](https://github.com/KineticSoftware/Chordly/blob/main/docs/INSTALL.md) | Running it with `dnx`, from source, or from your own build |
| [CLIENTS.md](https://github.com/KineticSoftware/Chordly/blob/main/docs/CLIENTS.md) | Setting up Claude Code, Claude Desktop, Cursor, Codex and n8n |
| [CONFIGURATION.md](https://github.com/KineticSoftware/Chordly/blob/main/docs/CONFIGURATION.md) | Every setting, as a variable or a command-line option |
| [DISCORD-SETUP.md](https://github.com/KineticSoftware/Chordly/blob/main/docs/DISCORD-SETUP.md) | The bot, its intents and permissions, and Discord's Developer Policy |
| [USING-THE-TOOLS.md](https://github.com/KineticSoftware/Chordly/blob/main/docs/USING-THE-TOOLS.md) | Offering fewer tools, confirming destructive ones, and reading the console |
| [HTTP-SERVER.md](https://github.com/KineticSoftware/Chordly/blob/main/docs/HTTP-SERVER.md) | Locking down the HTTP server, and the `/tools` page |
| [CONTAINER.md](https://github.com/KineticSoftware/Chordly/blob/main/docs/CONTAINER.md) | Running it in Docker |
| [BOT-PROFILE.md](https://github.com/KineticSoftware/Chordly/blob/main/docs/BOT-PROFILE.md) | The online status, the writing voice, and the bot's name |
| [TOOLS.md](https://github.com/KineticSoftware/Chordly/blob/main/docs/TOOLS.md) | Every tool, mapped to the NetCord method behind it |

The plan is in [PLAN.md](https://github.com/KineticSoftware/Chordly/blob/main/PLAN.md). The requirements and research notes are in [REQUIREMENTS.md](https://github.com/KineticSoftware/Chordly/blob/main/docs/REQUIREMENTS.md) and [FINDINGS.md](https://github.com/KineticSoftware/Chordly/blob/main/docs/FINDINGS.md). The [docs index](https://github.com/KineticSoftware/Chordly/blob/main/docs/README.md) lists everything else.

## Develop

```powershell
dotnet build Chordly.slnx
dotnet test --solution Chordly.slnx
```

The tests need no token or network. [CONTRIBUTING.md](https://github.com/KineticSoftware/Chordly/blob/main/CONTRIBUTING.md) has the rules, and the coverage report.

## Privacy and security

Chordly sends no telemetry today. The [privacy policy](https://github.com/KineticSoftware/Chordly/blob/main/PRIVACY.md) says what it handles, logs and stores.

Messages on Discord are written by other people, and a model can follow text it reads in them. For a server whose members you do not trust, start with `CHORDLY_READONLY=true`. The [security policy](https://github.com/KineticSoftware/Chordly/blob/main/SECURITY.md) lists the other limits and how to report a problem.

## Licence

MIT licensed. See [LICENSE](https://github.com/KineticSoftware/Chordly/blob/main/LICENSE).
