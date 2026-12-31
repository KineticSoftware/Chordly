# Setting up the Discord bot

Chordly runs with your own bot. This page covers creating it, inviting it, and the Discord rules that apply.

## Create the bot and copy its token

1. Open the [Discord Developer Portal](https://discord.com/developers/applications).
2. Choose *New Application*.
3. Open the *Bot* page and choose *Reset Token*.
4. Copy the token. Discord shows it once.

The token is a password for the bot. Keep it out of git, and never paste it into a chat. [Discord's own guide](https://discordjs.guide/legacy/preparations/app-setup) walks through the same steps with pictures.

## Message Content intent

To read what other people wrote, switch on *Message Content Intent* on the Bot page. Without it, Discord blanks the text, embeds, polls and attachments of other people's messages. The message tools add a notice saying so, and Discord refuses the server-wide search altogether.

## Invite the bot with the least permissions

The bot never needs Administrator. Every tool lists the exact Discord permissions it uses in [PERMISSIONS.md](PERMISSIONS.md). The OAuth2 scope is `bot` only.

Print an invite link that asks only for the tool groups you use. The command reads the bot's application ID from the token. Nothing is sent to Discord.

```powershell
$env:CHORDLY_DISCORD_TOKEN = "YOUR_DISCORD_BOT_TOKEN"
dnx Chordly --yes -- --print-invite --groups Messages,Channels --guild YOUR_SERVER_ID
```

From a source checkout, the same command is:

```powershell
dotnet run --project src/Chordly -- --print-invite --groups Messages,Channels --guild YOUR_SERVER_ID
```

On macOS or Linux, set the variable with `export CHORDLY_DISCORD_TOKEN="YOUR_DISCORD_BOT_TOKEN"`.

Adding `--include-optional` also asks for the permissions some tools use only in special cases. One example is Manage Messages, which lets the bot delete other people's messages. You can open the link again with a different set at any time to widen or shrink the bot's rights.

## Check your setup

`--doctor` looks over the whole setup and says what is wrong with it. It only reads from Discord and changes nothing.

```powershell
dnx Chordly --yes -- --doctor
```

It checks:

- the settings, and that Discord accepts the token
- that the bot's pictures load, when they are set to apply at start-up
- the Message Content and Server Members intents, when a tool you offer needs them
- which servers the bot is in, including the default server and the allowed list
- the bot's permissions against the tools you offer, naming each missing one and the tools that need it
- whether the bot is timed out
- which roles stand above the bot's, because it cannot manage them or moderate their members

Where permissions are missing, it prints a link that adds them and keeps what the bot's own role already holds. Give it the same settings as your server, such as `--tool-groups` or `--readonly`, so it checks the same tools. A `PROBLEM` line means something will not work, and the command then ends with exit code 1. A `warning` line means part of the server works less well. It checks permissions across the whole server, so a channel can still take one away. The `get_permissions` tool answers for one channel. With many servers, it looks into 10 of them, the default server first.

## Rate limits

The library waits out Discord's rate limits and retries. Each tool call has a time limit, `Discord__ToolCallTimeoutSeconds`, which is 120 seconds by default. `0` turns the limit off. A call that reaches it returns a retryable error instead of hanging.

## Using it within Discord's Developer Policy

You run Chordly with your own bot, so you are responsible for following [Discord's Developer Policy](https://support-dev.discord.com/hc/en-us/articles/8563934450327-Discord-Developer-Policy). These are the rules that matter most here:

- **Do not use message content to train AI models.** The policy forbids it without Discord's express permission. Chordly passes messages to your MCP client so it can answer you. Do not use a client, plugin or workflow that trains or fine-tunes a model on them.
- **Use the data only for what the bot does.** Do not mine or scrape servers, profile users, or pass what you read to data brokers, advertisers or anyone who monetises it.
- **Contact people only with their permission.** Direct messages (`send_private_message`) must relate to what the bot is for. Do not send unsolicited or promotional messages. Do not contact people outside Discord with data from the API.
- **Do not inflate activity.** Do not automate messages to keep a server looking active or to pad membership.
- **Respect Discord's safety features.** The bot must accept being blocked or removed. Do not work around members' privacy settings, such as direct messages that are turned off.
- **Give people a way to report problems** with your bot, and act on the reports.

This is a summary, not legal advice. The policy and the [Developer Terms of Service](https://support-dev.discord.com/hc/en-us/articles/8562894815383-Discord-Developer-Terms-of-Service) are what count, and they can change.
