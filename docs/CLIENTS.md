# Connect a client

Every client needs the same two things.

1. How to start the server (stdio, with the `dnx` command), or where it is (HTTP, at `http://127.0.0.1:8085/mcp` with the bearer token from `CHORDLY_HTTP_TOKEN`).
2. The bot token, as `CHORDLY_DISCORD_TOKEN`.

Keep tokens out of files you commit.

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
