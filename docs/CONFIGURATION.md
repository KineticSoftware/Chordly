# Configuration

Chordly has three ways to receive a setting. From strongest to weakest:

1. A command-line option, such as `--discord-token-file C:\secrets\bot-token`.
2. An environment variable that starts with `CHORDLY_`, such as `CHORDLY_DISCORD_TOKEN_FILE`.
3. The default.

.NET's own form on the command line, such as `--Discord:Tools:ReadOnly=true`, also wins over the variable. An option wins over it.

This page explains the first two, then lists every setting.

## Settings as command-line options

Every `CHORDLY_` variable can be passed as an option. Drop the prefix, write the name in lower case and use dashes. Only that spelling works. `--Tool-Groups` and `--tool_groups` are refused. An option wins over the variable of the same name.

| Variable | Option |
|---|---|
| `CHORDLY_DISCORD_TOKEN_FILE` | `--discord-token-file C:\secrets\bot-token` |
| `CHORDLY_PERSONA_FILE` | `--persona-file C:\voices\persona.md` |
| `CHORDLY_READONLY` | `--readonly` (no value means `true`, and `--readonly=false` turns it off) |
| `CHORDLY_TOOL_GROUPS` | `--tool-groups Messages,Channels` |

The value follows the option or is attached with `=`, as in `--persona-file=persona.md`. An empty value, as in `--readonly=`, is refused: it would hide the variable and then count as not set. That means a client can be added without any environment variables:

```powershell
claude mcp add discord -- dnx Chordly --yes --discord-token-file C:\secrets\bot-token --persona-file C:\voices\persona.md
```

An option that isn't a setting is refused at start-up with a message such as `Unknown option '--read-only'`. A typo can't silently leave a setting off. An argument that belongs to no option is refused too. The message never repeats a value, in case it is a secret. Errors about an unknown transport, tool group or listen address repeat what you typed only when it is too short to be a token, or is plainly an address.

`--help` lists every option.

Put the token in a file (`--discord-token-file`) rather than passing it as `--discord-token`. Command lines are visible in process listings.

The options that run commands (`--print-invite`, `--doctor`, `--client-config`, `--healthcheck`, `--version` and the rest) take a value the same two ways. The host's own `--Section:Key=value` settings work too, as do `--urls`, `--environment`, `--contentRoot` and `--applicationName`. `--urls` is the listen address. `--url` wins over it, and it wins over `CHORDLY_HTTP_URL`.

## Tokens from files

Either token can come from a file instead of the environment. That keeps it out of `docker inspect`, process listings and shell history.

| Variable | Meaning |
|---|---|
| `CHORDLY_DISCORD_TOKEN_FILE` | Path of a file holding the bot token. Used instead of `CHORDLY_DISCORD_TOKEN`. |
| `CHORDLY_HTTP_TOKEN_FILE` | Path of a file holding the HTTP bearer token. Used instead of `CHORDLY_HTTP_TOKEN`. |

The rules:

- Set a variable or its `_FILE` twin, not both.
- A trailing newline and surrounding quotes in the file are ignored.
- A file that is missing, unreadable or empty stops the server at start-up. The message names the variable and the path, never the contents. A path is left out when it could be a token typed in the wrong place: 16 characters or more, not a full path, and not a file that is there. A bot token has no slashes, so a bot token path with a slash in it is shown. A persona or picture path is also shown when it has a short file extension, such as `.md` or `.png`. `--client-config` refuses a path that is left out, because it would print it.
- The file is read once, when the server starts. Restart the server after you change a token.

A setting that is not a token and holds what looks like a bot token stops Chordly with a message, before anything is printed or sent. That covers options, variables, `appsettings.json`, the `Discord`, `Logging` and `Kestrel` sections and .NET's own host settings, and keeps a token typed in the wrong place out of errors, out of `--client-config` and out of the bot's public profile.

Docker and Kubernetes secrets are files in `/run/secrets`, and the compose file uses them. See [CONTAINER.md](CONTAINER.md).

## All settings

### Connection

| Variable | Meaning |
|---|---|
| `CHORDLY_DISCORD_TOKEN` | The bot token. No quotes. |
| `CHORDLY_DISCORD_TOKEN_FILE` | A file holding the bot token, instead of the variable above. |
| `CHORDLY_DISCORD_GUILD_ID` | An optional default server, so tool calls can leave `guildId` out. |
| `CHORDLY_TRANSPORT` | `stdio` (the default) or `http`. The option is `--transport`. |
| `CHORDLY_HTTP_URL` | Where the HTTP server listens. The default is `http://127.0.0.1:8085`. The option is `--url`. |

### Where the bot may act

Neither is set by default, so an existing setup does not change.

| Variable | Meaning |
|---|---|
| `CHORDLY_ALLOWED_GUILD_IDS` | Server IDs, comma-separated. The bot acts only in these. A call that names a channel, webhook or invite of another server is refused too. |
| `CHORDLY_DIRECT_MESSAGES` | `true`, `false`, or user IDs, comma-separated. Unset means `true`, except that a server list makes it `false`. |

The check sits where requests leave for Discord, so it covers every tool. A refused call sends nothing that changes anything. To place a channel, webhook or invite, the server first reads it once. The default server must be on the list. With a list set, `get_monetization` lists entitlements for one server only: the `guildId` given, or else the default server. Purchases users made for themselves belong to no server, so that list leaves them out.

The limit is about where the bot acts. It does not stop `/botname` being registered for the application, and the operator's start-up log still names every server the bot is in.

### HTTP server

These are explained in [HTTP-SERVER.md](HTTP-SERVER.md).

| Variable | Meaning |
|---|---|
| `CHORDLY_HTTP_TOKEN` | The bearer token clients send. 16 characters or more. Required to listen beyond loopback. |
| `CHORDLY_HTTP_TOKEN_FILE` | A file holding that token. |
| `CHORDLY_HTTP_ALLOWED_ORIGINS` | Browser origins allowed to call the server, comma separated. |
| `CHORDLY_HTTP_ALLOWED_HOSTS` | Host names the server answers to, comma separated. Use it behind a reverse proxy. |
| `CHORDLY_HTTP_TOOLS_PAGE` | `false` removes the `/tools` page. It is on by default. |

### Which tools are offered

These are explained in [USING-THE-TOOLS.md](USING-THE-TOOLS.md).

| Variable | Meaning |
|---|---|
| `CHORDLY_TOOL_GROUPS` | Offer only these groups, for example `Messages,Channels`. Names are as in [PERMISSIONS.md](PERMISSIONS.md). |
| `CHORDLY_READONLY` | `true` offers only the tools that change nothing. |
| `CHORDLY_CONFIRM_DESTRUCTIVE` | `true` makes the server ask you before it runs a destructive tool, and refuse the call when it cannot ask. |
| `CHORDLY_PREVIEW` | `true` changes nothing: a tool reports the first change it would have made. |

### Showing the bot as online

These are explained in [BOT-PROFILE.md](BOT-PROFILE.md).

| Variable | Meaning |
|---|---|
| `CHORDLY_PRESENCE_ENABLED` | `false` keeps the server REST-only, so the bot shows offline. The default is `true`. |
| `CHORDLY_PRESENCE_STATUS` | `online` (the default), `idle` or `dnd`. |
| `CHORDLY_PRESENCE_HOLD_SECONDS` | Seconds a shown mood is kept before a different one replaces it. The default is `30`. `0` turns the hold off. The most is `3600`. |
| `CHORDLY_PRESENCE_ACTIVITY` | A fixed custom status of up to 128 characters, instead of the changing one. |

### Writing voice

| Variable | Meaning |
|---|---|
| `CHORDLY_PERSONA_FILE` | Path of your own persona file, up to 2000 characters, instead of the shipped `persona.md`. Read once when the server starts. |
| `CHORDLY_PERSONA_ENABLED` | `false` sends no persona, even when a file is present. |

### Bot name and profile

| Variable | Meaning |
|---|---|
| `CHORDLY_BOT_APPLY_IDENTITY` | `true` applies the values below to `CHORDLY_DISCORD_GUILD_ID` at start-up. |
| `CHORDLY_BOT_NICKNAME` | The nickname in the server, up to 32 characters. |
| `CHORDLY_BOT_BIO` | The server profile bio, up to 190 characters. |
| `CHORDLY_BOT_AVATAR_PATH`, `CHORDLY_BOT_BANNER_PATH` | Local PNG, JPEG or GIF files, up to 8 MB each. |
| `CHORDLY_COMMANDS_ENABLED` | `true` registers the `/botname` command and listens for it. |
| `CHORDLY_COMMANDS_ENFORCE_IDENTITY` | `true` puts every remembered name back at start-up if Discord shows something else. Off by default. |
| `CHORDLY_DATA_DIR` | The folder for `identities.json`. The default is `Chordly` in the local application data folder. A container needs a volume here. |

### Other settings

A few settings have no `CHORDLY_` name. They are .NET configuration keys, and you set them with a double underscore.

| Setting | Meaning |
|---|---|
| `Discord__ToolCallTimeoutSeconds` | The time limit of one tool call. The default is `120`. `0` turns the limit off. A call that reaches it returns a retryable error instead of hanging. |
| `Logging__LogLevel__NetCord` | `Debug` shows every request to Discord. |
| `Logging__LogLevel__Chordly.Tools` | `Warning` shows only failed tool calls. |
| `Logging__LogLevel__Chordly.Hosting.Stdio` | `Trace` shows every message read and sent over stdio, with what is in it. |

## A starter file

`.env.example` in the repository lists the common settings. Copy it to `.env` for local use. Git ignores `.env`, and you should never commit a real token.
