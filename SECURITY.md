# Security policy

## Reporting a vulnerability

Please report security problems privately, not in a public issue. Use GitHub's private vulnerability reporting: open the repository's **Security** tab and choose **Report a vulnerability**. Include what you found, the version (`chordly --version`), and the steps to reproduce it. Do not include a real bot token; if one was exposed, reset it in the Discord developer portal first.

You can expect an acknowledgement within a few days and a fix or a reasoned answer afterwards. Fixes are released as a new version and credited in the release notes unless you prefer not to be named.

## Supported versions

Only the latest release receives security fixes.

## What is in scope

- The server's handling of tokens and secrets (the bot token and the HTTP bearer token), including logging.
- The HTTP transport: the bearer-token check, the host and origin checks, and what is exposed without a token.
- A tool that can do more than the Discord permissions it declares, or that acts on a different server than the one asked for.
- Content read from Discord reaching the model in a way that lets message text act as an instruction to the server.

Problems in Discord itself, in NetCord or in the MCP client belong to those projects; tell us if Chordly makes one of them worse.

## Running it safely

The guides explain the settings that matter ([CONFIGURATION.md](docs/CONFIGURATION.md), [HTTP-SERVER.md](docs/HTTP-SERVER.md) and [DISCORD-SETUP.md](docs/DISCORD-SETUP.md)): give the bot only the permissions its tools need (never Administrator), keep the HTTP transport on loopback or protect it with `CHORDLY_HTTP_TOKEN`, keep token files out of version control, and use `CHORDLY_READONLY=true` or `CHORDLY_TOOL_GROUPS` to offer fewer tools.
