# Restoring the live test server

The live test changes its Discord server and puts it back itself. A run that is cancelled, times out or loses its runner cannot be relied on to do that: GitHub kills it within seconds. So the server is put back separately, by `LiveRestoreJob` under `tests/Chordly.Tests/Live/`. It needs no memory of the run that was stopped, reads before it writes, sends only what differs, and does nothing when all is right.

## When it runs

| Workflow | When |
|---|---|
| `live.yml`, job `restore` | Before every live test. The test waits for it, and does not run if it fails. |
| `live-restore.yml` | After every live test, however it ended, and by hand: Actions, Live restore, Run workflow. |

Both call `restore-live-server.yml`, and both take turns with the live tests. A failure after a run for a pull request is not shown on the pull request: it is a red Live restore run under Actions. The next live test then fails at its `restore` job if the cause is still there.

## Setting it up

It uses the repository secrets of the live test: `DISCORD_TEST_BOT_TOKEN` and `DISCORD_TEST_GUILD_ID`, and `DISCORD_TEST_BOT_TOKEN_2`, `_3` and `_4`, `DISCORD_TEST_MEMBER_TOKEN` and `DISCORD_TEST_BAN_USER_ID` if you have them. The test bots need the permissions the live test needs.

How the server should be set up is given in repository **variables** (Settings, Secrets and variables, Actions, Variables). Each is named `CHORDLY_LIVE_SERVER_` followed by a name below. None of the values is written in the repository. GitHub shows variables to people with access to the repository, not to the public.

- A variable that is not set, or is empty, leaves its setting alone. The log lists those.
- The word `none`, however it is written, means that the setting is empty: no description, no channel, no picture. An empty list is only ever `none`.
- A value that cannot be right stops the run before anything is changed. The log names the variable, not the value.
- Channels are given by name. A name that no channel has, or more than one, is reported and not sent.

A **hidden** value is passed to the restore as a secret, so GitHub prints `***` where it would appear in a log. GitHub does that for every occurrence of the text, so a channel called `general`, or the word `none` in a hidden variable, is replaced all through that job's log. The other values are plain words and numbers, and show as they are.

| Variable | Takes | Hidden |
|---|---|---|
| `NAME` | 2 to 100 characters | Yes |
| `DESCRIPTION` | Text, or `none` | Yes |
| `ICON` | A picture as base64 (below), or `none` | Yes |
| `SYSTEM_CHANNEL` | A text channel's name, or `none` | Yes |
| `RULES_CHANNEL` | The same | Yes |
| `UPDATES_CHANNEL` | The same | Yes |
| `SAFETY_ALERTS_CHANNEL` | The same | Yes |
| `AFK_CHANNEL` | A voice channel's name, or `none` | Yes |
| `WIDGET_CHANNEL` | A channel's name, or `none` | Yes |
| `WELCOME_DESCRIPTION` | Up to 140 characters, or `none` | Yes |
| `WELCOME_CHANNELS` | `none`, or up to five lines of `channel name \| description \| emoji`. The description is 1 to 50 characters. The emoji may be left out, and is a Unicode emoji or `:name:` of one of the server's own. | Yes |
| `ONBOARDING_CHANNELS` | Channel names with commas between them, or `none` | Yes |
| `BOT_NICKNAME` | Up to 32 characters, or `none` | Yes |
| `DISCOVERY_SPLASH` | `none` only | No |
| `VERIFICATION_LEVEL` | `none`, `low`, `medium`, `high` or `very_high` | No |
| `NOTIFICATIONS` | `all_messages` or `only_mentions` | No |
| `CONTENT_FILTER` | `disabled`, `members_without_roles` or `all_members` | No |
| `LOCALE` | A locale, such as `en-US` | No |
| `AFK_TIMEOUT` | `60`, `300`, `900`, `1800` or `3600` (seconds) | No |
| `BOOST_BAR` | `true` or `false` | No |
| `SYSTEM_CHANNEL_FLAGS` | The messages to hide, with commas between them: `join_messages`, `boost_messages`, `setup_tips`, `join_sticker_buttons`, `role_subscription_messages`, `role_subscription_sticker_buttons`. Or `none`. | No |
| `WIDGET` | `true` or `false` | No |
| `WELCOME_SCREEN` | `true` or `false` | No |
| `ONBOARDING` | `true` or `false` | No |
| `ONBOARDING_MODE` | `default` or `advanced` | No |

Set only what the server can have. The welcome screen and onboarding, for example, need a Community server: with a setting that Discord will not keep, every restore fails, and no live test runs after a failed one. Do set `RULES_CHANNEL` on a Community server: a stopped run can leave the server using a test channel for its rules, and Discord does not delete that channel until the server points elsewhere.

### The icon

The icon is a PNG, JPEG or GIF as one line of base64. A variable holds at most 48 KB, so the file can be about 36 KB. This makes the line in PowerShell and puts it on the clipboard:

```powershell
[Convert]::ToBase64String([IO.File]::ReadAllBytes("$PWD\icon.png")) | Set-Clipboard
```

Discord gives no way to ask what was uploaded, only the file it keeps. The restore compares that file with yours, byte for byte. Use the file Discord serves, saved from `https://cdn.discordapp.com/icons/<server ID>/<hash>.png?size=4096`: any other file of the same picture is uploaded again on every restore, with a warning.

## With more than one test bot

A stopped run can have used any of the [test bots](LIVE-TEST-FIXTURES.md#more-test-bots), so what belongs to a bot is looked at for each that is set: its intents, profile, `/botname` command and application emoji. The server itself is put back once, by the first. A channel that only another bot can see is deleted by that bot. No role is ever made, so a restore uses up none of what a run needs.

`BOT_NICKNAME` is the first bot's. The others only lose a nickname the test gave them.

A bot that is not set up as it must be, such as one whose token Discord refuses, is left alone. The log names it by its number and says which secret to check. The others still put the server back, but the restore then fails, and no live test runs until that is put right. A bot that Discord does not answer for, after three tries, is only a warning, as long as another bot put the server back.

## What is put back

- **Things the test made**: channels, categories, roles, events, AutoMod rules, templates, server and application emoji, stickers and sounds. Only a name that is `chordly-live` or `chordly_live`, or starts with one of them followed by a dash, an underscore or a space, is removed. Invites, webhooks and threads go with their channel.
- **The bot's intents**: Server Members and Message Content on, Presence off.
- **Server settings**: each variable above. Without `NAME` or `DESCRIPTION`, the test's `chordly-live` at the end of the name or description is still taken off.
- **Pauses** of invites and direct messages: a running one is always lifted.
- **The rules channel**: if Discord refuses it because the bot cannot write there, the bot allows itself that for the one request and takes it away again. Such a permission left by a stopped run is removed.
- **The bot**: a test nickname, any server avatar or banner of its own (and its bio with them), server mute or deafen, and the `/botname` command.
- **The member bot**: its test nickname and roles, timeout, verification bypass, and server mute or deafen.
- **The ban target**: unbanned, if it is banned and is a bot. Nobody is ever kicked or banned.

Before the first change the restore asks Discord which servers each bot is in, does nothing as one that is not in the test server alone, and stops when that leaves none. Its output names no server, channel, account or token.

## What is not put back

| What | Why |
|---|---|
| Community itself, and its features | The test only reads them. |
| The updates channel, for a bot without Administrator | Discord refuses the change (error 50013). It is compared and reported, and sent only when it differs. |
| The mute and deafen of the bot or the member bot while it is in no voice channel | Discord lifts them only in voice. It is a warning, not a failure. |
| The splash, banner and home header | Discord keeps them only on servers with the boosts for them, and there is no variable for them. |
| The bot's bio on its own | Discord does not show it. It is cleared along with a test nickname or picture. |
| Commands other than `/botname` that a stopped run replaced | The restore does not know what they were. |
| The order of channels and roles | The test does not move what was there before. |
| Anything that was deleted | The test deletes only what it made. |
| The audit log | Discord does not allow it. |

The rule Discord itself made against mention spam is left as it is: Discord answers a change to it with 404.

## Running it on your own machine

Against the test server only, and not while a workflow is running:

```powershell
$env:CHORDLY_LIVE_RESTORE = "1"
$env:CHORDLY_LIVE_GUILD_ID = "<test server ID>"
$env:CHORDLY_DISCORD_TOKEN_FILE = "<file holding the test bot's token>"
$env:CHORDLY_LIVE_SERVER_NAME = "<the server's name>"   # and whichever other variables you want
dotnet test --project tests/Chordly.Tests -- --filter-class *LiveRestoreJob
```

`CHORDLY_LIVE_BOT_TOKEN_2`, `_3` and `_4` hold the tokens of more test bots. `CHORDLY_LIVE_MEMBER_TOKEN` and `CHORDLY_LIVE_BAN_USER_ID` name the two bots that stand in for other people (without them those are left out, with a warning), and `CHORDLY_LIVE_RESTORE_REPORT` a file for the report.
