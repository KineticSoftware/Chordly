# Privacy policy

Last updated: 2027-01-01

Chordly is open-source software that you run yourself, with your own Discord bot. The project runs no hosted service for it. Today, Chordly sends no telemetry, analytics or crash reports to the project or its contributors. The tools you run it with are separate: the .NET SDK, which provides `dnx`, sends usage data to Microsoft unless you set `DOTNET_CLI_TELEMETRY_OPTOUT=true`, and NuGet or GitHub's container registry sees your download.

## Telemetry in later versions

The project reserves the right to collect telemetry in a later version. Before a version that does so is released, this policy will be updated to say what is collected, why, where it goes and what choices you have, and the release notes will mention it.

## What Chordly handles

To do what you ask, Chordly reads and changes data in the Discord servers your bot is in, and in direct messages the bot sends or reads. Depending on the tools you use and the permissions you give the bot, this includes messages and attachments, user names, nicknames, IDs and roles, server and channel settings, invites, audit log entries and bans.

Chordly also handles the secrets you give it: the bot token and, if you use HTTP, the access token for the server.

## Where the data goes

- **To Discord.** Chordly calls Discord's API. By default it also keeps a Gateway connection open to show the bot as online, with a status others can see that hints at whether it is reading, writing or deleting. The `/botname` command, when you turn it on, uses that connection too, and records who used it in the audit log. [Discord's privacy policy](https://discord.com/privacy) covers what Discord does with that data.
- **To your MCP client.** The result of each tool call goes to the client that asked for it. The client, and the AI model provider behind it, may receive and store what it contains, including other people's messages. A result can also hold a secret, such as the address of a webhook you just created. Their privacy policies apply.
- **To a web address you give.** When a tool is given an `https` address for a picture or sound to upload (an emoji, sticker, sound, icon, avatar, banner or cover), Chordly downloads it. That site sees the request and your network address. Addresses for pictures in an embed, or for the avatar on a single webhook message, are passed to Discord instead.

## What is stored

- **Bot identity.** The nickname and bio set for the bot in a server, by you or with `/botname`, are saved with the server's ID in `identities.json`. The file is in the data folder: `CHORDLY_DATA_DIR`, or a `Chordly` folder in your user's application data. In the container example it is the `chordly-data` volume.
- **Logs.** Chordly writes logs to the console: standard error over stdio, mostly standard output over HTTP. There is a line for each tool call, with the tool's name and its arguments. Long values are cut short, but **the start of a message you send, names and IDs can appear**. Arguments named like a token, secret, password or webhook address are hidden. Hiding goes by the argument's name only, so a secret typed into a message or another argument can appear. Error messages can appear too. The log also shows the bot's name and ID and the servers it is in, and in HTTP mode the method, path and network address of a refused request. Whatever runs Chordly, such as your MCP client or Docker, may keep these logs.

Chordly does not save the messages or member lists it reads to disk. Logging more detail than the default can record much more, including message text and secrets.

## Your choices

- Log less with `Logging__LogLevel__Chordly.Tools=None`, which stops the line for each tool call. The example `docker-compose.yml` passes only the variables it lists, so add this one there.
- Turn direct messages off with `CHORDLY_DIRECT_MESSAGES=false`, and limit the servers with `CHORDLY_ALLOWED_GUILD_IDS`.
- Set `CHORDLY_PRESENCE_ENABLED=false` to turn off the bot's online status.
- Limit what Chordly can reach with the bot's permissions, and what it offers with `CHORDLY_READONLY=true` or `CHORDLY_TOOL_GROUPS`. See [CONFIGURATION.md](docs/CONFIGURATION.md).
- To remove the stored identity, stop Chordly, then delete `identities.json` and any `identities.json.corrupt-*` copies, or the volume. The name and bio already set on Discord stay until you change them there.
- Remove the bot from a server, or reset its token in the Discord developer portal, to end its access.

## If you run a bot for other people

You decide which server data Chordly reads and where it goes, so you are responsible for telling the people in your server. Discord's [Developer Policy](https://support-dev.discord.com/hc/en-us/articles/8563934450327-Discord-Developer-Policy) and [Developer Terms of Service](https://support-dev.discord.com/hc/en-us/articles/8562894815383-Discord-Developer-Terms-of-Service) apply to you.

## Questions and changes

Ask in a [GitHub issue](https://github.com/KineticSoftware/Chordly/issues). Report a security problem privately, as [SECURITY.md](SECURITY.md) describes. Changes to this policy appear in this file's history.
