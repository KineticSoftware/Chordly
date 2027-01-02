# Documentation

This folder has two kinds of documents. The guides are for people who run Chordly. The reference and project notes are for people who build it.

## Guides

| Guide | What it covers |
|---|---|
| [INSTALL.md](INSTALL.md) | Running it with `dnx`, from source, or from your own build |
| [CLIENTS.md](CLIENTS.md) | Claude Code, Claude Desktop, Cursor, Codex and n8n |
| [CONFIGURATION.md](CONFIGURATION.md) | Every setting, as an environment variable or a command-line option |
| [DISCORD-SETUP.md](DISCORD-SETUP.md) | Creating the bot, intents, the invite link, rate limits and Discord's Developer Policy |
| [USING-THE-TOOLS.md](USING-THE-TOOLS.md) | Offering fewer tools, confirming destructive ones, long scans and the console |
| [HTTP-SERVER.md](HTTP-SERVER.md) | How the HTTP server is locked down, and the `/tools` page |
| [CONTAINER.md](CONTAINER.md) | Running it in Docker |
| [BOT-PROFILE.md](BOT-PROFILE.md) | The online status, the writing voice, the bot's name and the `/botname` command |

## Reference

| Document | What it covers |
|---|---|
| [TOOLS.md](TOOLS.md) | Every tool, mapped to the NetCord method behind it |
| [PERMISSIONS.md](PERMISSIONS.md) | The Discord permissions each tool needs. It is generated, so don't edit it by hand. |
| [API-COVERAGE.md](API-COVERAGE.md) | Every operation in Discord's API, and the tool that covers it or the reason it doesn't |
| [API-DEPTH.md](API-DEPTH.md) | The query parameters and body fields Discord offers for each covered operation, compared with the tools |

## Project notes

| Document | What it covers |
|---|---|
| [../PLAN.md](../PLAN.md) | The plan, the design and the phases |
| [REQUIREMENTS.md](REQUIREMENTS.md) | What must be true (`R-xxx`), where each requirement came from, and how it is checked |
| [FINDINGS.md](FINDINGS.md) | What was learned about how Discord behaves (`F-xxx`) |
| [LIVE-TEST-RESTORE.md](LIVE-TEST-RESTORE.md) | How the live test server is put back after a run that could not do it itself |
| [../CONTRIBUTING.md](../CONTRIBUTING.md) | How to build, test and send a change |
| [LIVE-TEST-FIXTURES.md](LIVE-TEST-FIXTURES.md) | What the live test needs on Discord: a server, three bots and what a person sets up once |
| [../SECURITY.md](../SECURITY.md) | How to report a security problem |
| [../PRIVACY.md](../PRIVACY.md) | What data Chordly handles, logs and stores |
