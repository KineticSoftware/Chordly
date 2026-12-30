# Contributing to Chordly

Thanks for helping. Small, focused pull requests are the easiest to review.

## Set up

You need the .NET SDK pinned in `global.json`. No Discord token or network is needed to build or test.

```powershell
dotnet build Chordly.slnx
dotnet test --solution Chordly.slnx
dotnet format Chordly.slnx
```

The build treats warnings as errors. Tests run the real tools against a fake Discord HTTP layer (`tests/Chordly.Tests/Support`), so a new tool or option needs a test there. They need no token or network. A few also run the built server as a child process (command-line flags, stdio, an HTTP server on a free port) with the start-up check skipped. Run `dotnet format Chordly.slnx --verify-no-changes` before you push; CI checks it.

`benchmarks/` holds the benchmarks and the allocation profiler; see [its README](benchmarks/Chordly.Benchmarks/README.md) before and after a change to a path that runs on every call.

## How the code is laid out

The MCP tools are in `src/Chordly/Tools/`, one folder per tool group (`Channels`, `Messages`, `Members`, `Roles`, `Server` and so on). A tool class and its argument records go there. What tools are built from (formatting, parsing, look-ups, services) goes in the folder for its subject outside `Tools/`, such as `Messages/` or `Channels/`. `Common/` holds the small things several folders use, `Configuration/` the settings, and `Hosting/` puts the application together. Tools use that code, never the other way round, and folders never depend on each other in a circle. Tests mirror the folders. PLAN.md describes the layout and the reasons for it.

## Rules the tests enforce

- **Tools stay under `Tools/`**, and code outside it does not use them (`LayoutTests`).
- **No circles between folders**, and nothing outside start-up code uses `Hosting/` (`LayoutTests`).
- **Every method has an XML comment** that covers all its parameters (`DocCommentTests`). A tool's description is its comment.
- **Every tool declares the Discord permissions it needs** with `[RequiresDiscordPermissions]`; `docs/PERMISSIONS.md` is generated from them (`scripts/gen-permissions.cs`) and checked.
- **Tool names, groups and the map to NetCord methods** are listed in `docs/TOOLS.md`; `docs/API-COVERAGE.md` accounts for every Discord API operation. Adding or changing a tool means updating these.
- **Coverage** of hand-written code must stay at or above the minimum in `.github/workflows/ci.yml`. Raise the minimum when coverage rises; never lower it to get a build through.

## Testing against a real server

The tests above use a fake Discord. One opt-in test runs the real server against a real one, and calls every tool. Without the setting below it is skipped, so it never runs by accident. GitHub Actions runs it too, in the `Live test` workflow (`.github/workflows/live.yml`): for pull requests from branches of this repository, after a merge to `main`, and by hand. Pull requests from forks and from Dependabot get no secrets, so it is skipped for them. It is not a required check. On a pull request it keeps one comment with the count of each outcome and a table of the calls marked `Failed`, `NoPermission`, `Refused` or `Expected`, and lists of the calls that were previewed or skipped. The log of the test step ends with the `Failed`, `NoPermission` and `Refused` calls.

The workflow takes the test bot and its server from the repository secrets `DISCORD_TEST_BOT_TOKEN` and `DISCORD_TEST_GUILD_ID`. Its runs take turns, but a run on your own machine does not wait for them, and each run removes what it finds under the test's name. So do not run it against that server while the workflow is running.

Use a server you keep for testing, with a bot you keep for testing, which is in that server and no other. Before it changes anything, the run asks Discord which servers the bot is in, and stops unless it is that server alone: application emoji and the like belong to the bot wherever it is. The bot also needs the Server Members and Message Content intents, Attach Files (the run sends files, which `--print-invite` does not ask for), and to view every channel of the server, private ones included: Discord refuses to list, create or sync templates for a bot that cannot. With `CHORDLY_DISCORD_TOKEN_FILE` set, a `CHORDLY_DISCORD_TOKEN` in your environment is not passed on. The run makes channels, roles, messages and the like under the name `chordly-live`, and removes them. Anything already there under that name (or `chordly_live`, for emoji) is removed too. It changes the server's own settings (name, description, welcome screen, onboarding and the like) one at a time and puts each back, so a run that is killed can leave one changed. What cannot be undone runs in preview mode, where nothing is sent. The run also switches the bot's Server Members and Message Content intents off, one at a time, for a few calls, to check what the tools say without them, and then back on; if a run is killed in between, the workflow switches them back on, and so does the next run. `leave_server` is not called.

Some things only a person can do, so a person does them once and the run only reads them. In a channel named `live-fixtures`:

1. Have a bot post a poll with the question `Chordly fixture poll: which one did a person choose?` and two answers, and vote for the first.
2. Post `Chordly fixture message, written by a person.` followed by a mention of the test bot and the link `https://example.com/chordly-fixture`, with a text file named `chordly-fixture.txt`.
3. React to that message with 🎉.
4. Post `@silent Chordly fixture mention: @everyone`. Only a person who may mention everyone can.
5. Make an event named `Chordly fixture event`, a few years ahead, and mark yourself as interested.

Nobody else should vote, react or be interested. Without these the steps are skipped, except in the workflow, where they fail.

Two more bots stand in for other people, so that no person is ever acted on:

- The member bot is in the test server, with no role, no permission of its own and no privileged intent. Put its token in `CHORDLY_LIVE_MEMBER_TOKEN` (repository secret `DISCORD_TEST_MEMBER_TOKEN`). The run gives it roles, a nickname, a timeout and a place in a voice channel, and calls tools as this bot without a permission and then with it. It puts all of that back, and never kicks or bans this bot: a person would have to add it again.
- The ban target is in no server, and must stay so. Put its user ID in `CHORDLY_LIVE_BAN_USER_ID` (repository secret `DISCORD_TEST_BAN_USER_ID`); its token is not needed. The run bans it and lifts the ban. It bans nobody when that ID is a member of the server or is not a bot.

For the status of the member bot, the run also switches the test bot's own Presence intent on for a moment. Without these two variables the steps are skipped, except in the workflow, where they fail.

```powershell
$env:CHORDLY_LIVE_GUILD_ID = "<test server ID>"
$env:CHORDLY_DISCORD_TOKEN_FILE = "<file holding the test bot's token>"
$env:CHORDLY_LIVE_REPORT = "$PWD\TestResults\live.md"
dotnet test --project tests/Chordly.Tests -- --filter-class *LiveSmokeTests
```

Some checks need a server with other settings (over HTTP, for one other Discord server only, asking before a deletion, with the presence or `/botname`), so the run starts more of them, one at a time and reachable from your machine only. The bot shows as online for a moment, and its slash commands and nickname are replaced and then put back. To check the container image too, build it (`dotnet publish src/Chordly -t:PublishContainer`) and set `CHORDLY_LIVE_IMAGE` to `chordly:latest`; without that setting those checks are skipped.

The report has one line for each call. `NoPermission` means the bot lacks a permission, which `--print-invite --include-optional` grants. One call reads that way without one: Discord refuses `get_server`'s vanity URL with the same error on a server that has no boosts for one. `Refused` is Discord or Chordly saying no for another reason, such as a feature the server does not have: read those, as one may be a fault. `Expected` is a refusal the test asked for, such as looking up an ID it made up. The test fails on an unexpected error or refusal, on a tool with no line, on a tool parameter that no successful call used (unless `LiveCoverage.Exceptions` names it and says why), and on anything it made that is still there afterwards.

## Coverage

`dotnet test` can measure how much of the code the tests run, with no paid tool. Add these options:

- `--coverage`
- `--coverage-output-format cobertura`
- `--coverage-settings <full path of tests/coverage.settings.xml>`

The settings leave out code the compiler generates, so the figure counts hand-written code only. The coverage run includes the child processes mentioned above.

Then turn the result into a browsable report with the pinned local tool, ReportGenerator:

```powershell
dotnet test --solution Chordly.slnx --coverage --coverage-output-format cobertura --coverage-settings (Resolve-Path tests\coverage.settings.xml) --results-directory .\TestResults
dotnet tool restore
dotnet reportgenerator "-reports:.\TestResults\**\*.cobertura.xml" "-targetdir:.\TestResults\report" "-reporttypes:Html" "-assemblyfilters:+Chordly" "-filefilters:-*.g.cs"
```

Open `TestResults\report\index.html`.

In GitHub Actions the unit test jobs of the `CI` workflow do the same on every pull request. The run page shows a per-test summary (the testing platform's GitHub reporter, `--report-gh`, which also annotates failures) and the coverage summary. The HTML report is attached to the run as the `coverage-report` artifact. The workflow fails if line coverage of hand-written code on Linux drops below the minimum (`MIN_LINE_COVERAGE` in `.github/workflows/ci.yml`).
## Style

- Keep per-call code allocation-free where it is sensible: spans, pooled `StringBuilder`s, `SearchValues`, `FrozenDictionary`, source-generated JSON, regex and logging; no LINQ, closures or throwaway strings on paths that run on every call. Say in the pull request what you avoided.
- Pass Discord IDs as `GuildId`, `ChannelId` and the other typed IDs (`GlobalUsings.cs`), with `.Value` where the number leaves for Discord. Do not give one to `StringBuilder.Append` or a JSON array without `.Value`: that wraps it as an object.
- Read, change and delete are separate tools, so a client can ask for approval only on the destructive ones.
- Messages the server returns are plain text for a model: short, factual, and they say what to do next.
- Repository scripts are C# (`dotnet scripts/<name>.cs`) or TypeScript.

## Pull requests

- One change per pull request, with tests and docs in the same pull request.
- Write the title in the imperative ("Add the thread member tools"). The description says what changed, why, and how you checked it.
- Dependency updates arrive from Dependabot. NetCord is pinned to an exact beta version, so a NetCord update is a prompt to read its release notes.

By contributing you agree that your contribution is licensed under the MIT licence of this project.

## Reporting problems

Bugs and ideas go in issues (templates are provided). Security problems go through the private route in [SECURITY.md](SECURITY.md).
