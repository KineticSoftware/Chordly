# Security policy

## Reporting a vulnerability

Please report security problems privately, not in a public issue. Use [GitHub's private vulnerability reporting](https://github.com/KineticSoftware/Chordly/security/advisories/new). Include what you found, the version (`dnx Chordly --yes -- --version`, or the first lines of the start-up log), and the steps to reproduce it.

Do not include real secrets (a bot token, the HTTP token or a webhook address) or other people's messages. If a secret was exposed, reset or delete it first. Test only with your own bot, on a Discord server you control.

You can expect an acknowledgement within 7 days and a first assessment within 14. Please keep the problem private until a fix is released, or for 90 days, whichever comes first. We can agree on another date if one of us needs it. A confirmed problem gets a new release and a published GitHub security advisory, which credits you unless you prefer not to be named.

## Supported versions

Only the latest release receives security fixes. That covers the NuGet package and the container image. Older ones are not rebuilt.

## What is in scope

- The server's handling of tokens and secrets (the bot token, the HTTP bearer token and webhook addresses), including logging at the default level.
- The HTTP transport: the bearer-token check, the host and origin checks, and what is exposed without a token.
- A way around a limit the operator set: `CHORDLY_ALLOWED_GUILD_IDS`, `CHORDLY_DIRECT_MESSAGES`, `CHORDLY_READONLY`, `CHORDLY_TOOL_GROUPS`, `CHORDLY_PREVIEW` or `CHORDLY_CONFIRM_DESTRUCTIVE`.
- A tool that uses a Discord permission it does not declare, that changes something while marked read-only, or that acts on a different server than the one asked for.
- Discord content that escapes the way Chordly marks it as untrusted. An example is message text that closes its own code fence and passes as a separate message or as Chordly's own output.
- A picture or sound address that makes Chordly connect to a private or internal address.
- The published NuGet package, the container image, and the workflows that build them.

Problems in Discord itself, in NetCord or in the MCP client belong to those projects; tell us if Chordly makes one of them worse.

## What is by design

- **A model can follow text it reads on Discord.** This is a known risk of any tool that reads other people's text. Chordly marks message text, embeds and polls as untrusted and tells clients not to follow instructions in messages, but it cannot enforce that. Names, topics and audit log reasons are not marked. The settings below limit the damage, and so do your client's approval prompts.
- **`/healthz` and the `/tools` page answer without a token.** They hold no Discord data. `CHORDLY_HTTP_TOOLS_PAGE=false` removes the page.
- **A loopback server without `CHORDLY_HTTP_TOKEN` trusts every program on that machine.**
- **The default log shows the start of long arguments, such as a message you send.** Secrets are hidden by the argument's name only, so one typed into a message can appear. More detailed logging can record full messages and secrets. See [PRIVACY.md](PRIVACY.md).
- **`CHORDLY_READONLY` and `CHORDLY_TOOL_GROUPS` limit the tools.** The `/botname` command and the start-up identity, when you turn them on, still change the bot's name and profile.

## Running it safely

- Give the bot only the permissions its tools need, and never Administrator. See [DISCORD-SETUP.md](docs/DISCORD-SETUP.md).
- Limit the servers it may act in with `CHORDLY_ALLOWED_GUILD_IDS`. See [CONFIGURATION.md](docs/CONFIGURATION.md).
- Offer fewer tools with `CHORDLY_READONLY=true` or `CHORDLY_TOOL_GROUPS`. Read-only mode is a good choice for a server whose members you do not trust. See [USING-THE-TOOLS.md](docs/USING-THE-TOOLS.md).
- Set `CHORDLY_CONFIRM_DESTRUCTIVE=true` to be asked before a destructive tool runs. If your client cannot ask, the call is refused.
- Keep the HTTP transport on loopback, and set `CHORDLY_HTTP_TOKEN` if other people use the machine. Beyond loopback the token is required. Put TLS in front there, because plain HTTP sends the token in clear. See [HTTP-SERVER.md](docs/HTTP-SERVER.md).
- Keep token files out of version control.
