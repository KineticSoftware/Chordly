# Connect a client

Every client needs the same two things.

1. How to start the server (stdio, with the `dnx` command), or where it is (HTTP, at `http://127.0.0.1:8085/mcp` with the bearer token from `CHORDLY_HTTP_TOKEN`).
2. The bot token, as `CHORDLY_DISCORD_TOKEN`.

Keep tokens out of files you commit.

## Print your settings

`--client-config` writes the settings for one client, ready to paste. It takes `claude-code`, `claude-desktop`, `cursor` or `codex`. It never prints a token: you get `YOUR_BOT_TOKEN` to replace, or the path of your token file if you use one. It makes no call to Discord.

```powershell
dnx Chordly --yes -- --client-config claude-desktop
```

The settings you have in force come along, from `CHORDLY_` variables and from options on the same command line. So do `Discord__` variables and `--Discord:` options. Tokens never do. For example, this prints a Codex entry that offers only the message tools and reads the token from a file:

```powershell
dnx Chordly --yes -- --client-config codex --tool-groups Messages --discord-token-file C:\secrets\bot-token
```

File and folder settings are written as full paths. The settings print to standard output and the notes about them to standard error, so you can redirect the settings to a file. Windows PowerShell 5.1 writes such a file as UTF-16, which a client may not read, so redirect in PowerShell 7 or copy the text from the window there. The `claude mcp add` command is written for PowerShell on Windows, and a value that holds a double quote needs PowerShell 7.3 or later. With `--transport http`, only `claude-code` is covered, and the command shows the server's address.

The rest of this page shows the same settings by hand.

## Claude Code

```powershell
claude mcp add discord --env CHORDLY_DISCORD_TOKEN=YOUR_BOT_TOKEN -- dnx Chordly --yes
```

Claude Code keeps that token in its own settings. To keep it in a file instead, use the file option (see [CONFIGURATION.md](CONFIGURATION.md)):

```powershell
claude mcp add discord -- dnx Chordly --yes --discord-token-file C:\secrets\bot-token --persona-file C:\voices\persona.md
```

## Claude Desktop

Edit `claude_desktop_config.json`:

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

## Cursor

Edit `.cursor/mcp.json`, or the global `~/.cursor/mcp.json`:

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

## Codex

Edit `~/.codex/config.toml`:

```toml
[mcp_servers.chordly]
command = "dnx"
args = ["Chordly", "--yes"]

[mcp_servers.chordly.env]
CHORDLY_DISCORD_TOKEN = "YOUR_BOT_TOKEN"
```

## n8n

The MCP Client Tool node talks to a running HTTP server. Set it up like this:

- Endpoint: `http://HOST:8085/mcp`
- Transport: HTTP Streamable
- Authentication: a Bearer token holding `CHORDLY_HTTP_TOKEN`

If n8n runs in a container, `HOST` is usually `host.docker.internal`. The server only answers host names listed in `CHORDLY_HTTP_ALLOWED_HOSTS`, so add that name there.

## A note on client settings

Client settings change between releases. If a field isn't where this page says, the client's own MCP documentation wins. The server side stays the same.
