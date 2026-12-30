# The bot's status, voice and profile

This page covers how the bot looks in your server and how the agent writes for it.

## Showing the bot as online

Discord lists a bot as online only while it holds a gateway connection. The tools use REST alone, so without a connection the bot shows offline in the member list even while the server works.

So the server opens a gateway connection with no intents. Nothing privileged and no events. It is used only to carry the status. It is on by default for both transports. With stdio the bot is online only while a client has the server open, so use `--transport http` for a bot that stays online.

The status is a small cute message that follows what the bot is doing. It is never the name of the tool.

- idle: "mrrp… waiting for headpats :3"
- reading: "sniffing through the chat, nya~ 👀"
- writing: "typing with tiny paws ✍️ nya~"
- handling something destructive: "claws out… careful paws 😼"

Each kind has several phrases, and the bot picks one at random. A shown mood is kept for 30 seconds before a different one replaces it. That stops the status flickering when an agent alternates reads and writes. A destructive call still changes it at once, though never closer than five seconds after the last change, which keeps within Discord's presence rate limit. The bot goes back to idle 20 seconds after the last call.

| Variable | Meaning |
|---|---|
| `CHORDLY_PRESENCE_ENABLED` | `false` keeps the server REST-only, so the bot shows offline. The default is `true`. |
| `CHORDLY_PRESENCE_STATUS` | `online` (the default), `idle` or `dnd`. |
| `CHORDLY_PRESENCE_HOLD_SECONDS` | Seconds a shown mood is kept before a different one replaces it. The default is `30`. `0` turns the hold off. The most is `3600`. |
| `CHORDLY_PRESENCE_ACTIVITY` | A fixed custom status of up to 128 characters, instead of the changing one. |

## Giving the agent a writing voice

MCP lets a server send `instructions` when a client connects. Clients such as Claude Code add them to the agent's context. The server uses this to tell the agent how to write the text it posts to Discord.

The text is the file `persona.md` that ships next to the app. In the container it is `/app/persona.md`. It asks for a clear, professional and friendly voice. It keeps to the tone: facts, mentions, IDs, numbers and moderation notices stay exact and plain, and formal records such as audit summaries stay professional. It leaves the agent's replies to you alone.

It is only an example. Write your own, such as a playful voice, a house style or another language, and point `CHORDLY_PERSONA_FILE` at it. Edit the file in place and restart the server to apply the change. With compose, copy it next to `docker-compose.yml` and uncomment the mount line to edit it without rebuilding the image. Delete it, or set `CHORDLY_PERSONA_ENABLED=false`, to run without a persona.

| Variable | Meaning |
|---|---|
| `CHORDLY_PERSONA_FILE` | Path of your own persona file, up to 2000 characters, instead of the shipped `persona.md`. Read once when the server starts. |
| `CHORDLY_PERSONA_ENABLED` | `false` sends no persona, even when a file is present. |

A configured file that is missing, unreadable, empty or over 2000 characters stops the server with a clear message. Start-up logs show `persona on` or `persona off`.

This is a request, not a guarantee. The protocol has no way to require it. A client may ignore the instructions, and they rank below the user's own instructions.

## Custom bot name and profile

Like larger bots, the server can present its own name in your server. Use the `edit_bot_identity` tool (nickname and bio) and the `get_bot_identity` tool. Or apply a name at start-up, which is off by default:

| Variable | Meaning |
|---|---|
| `CHORDLY_BOT_APPLY_IDENTITY` | `true` applies the values below to `CHORDLY_DISCORD_GUILD_ID` at start-up. |
| `CHORDLY_BOT_NICKNAME` | The nickname in the server, up to 32 characters. |
| `CHORDLY_BOT_BIO` | The server profile bio, up to 190 characters. |
| `CHORDLY_BOT_AVATAR_PATH`, `CHORDLY_BOT_BANNER_PATH` | Local PNG, JPEG or GIF files, up to 8 MB each. |

These settings are the only place that takes a file path. The `edit_bot_identity` tool can also set the avatar and banner of one server, from image data or an https address.

## The /botname slash command

This one is opt-in, and suits a server that stays up.

Members with **Manage Server** can rename the bot:

- `/botname set <name>`
- `/botname reset`
- `/botname show`
- `/botname bio [text]`

The reply is private to the person who ran it, and the audit log names them. The name is remembered per server in `identities.json`, so it survives restarts. A name set with the tools above goes into the same file. A name chosen in a server wins over `CHORDLY_BOT_NICKNAME`.

It is off by default. It needs a gateway connection (no intents, so no privileged intent either), and it only answers while the server is running. That suits `--transport http` or a container.

| Variable | Meaning |
|---|---|
| `CHORDLY_COMMANDS_ENABLED` | `true` registers `/botname` and listens for it. |
| `CHORDLY_COMMANDS_ENFORCE_IDENTITY` | `true` puts every remembered name back at start-up if Discord shows something else. Off by default. |
| `CHORDLY_DATA_DIR` | The folder for `identities.json`. The default is `Chordly` in the local application data folder. A container needs a volume here. |

The bot-only invite is enough. A server added with `scope=bot` alone shows the global `/botname` command (tested live), so you don't need to re-invite a bot that is already there. If you would rather grant the scope explicitly, this adds `applications.commands`:

```powershell
dotnet run --project src/Chordly -- --print-invite --commands
```
