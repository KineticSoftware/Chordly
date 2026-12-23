# The HTTP server

With `--transport http`, Chordly runs a long-lived server on `http://127.0.0.1:8085/mcp`. The health check is at `/healthz`.

The tools can ban members and delete channels, so the server is locked down by default.

## What is locked down

- It listens on loopback. It only answers requests whose `Host` is a loopback name. That stops DNS rebinding from a web page.
- A request that carries an `Origin` header (a browser) is refused unless the origin is in `CHORDLY_HTTP_ALLOWED_ORIGINS`, comma separated. MCP clients send no `Origin`.
- To listen beyond loopback (a container, another machine) you must set `CHORDLY_HTTP_TOKEN`. It needs 16 characters or more. The server refuses to start without it. This covers every way of giving the address, `--urls` and `Kestrel:Endpoints` settings included. A host that is neither `localhost` nor an IP address counts as the network, because the web server listens on every address for it.
- Clients then send `Authorization: Bearer <token>`.
- Addresses and `Kestrel` settings are read once, at start-up. Restart the server after changing them. A renewed certificate file is still picked up.
- `CHORDLY_HTTP_ALLOWED_HOSTS` also pins the accepted `Host` names, for example behind a reverse proxy.
- `/healthz` never needs a token.
- Put TLS in front, with a reverse proxy, when the traffic leaves the machine. The bearer token is sent in clear over plain HTTP.

## Where the token comes from

You invent it. Discord does not issue it. It is a shared secret that you give to the server and to each client.

Generate a strong one (48 hex characters):

```powershell
[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24)).ToLower()
```

Give it to the server with `$env:CHORDLY_HTTP_TOKEN = "<token>"`, or through the container's environment or env file. Then give it to the client:

```powershell
claude mcp add discord --transport http http://127.0.0.1:8085/mcp --header "Authorization: Bearer <token>"
```

Keep it out of git, like the bot token. On a loopback-only server for your own use, the token is optional.

The token can also live in a file. See [CONFIGURATION.md](CONFIGURATION.md).

## The tools page

With the HTTP transport, `http://127.0.0.1:8085/tools` shows a read-only page of every tool the server offers. The version of the server is in a chip next to the heading.

The page groups the tools by area, such as Channels, Emojis, Identity and Members. Inside each area it splits them into Read, Write and Destructive tools. For each tool it shows what it does, the Discord permissions it needs and its parameters.

The page is built from the running server's own tool list, so it always matches the code. It respects `CHORDLY_TOOL_GROUPS` and `CHORDLY_READONLY`. It lists metadata only. It shows no Discord data, and nothing on it can be called. To try a tool, use an MCP client.

A browser can't send a bearer header, so `/tools` is served without `CHORDLY_HTTP_TOKEN`, like `/healthz`. The Host and Origin checks still apply. The page sends a Content-Security-Policy that forbids scripts. Everything else still needs the token.

The page is on in the container image and the compose file. Open `http://127.0.0.1:8085/tools` once the container is up. Set `CHORDLY_HTTP_TOOLS_PAGE=false` to remove the page. It then needs the token like any other path. Do that when the port is open beyond your own machine.
