# Live test fixtures

The live test (`LiveSmokeTests`) calls every tool against a real Discord server. This page lists what has to be there before it can run: a server, three bots, and a few things a person makes once. [CONTRIBUTING.md](../CONTRIBUTING.md#testing-against-a-real-server) says how to run it and how to read its report.

| What | Setting on your machine | Repository secret |
|---|---|---|
| The test server's ID | `CHORDLY_LIVE_GUILD_ID` | `DISCORD_TEST_GUILD_ID` |
| The test bot's token | `CHORDLY_DISCORD_TOKEN_FILE` (a file that holds it) | `DISCORD_TEST_BOT_TOKEN` |
| The member bot's token | `CHORDLY_LIVE_MEMBER_TOKEN` | `DISCORD_TEST_MEMBER_TOKEN` |
| The ban target's user ID | `CHORDLY_LIVE_BAN_USER_ID` | `DISCORD_TEST_BAN_USER_ID` |
| The container image, optional | `CHORDLY_LIVE_IMAGE` | none; the workflow builds it |

Without the member bot, the ban target or the things a person makes, their steps are skipped, except in the workflow, where they fail.

## The server and the test bot

Use a server you keep for testing, with a bot you keep for testing, which is in that server and no other. Before it changes anything, the run asks Discord which servers the bot is in, and stops unless it is that server alone: application emoji and the like belong to the bot wherever it is.

The test bot needs:

- the Server Members and Message Content intents;
- Attach Files, as the run sends files and `--print-invite` does not ask for it;
- to view every channel of the server, private ones included. Discord refuses to list, create or sync templates for a bot that cannot.

With `CHORDLY_DISCORD_TOKEN_FILE` set, a `CHORDLY_DISCORD_TOKEN` in your environment is not passed on.

## The two other bots

They stand in for other people, so that no person is ever acted on.

- **The member bot** is in the test server, with no role, no permission of its own and no privileged intent. The run gives it roles, a nickname, a timeout and a place in a voice channel, and calls tools as this bot without a permission and then with it. It puts all of that back, and never kicks or bans this bot: a person would have to add it again.
- **The ban target** is in no server, and must stay so. Its token is not needed. The run bans it and lifts the ban. It bans nobody when that ID is a member of the server or is not a bot.

## What a person makes once

Some things only a person can do, so a person does them once and the run only reads them. In a channel named `live-fixtures`:

1. Have a bot post a poll with the question `Chordly fixture poll: which one did a person choose?` and two answers, and vote for the first.
2. Post `Chordly fixture message, written by a person.` followed by a mention of the test bot and the link `https://example.com/chordly-fixture`, with a text file named `chordly-fixture.txt`.
3. React to that message with 🎉.
4. Post `@silent Chordly fixture mention: @everyone`. Only a person who may mention everyone can.
5. Make an event named `Chordly fixture event`, a few years ahead, and mark yourself as interested.

Nobody else should vote, react or be interested.

## What the run changes, and puts back

- It makes channels, roles, messages and the like under the name `chordly-live`, and removes them. Anything already there under that name (or `chordly_live`, for emoji) is removed too.
- It changes the server's own settings (name, description, welcome screen, onboarding and the like) one at a time and puts each back, so a run that is killed can leave one changed.
- It switches the test bot's Server Members and Message Content intents off, one at a time, for a few calls, to check what the tools say without them, and then back on. For the status of the member bot it switches the Presence intent on for a moment. If a run is killed in between, the workflow puts them back, and so does the next run.
- Some checks need a server with other settings (over HTTP, for one other Discord server only, asking before a deletion, with the presence or `/botname`), so it starts more of them, one at a time and reachable from your machine only. The bot shows as online for a moment, and its slash commands and nickname are replaced and then put back.
- What cannot be undone runs in preview mode, where nothing is sent. `leave_server` is not called.

## How often it can run

Discord counts some requests of the test bot over a day, and a run uses some of each:

| What | Discord takes | It gives one back every | A run uses | When too few are left |
|---|---|---|---|---|
| New roles | 250 | 11.5 minutes | 10 | The run ends at once and fails, as most parts need a role |
| Edits of roles | 1,000 | 86 seconds | 62 | The steps that edit roles are skipped |
| Edits of the welcome screen | 100 a day | | Up to 9 | The welcome screen is skipped |

So about 12 runs a day can go on for days, and about 16 in a row use up the role edits. The widget takes ten edits an hour, and is skipped the same way. New pictures for the bot are refused after a few runs in a short time; Discord does not say how many it takes, and those steps are skipped then. The report has a line for whatever was skipped.

A request that the test makes without a tool does not wait for a limit that lasts longer than two minutes. It fails at once, and the report names it. A tool call ends after 120 seconds.

## The container image

To check the image too, build it (`dotnet publish src/Chordly -t:PublishContainer`) and set `CHORDLY_LIVE_IMAGE` to `chordly:latest`. Without that setting those checks are skipped.
