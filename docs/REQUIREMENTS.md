# Requirements Inventory

Living list of what the server must do and be. Each row has a stable ID (`R-xxx`; numbered once, in order, for the first public release; after that never reuse or renumber), where it came from, the milestone that delivers it (see [PLAN.md](../PLAN.md) §9), and how it is verified.

- **Source:** `User` = stated by the project owner; `MCP` = current MCP guidance/spec; `Design` = our own decision (see PLAN.md §1).
- **Status:** `Planned`, `In progress`, `Done`, `Dropped` (keep the row, add a reason).
- When a requirement changes, edit the row and note why in the Notes column. Link evidence from [FINDINGS.md](FINDINGS.md) by `F-xxx`.

## 1. Platform and tooling

| ID | Requirement | Source | Milestone | Verification | Status | Notes |
|---|---|---|---|---|---|---|
| R-001 | Target **.NET 10** (`net10.0`), pinned via `global.json` | User | M1 | `dotnet --version`, build | Done | |
| R-002 | Use the latest C# language features where they help (C# 14: `field`, extension members, primary constructors, collection expressions) | User | M1+ | Code review; `LangVersion` not pinned below default | Done | Primary constructors (about 30 classes) and collection expressions are used throughout; `field` and extension members were not needed. Audit 2026-12-17 |
| R-003 | Discord library is **NetCord** or **Discord.Net** | User | M1 | Package refs | Done | Chosen: NetCord REST-only |
| R-004 | Use latest framework features (hosting, options validation, `TimeProvider`, built-in `AsyncEnumerable` LINQ, `.slnx`, Central Package Management) | User | M1 | Build; code review | Done | Hosting, options validation (`ChordlyOptionsValidator`), `.slnx` and Central Package Management are in use. `TimeProvider` is not used: the mood gate and presence code take `Stopwatch` timestamps, which the tests pass in. Audit 2026-12-17 |
| R-005 | Warnings-as-errors, nullable enabled, analyzers on | Design | M1 | CI build | Done | |

## 2. Distribution and hosting

| ID | Requirement | Source | Milestone | Verification | Status | Notes |
|---|---|---|---|---|---|---|
| R-006 | **No Docker needed** to run: `dotnet run` locally works, and a published package runs with `dnx` | User | M1, M5 | Run both ways on a clean machine | Done | `dotnet run` verified 2026-12-17; the package runs through the real `dnx` from a local folder (2026-12-17). Running it from nuget.org waits for the public release (R-090) |
| R-007 | Phase 1 focuses on running without containers; Docker is **Phase 2** | User | Phase 2 | Phase 2 built and tested (R-074) | Done | |
| R-008 | If containers are added, use the .NET SDK built-in container support (`PublishContainer`), no hand-written Dockerfile | User | Phase 2 | `dotnet publish -t:PublishContainer` | Done | Reference: R-ref-7 in FINDINGS.md |
| R-009 | Working MCP server on **localhost** from the first milestone: stdio via `dotnet run`, and HTTP at `http://127.0.0.1:8085/mcp` | User | M1 | Claude Code over HTTP, raw JSON-RPC and the SDK client over stdio, `/tools` page | Done | stdio and HTTP verified with raw JSON-RPC and the SDK client; Claude Code calls tools over HTTP (2026-12-17). The MCP Inspector is not needed: the `/tools` page lists the tools (R-078) and decision 2026-12-17 dropped it from the requirement |
| R-010 | Publishable as an MCP-server NuGet package with `.mcp/server.json` | MCP | Phase 3 | `dotnet pack`, `dnx` from local feed | Done | Published to NuGet as `Chordly` and listed in the MCP registry on 2026-12-20 (0.1.0). `dnx Chordly` runs it (phase 3 and R-090) |

## 3. Transports and protocol

| ID | Requirement | Source | Milestone | Verification | Status | Notes |
|---|---|---|---|---|---|---|
| R-011 | stdio transport, default; **nothing but protocol on stdout**, logs to stderr | MCP | M1 | Test: stdout contains only JSON-RPC | Done | |
| R-012 | Streamable HTTP transport, opt-in via `--transport http` / `CHORDLY_TRANSPORT` | MCP | M1 | HTTP probes of the real server, Claude Code over HTTP | Done |  |
| R-013 | HTTP binds loopback by default; validates `Origin`/`Host`; optional bearer token; refuses non-loopback bind without a token | MCP | M4 | Negative tests | Done | Delivered by R-068 (`HttpGuardTests`, probe of the real server). Audit 2026-12-17 |
| R-014 | HTTP health endpoint (`/healthz`) | Design | M1 | HTTP GET returns 200 | Done | |
| R-015 | Every tool has `title` and behaviour annotations (read-only / destructive / idempotent / open-world) | MCP | M3 | Snapshot test over `tools/list` | Done | Every tool has a title and annotations; `McpProtocolTests` snapshots `tools/list` and `CoverageTests` checks each tool against its read/write/destructive class (R-081). Audit 2026-12-17 |
| R-016 | Errors returned as tool results (`isError`) with actionable text; protocol errors only for malformed calls | MCP | M2 | Tests on error mapping | Done | Validation, Discord 403/50001/50013 and real 404 codes mapped; 429 is retried by NetCord without a cap, so a call time limit ends a stuck call (F-017, R-031) |
| R-017 | Long scans report progress and honour cancellation | MCP | M2 | Test with cancelled token | Done | Every call takes the request token and a time limit ends a stuck call (R-031). The role member scan, the audit log scan by target and the message history scans send MCP progress notifications when the client sent a progress token (`CallProgress`, `CallProgressTests`); the cancelled-token tests stop a scan between pages. |
| R-018 | Server `instructions` describe default-guild behaviour and string IDs | MCP | M1 | `initialize` response | Done | |
| R-019 | Optional elicitation confirmation for destructive tools (off by default; when on, a call is refused if the person cannot be asked) | MCP | M4 | Test with and without capability | Done | `CHORDLY_CONFIRM_DESTRUCTIVE=true` (`Discord:ConfirmDestructive`). The default stays client approval through annotations (owner decision 2026-12-16). `DestructiveConfirmationTests` cover off, accepted, declined, a client without elicitation and non-destructive tools, and both current and older protocol versions over stdio and HTTP. Until 2026-12-23 a client that could not be asked, which included every client over HTTP, ran the call unconfirmed. |
| R-020 | Streamable HTTP becomes the default transport, with a way for clients that launch the server themselves to keep using stdio | User | Phase 3 | Tests for the default and the override; README and `.mcp/server.json` snippets updated | Dropped | Asked 2026-12-17 as a to-do, then dropped the same day: stdio stays the default, HTTP stays opt-in (`--transport http`; the container already defaults to HTTP through `CHORDLY_TRANSPORT`) |

## 4. Configuration and security

| ID | Requirement | Source | Milestone | Verification | Status | Notes |
|---|---|---|---|---|---|---|
| R-021 | `CHORDLY_DISCORD_TOKEN` env var supplies the bot token; missing/malformed → clear stderr message and non-zero exit | Design | M1 | Unit + process test | Done | |
| R-022 | `CHORDLY_DISCORD_GUILD_ID` env var sets a default guild; `guildId` optional on all guild-scoped tools | Design | M1 | Unit tests (`GuildResolver`) | Done | |
| R-023 | Token never logged or echoed; webhook URLs flagged as sensitive | Design | M1+ | Log-capture test | Done | `ToolCallLogTests` (a bot token argument and a webhook URL never reach the log), webhook URLs masked in lists (R-057), token-file errors name the variable and path, never the contents (R-077). Audit 2026-12-17 |
| R-024 | Startup self-check calls `GET /users/@me` once and fails fast with a fix-it message (bad token, network) | Design | M1 | Test with fake handler | Done | |
| R-025 | Tool-group enable list (`CHORDLY_TOOL_GROUPS`) and read-only mode (`CHORDLY_READONLY`) | Design | M4 | Tool-list tests | Done | `ToolFilterTests`; unknown group names fail at startup |
| R-026 | Dev secrets via `dotnet user-secrets`; `.env.example` documents variables; no secrets committed | Design | M1 | Repo check | Done | `UserSecretsId` is set, `.env.example` lists the variables, the token files are git-ignored. Audit 2026-12-17 |
| R-114 | Every `CHORDLY_*` setting can also be given as a command-line option (the variable without its prefix, in lower case with dashes: `--discord-token-file` for `CHORDLY_DISCORD_TOKEN_FILE`); an option wins over the variable; an option that is neither a setting nor a command is refused, so a typo such as `--read-only` cannot silently leave a safety setting off. So is an argument that belongs to no option, and no refusal of an argument repeats a value that could be a token. `--help` lists the options. The parsing is `System.CommandLine` | User | Phase 4 | `CommandLineSettingsTests` (including that the lists match every variable and flag in the source and that the configuration guide names every setting), `ProgramTests` | Done | `--Section:Key=value` and the standard host options (`--urls`, `--environment`, `--contentRoot`, `--applicationName`) still work as before. A token given as an option shows in process listings, so the `_FILE` form is still the one to use |

## 5. Tool behaviour (cross-cutting)

| ID | Requirement | Source | Milestone | Verification | Status | Notes |
|---|---|---|---|---|---|---|
| R-027 | All IDs are `string` in tool signatures, parsed to typed IDs internally (`ulong` for lists, for IDs of more than one kind and for kinds used in one place) | Design | M1 | Unit tests (`SnowflakeParser`) | Done | JSON number precision |
| R-028 | Numeric/boolean params are real types with documented and enforced ranges (e.g. `count` 1–100, `maxMessages` 1–1000, `deleteMessageSeconds` 0–604800) | Design | M2 | Validation tests | Done | `ToolArguments.Range` is used wherever a number has a limit; tests assert the "between 1 and 100" and "between 1 and 1000" messages. Audit 2026-12-17 |
| R-029 | No gateway connection or cache in phase 1 (REST-only) | Design | M1 | Code review; startup time | Done | Revisit if F-040/F-041 refute REST-only |
| R-030 | Discord calls isolated in small helpers so the library can be swapped | Design | M1 | Code review | In progress | Helpers (resolvers, error mapping, formatting, image and URL guards) live beside the tools that use them or in `Common/`. The reads behind `get_server`, the role names of `get_channel` and a page of `get_members` go through Chordly's own `IDiscordReads`, whose shapes hold nothing of the library. The other calls still use NetCord's `RestClient` directly, so swapping the library would touch them, and so would failures, which are still handled as NetCord's `RestException`. The exact version pin and `CoverageTests` are the mitigation. Audit 2026-12-17 |
| R-031 | Rate limits handled by the library; persistent 429 surfaced as a retryable error; every call accepts a `CancellationToken` | Design | M2 | Fake-handler tests, live bursts | Done | NetCord retries without a cap (F-017); `Discord:ToolCallTimeoutSeconds` (default 120) ends a stuck call with a retryable error |

## 6. Tool inventory (historical: M1 to M4 built 85 tools; M5 cut it to 65, see TOOLS.md and section 9)

One row per group; each tool is its own acceptance item in the snapshot test. Group tool lists: PLAN.md §7.

| ID | Group | Tools | Milestone | Status | Notes |
|---|---|---|---|---|---|
| R-032 | Server | 1 | M1 | Done | `get_server` (was `get_server_info`); verified live. Counts in this section are as of M3; see section 9 and TOOLS.md for the current tools |
| R-033 | Users | 7 | M2 | Done | Unit-tested and live (F-004, F-009). Member lookup by prefix works without the Server Members intent (F-041) |
| R-034 | Messages | 10 | M1 (2) / M2 (8) | Done | `send_message`, `read_messages` done and tested against a fake Discord. Includes `get_attachment` and custom-emoji reactions |
| R-035 | Channels | 7 | M2 | Done | Unit-tested and live (F-004). `parent_id: null` needs raw JSON |
| R-036 | Categories | 5 | M2 | Done | Unit-tested and live (F-004) |
| R-037 | Webhooks | 4 | M3 | Done | Secret URLs: shown once, masked in lists, URL host allow-list (F-021) |
| R-038 | Roles | 6 | M3 | Done | F-027 |
| R-039 | Moderation | 7 | M3 | Done | Kick, ban, unban, timeout and remove_timeout run live on a real member (F-028); `set_nickname` live on the bot only (F-026) |
| R-040 | Voice/Stage | 6 | M3 | Done | F-026; F-040 closed |
| R-041 | Scheduled events | 5 | M3 | Done | Needs Create Events (F-020) |
| R-042 | Permission overwrites | 4 | M3 | Done | Self-lockout guard (F-024) |
| R-043 | Invites | 4 | M3 | Done | F-023 |
| R-044 | Threads | 3 | M3 | Done | F-025 |
| R-045 | Forums | 8 | M3 | Done | F-025 |
| R-046 | Emojis | 5 | M3 | Done | SSRF-guarded URL download (F-022) |

Total: 1+7+10+7+5+4+6+7+6+5+4+4+3+8+5 = **82**. The server additionally ships 3 identity tools (R-053), so M3 brought the total to 85. M5 merged them into 65 tools: see section 9 and [TOOLS.md](TOOLS.md) (its "Replaces" columns map every old tool to its new home).

## 7. Permissions and bot identity (user requests, M2)

| ID | Requirement | Source | Milestone | Verification | Status | Notes |
|---|---|---|---|---|---|---|
| R-047 | The bot never needs, requests or is documented with Administrator; every tool lists the exact Discord permissions it needs | User | M2 | `PermissionCatalogTests` (no tool requires Administrator) | Done | F-004 |
| R-048 | One source of truth: `[RequiresDiscordPermissions]` on each tool drives `docs/PERMISSIONS.md`, `--print-invite` and the 403 hint | Design | M2 | `PermissionCatalogTests` keeps the matrix in sync with the code | Done | |
| R-049 | OAuth2 scope is `bot` only (no `applications.commands`) | User | M2 | `Invite_url_uses_bot_scope_only` | Done | No slash commands are registered |
| R-050 | `--print-invite` prints a least-privilege authorize link for chosen tool groups, optionally including optional permissions, with no network call | User | M2 | `InviteCommandTests`, live install | Done | F-005 |
| R-051 | A missing permission (403/50013) names the permissions the failing tool needs | User | M2 | Unit tests, live (F-006) | Done | |
| R-052 | The documented permission matrix is checked against a bot that really has only those permissions | User | M2 | Live run on a bot without Administrator | Done | M2 groups: F-004, F-006, F-007, F-013, then every tool in the M3 runs. Decision 2026-12-17: no further per-milestone live re-check is required |
| R-053 | The bot can present a custom per-server name and profile (nickname, bio, avatar, banner) like larger bots, via tools and optional startup config | User | M2 | Unit tests, live nickname and startup apply (F-010) | Done | Nickname, bio, avatar and banner verified live (F-010) |
| R-054 | Local files for the avatar and banner come only from operator settings; tools take image data or an https address, never a path | Design | M2 | `ImageLoader` tests | Done | F-011 |
| R-055 | Applying the identity at startup is opt-in and a failure only logs a warning | Design | M2 | `IdentityApplier` tests | Done | |
| R-056 | Tools say so when Discord is hiding message content (Message Content intent off) instead of returning silently empty results | Design | M2 | `MessageToolsTests`, live with the intent off | Done | F-016 |
| R-057 | Webhook tokens are secrets: the full URL is returned once by `save_webhook` when it creates one, `get_webhooks` masks it, and `send_webhook_message` accepts only Discord webhook URLs | Design | M3 | `WebhookToolsTests`, live | Done | F-021 |
| R-058 | A tool that downloads a URL (emoji image) must refuse non-public addresses, redirects and oversized or non-image data | Design, security | M3 | `RemoteImage` tests, live with localhost and 169.254.169.254 | Done | F-022 |
| R-059 | The bot must not be able to lock itself out through a tool (denying itself View Channels, Manage Channels or Manage Roles on a channel, or Connect on a voice or stage channel) | Design | M3 | Unit test, live | Done | F-024 |
| R-060 | A missing-permission error names the permissions the tool needs, whether Discord answers 50013 or 50001 | Design | M3 | `DiscordErrors` tests, live denial run | Done | F-019 |

## 8. M4 additions (user requests, 2026-12-16)

The server is meant to run long-lived (HTTP service or container), so M4 can add features that need a standing process.

| ID | Requirement | Source | Milestone | Verification | Status | Notes |
|---|---|---|---|---|---|---|
| R-061 | Optional slash command `/botname` (`set`, `reset`, `show`, optional `bio`) changes the bot's per-server nickname. Off by default; for the long-lived HTTP mode (stdio allowed behind the same flag with a warning, since the command is dead when no client is connected) | User | M4 | Unit tests of the handler and store; live run from the Discord web client | Done | Verified live (F-029); command is registered globally, not per server |
| R-062 | Only members with Manage Guild may use it: Discord's `default_member_permissions` is set to Manage Guild **and** the handler re-checks the invoker's permissions from the interaction | User | M4 | Handler tests with and without the bit | Done | Handler checks the interaction's permissions; Discord-side default is Manage Server (F-029). Refusal path unit-tested only |
| R-063 | The chosen identity is persisted per server in a small JSON store (default `%LOCALAPPDATA%\Chordly` or the platform equivalent, overridable by `Discord:DataDirectory`), written atomically; the store wins over the environment default and `reset` removes the entry | User | M4 | Store tests (round trip, concurrent writes, corrupt file); restart test | Done | `IdentityStore` (`identities.json`, atomic write, corrupt file set aside); live restart test (F-029) |
| R-064 | `edit_bot_identity` (nickname and bio) writes to the same store so tools and command agree | Design | M4 | Tests | Done | `IdentityService` is used by the tools and the command |
| R-065 | At startup the server re-applies a stored identity only when the flag `Discord:Commands:EnforceIdentity` is on (default off); otherwise it leaves Discord's current nickname alone | User | M4 | Tests with the flag on and off | Done | Live: drift restored at startup with the flag on (F-029); off by default |
| R-066 | `--print-invite` adds the `applications.commands` scope only when asked (for example `--commands`); the default stays bot-only (supersedes the "bot only" wording of R-049 for that opt-in) | Design | M4 | `PermissionCatalogTests` / `InviteCommandTests` | Done | `--print-invite --commands`; default unchanged |
| R-067 | The command handler defers within Discord's 3 second limit, replies ephemerally, validates the name (1 to 32 characters, no control characters) and sets the audit-log reason to the invoking user | Design | M4 | Handler tests | Done | Deferred ephemeral reply, 1 to 32 characters, no control characters, audit reason `/botname <sub> by <user> (<id>)` |
| R-068 | HTTP hardening: loopback bind by default, Origin check, bearer token; refuse to start on a non-loopback bind without a token | PLAN M4 | M4 | Negative auth tests | Done | `HttpGuardTests` plus a probe of the real server (no token 401, wrong token 401, foreign Host 403, foreign Origin 403, `0.0.0.0` without a token exits 2, `/healthz` open). `CHORDLY_HTTP_TOKEN`, `CHORDLY_HTTP_ALLOWED_ORIGINS`, `CHORDLY_HTTP_ALLOWED_HOSTS` |
| R-069 | Tool-group and read-only filters (hide tools by group or by `ReadOnly`) | PLAN M4 | M4 | Protocol tests listing tools under each filter | Done | Same switches as R-025 (`CHORDLY_TOOL_GROUPS`, `CHORDLY_READONLY`); a hidden tool is refused when called by name |
| R-070 | `/code-review` is run over the whole source at the start of M4; confirmed findings are fixed and duplicated or needlessly complex code is consolidated or removed | User | M4 | Review output recorded in FINDINGS; tests, format and build green after each change | Verified | 10 findings reported; 9 fixed, the HTTP transport one waits for R-068 |
| R-071 | Allocation-free coding on hot paths to keep memory small and speed high (spans, pooled buffers, `FrozenDictionary`/`SearchValues`, source-generated JSON and regex, no LINQ or closures where they allocate per call); measured, not guessed | User | M4 | Benchmarks or allocation tests before and after; recorded in FINDINGS | Done | Budget tests in the `*AllocationTests` classes, one beside the tests of what each covers, measured by `Support/AllocationMeter`; the budgets are pinned by the tests. Rarely used list tools (threads, members, events, invites, webhooks) still use LINQ and `string.Join`, since their cost is small next to the Discord call. The per-call paths (tool-call log, choice words, HTTP guard, console formatter) were scanned and fixed later |
| R-072 | The bot is shown as online and its custom status follows what it does: Discord lists a bot offline without a gateway connection, so a presence (`Discord:Presence:Enabled`, default on for stdio and HTTP) opens a gateway connection with no intents; the status is a cute phrase for idle, reading, writing or destructive work (never the tool name), changed no more often than every five seconds, and a shown mood is held for `Discord:Presence:HoldSeconds` (default 30; 0 turns it off) unless a destructive call replaces it, or a fixed text if `Discord:Presence:Activity` is set; shared with `/botname` when both are on | User | M6 | `PresenceTests`, `MoodGateTests` (fake clock), live on a test server | Done | `CHORDLY_PRESENCE_ENABLED=false` keeps the server REST-only |
| R-073 | The server instructions can ask the agent to write what it posts to Discord in a configured voice: the text is the `persona.md` shipped next to the app (deleting it means no persona) or the file named by `Discord:Persona:File` (`CHORDLY_PERSONA_FILE`, up to 2000 characters), read at start-up; `CHORDLY_PERSONA_ENABLED=false` switches it off | User | M6 | `PersonaTests` | Done | On by default because the file ships; a request to the client, not enforced by MCP |
| R-074 | The container image builds with `dotnet publish src/Chordly -t:PublishContainer` onto the local Docker daemon (the release workflow also pushes it to GHCR from 0.1.1, R-090): chiseled base, non-root user, HTTP on 8085 with the token supplied at run time, state in a volume on `/home/app`; `docker-compose.yml` runs the published image (or a local build, with `CHORDLY_IMAGE`) with a loopback port, health check, read-only filesystem and no capabilities | User | Phase 2 | CI job "Container image" (builds the image to an archive, loads it, runs it once); run and checked live: guard answers 401 without the token, 65 tools, a saved bot nickname survives recreating the container | Done | R-ref-7 |
| R-075 | `--healthcheck` asks the server's own `/healthz` (same `--url` / `CHORDLY_HTTP_URL` settings, wildcard hosts made loopback) and exits 0, 1 or 2, because the image has no shell or curl | Design | Phase 2 | `HealthCheckTests` | Done | |
| R-076 | Every pull request scans the container image for known vulnerabilities with Trivy (HIGH and CRITICAL only, and only those with a fix available, so an unpatched base-image issue does not block unrelated work); the action is pinned to a commit and results stay in the CI log | User | Phase 2 | CI job "Container image" | Done | Free tool, no account. No scheduled scan (user decision 2026-12-16) |
| R-077 | The bot token and the HTTP bearer token can be read from files (`CHORDLY_DISCORD_TOKEN_FILE`, `CHORDLY_HTTP_TOKEN_FILE`) so a container can use Docker secrets instead of environment variables; setting both a variable and its file, or a file that is missing, unreadable or empty, stops start-up with a message that names the variable and path but never the contents; `docker-compose.yml` uses secrets from `.bot-token` and `.mcp-http-token` | User | Phase 2 | `SecretFilesTests`; run in Docker with the secrets mounted | Done | Files are read once at start. Not encrypted at rest (user asked about self-encrypting files, 2026-12-17: see PLAN.md section 12) |
| R-078 | The HTTP transport serves a read-only `/tools` page built from the live registered tools (grouped by area, then by read/write/destructive class within each area; name, description, required Discord permissions, parameters with type, required and default), honouring the tool filter; it needs no bearer token because a browser cannot send one, but the Host and Origin checks, a script-forbidding Content-Security-Policy and `nosniff` apply; `Discord:Http:ToolsPage` / `CHORDLY_HTTP_TOOLS_PAGE=false` removes it | User | Phase 2 | `ToolsPageTests`, `HttpGuardTests`; checked live with curl, in a browser and in a container | Done | Metadata only: no Discord data, nothing callable. Trying calls is for an MCP client |

## 9. M5: tool surface (user requests, 2026-12-16)

The design and the NetCord coverage map are in [TOOLS.md](TOOLS.md).

| ID | Requirement | Source | Milestone | Verification | Status | Notes |
|---|---|---|---|---|---|---|
| R-079 | Tools may be renamed and merged freely to cut the tool count | User | M5 | `McpProtocolTests` snapshot of the new list | Done | 85 tools became 65 |
| R-080 | Every NetCord REST API a bot can use has a tool; every other public `RestClient` method is listed with a reason | User | M5 | `CoverageTests` reads every public `RestClient` method and checks it appears in TOOLS.md | Done | Left out: user-OAuth-only, owner-only, interaction-only, developer-portal and no-value methods |
| R-081 | Read, write and destructive operations never share one tool, so annotations stay truthful | Design | M5 | `CoverageTests` checks every tool's annotations against its R, W or D class in TOOLS.md | Done | |
| R-082 | Destructive tools rely on client approval through annotations; no confirmation prompt by default | User | M5 | Every destructive tool carries `destructiveHint`; no tool calls elicitation unless R-019 is switched on | Done | |
| R-083 | The server stays REST-only; MCP resources and subscriptions for incoming messages are a recorded TODO | User | M5 | TODO in TOOLS.md | Done | Parked (decision 2026-12-17): last phase, or until a clear case for it is made. It would need the gateway and a cache |
| R-084 | The permission matrix, `--print-invite`, 403 hints and tool-group filters follow the new tools; a merged tool lists the permissions all its fields can need as required or optional | Design | M5 | `PermissionCatalogTests` | Done | |

## 10. Phase 4: public repository (user request, 2026-12-17)

The plan is in [PLAN.md](../PLAN.md) §12.

| ID | Requirement | Source | Milestone | Verification | Status | Notes |
|---|---|---|---|---|---|---|
| R-085 | The project is republished as a public GitHub repository in another location, with a new, clean history of logical commits built from the final tree; the current repository's history is not rewritten and nothing is force-pushed | User | Phase 4 | New repository's log reviewed by the owner before it is made public | Done | Published as KineticSoftware/Chordly on 2026-12-20, built from the final tree of the earlier private repository, which stays as an archive |
| R-086 | Every commit in the new history builds and passes the tests | Design | Phase 4 | `scripts/verify-history.cs` (kept beside the new repository) checks out each commit and runs build, test, format and the scan | Done | All 17 commits were checked in clean worktrees (build, tests, format, scan); commit messages are short and imperative, with no AI attribution trailers |
| R-087 | Nothing private is published: no tokens, no real Discord IDs or server names, no local paths, no private e-mail addresses; a secret scan of the tree and the whole new history is clean | Design, security | Phase 4 | `scripts/scan-private.cs` (tree, one commit or the whole history, with a private list kept outside the repository) plus a secret scanner over the new history; owner sign-off | Done | Test data and FINDINGS.md are sanitised; the scan and a secret scan of the whole history were clean |
| R-088 | The public repository has what visitors expect: a README with a quickstart, guides for install and client configs (Claude Code, Claude Desktop, Cursor, Codex, n8n), SECURITY.md, CONTRIBUTING.md, issue and pull request templates, and a statement that it is not affiliated with Discord | Design | Phase 4 | Doc review; `PackageMetadataTests` keep the owner, URLs and registry name in step | Done | README client configs and disclaimer, SECURITY.md, CONTRIBUTING.md, CODE_OF_CONDUCT.md, CODEOWNERS, issue forms and a pull request template |
| R-089 | GitHub protections are on: branch protection requiring the CI checks, secret scanning with push protection, private vulnerability reporting, Dependabot for NuGet and GitHub Actions, least-privilege workflow permissions, actions pinned to commits | Design | Phase 4 | Settings reviewed through the API; `WorkflowHardeningTests` keep actions pinned and workflows read-only | Done | Branch ruleset requiring a pull request, the eight CI checks and CodeQL results (a merge is blocked by a security alert rated high or critical, or another alert rated error), secret scanning with push protection, private vulnerability reporting, Dependabot, a read-only workflow token, restricted and pinned actions. Completes R-111 and R-112 |
| R-090 | A tagged release publishes the NuGet package (with `.mcp/server.json` for the MCP registry) and decides whether the container image is published to a registry | Design | Phase 4 | `release.yml` run by hand (build, test, pack, `server.json` check), then the `v0.1.0` and `v0.1.1` tags | Done | v0.1.0 and v0.1.1 were published to NuGet and listed in the MCP registry on 2026-12-20, each with a GitHub Release. From 0.1.1 the same workflow pushes the container image to `ghcr.io/kineticsoftware/chordly` (a public image on a public repository costs nothing). The package was set to public once after its first push, which needed the organisation setting that allows public packages |
| R-091 | Choose a distinctive project name that does not imitate Discord's marks, and use it for the package ID, tool command, `server.json`, container image, assembly and namespace | User | Phase 4 | Name checked free on GitHub, NuGet and the MCP registry; build and tests green | Done | The name is Chordly (2026-12-19), with no existing NuGet package or MCP registry entry of that name. The Developer Policy has been read (see the README); the owner decided not to run a trademark search for this non-commercial open-source project |

## 11. Phase 5: API coverage (user request, 2026-12-18)

The plan is in [PLAN.md](../PLAN.md) §13.

| ID | Requirement | Source | Milestone | Verification | Status | Notes |
|---|---|---|---|---|---|---|
| R-092 | Every operation in the stable Discord API spec (`discord/discord-api-spec`, `specs/openapi.json`) is covered by a tool or left out with a written reason, in `docs/API-COVERAGE.md` | User | Phase 5 | Test: the pinned spec list and the map agree in both directions | Done | Asked 2026-12-18 ("provide coverage for api / tools based on this always"). 250 operations on 2026-12-18; 245 take a bot token. First map: 153 covered, 70 left out, 27 gaps; the route check (R-095) moved 11 rows: 142 covered, 80 left out, 28 gaps (R-097) |
| R-093 | The pinned list of spec operations is small (method, path, operation ID, security) and regenerated by a script; the 1.2 MB spec is not committed | Design | Phase 5 | The list and the script are in the repository; a test checks the list's format | Done | |
| R-094 | The pull request check works offline and cannot fail because Discord published a new spec | Design | Phase 5 | The tests read only the pinned list | Done | |
| R-095 | A map row that claims coverage is backed by a test that sends that method and route | Design | Phase 5 | Test: every covered row's route appears among the requests the tests record | Done | Runs after the last test, when `API_ROUTE_CHECK` is set (the CI workflow sets it; a filtered run would report false gaps). First run found 11 wrong rows |
| R-096 | A scheduled workflow compares the current spec with the pinned list and opens an issue when Discord adds, removes or renames an operation | User | Phase 5 | A run against an altered list opens (or updates) one issue | Done | Needs `issues: write`; the preview spec is reported only. Run on a throwaway branch with one row removed: it opened one issue, and a second run with another row removed edited that issue |
| R-097 | Gaps found by the first comparison are each turned into a tool or parameter, or recorded as left out with a reason | User | Phase 5 | The gap list in `docs/API-COVERAGE.md` is empty | Done | Prefer a parameter on an existing tool (R-079); live check on the test server |
| R-098 | A change that adds, renames or removes a tool or parameter updates `docs/API-COVERAGE.md` in the same pull request | Design | Phase 5 | The R-092 test fails otherwise | Done | |
| R-099 | A tool that covers an operation also covers its options: every query parameter and request body field of a covered operation is matched by a tool parameter, or has a recorded decision (param, derived, left out, or gap) | User | Phase 5 | `ApiDepthTests` fail for a field with no decision, a stale row, or a `param` row naming a parameter the tool lacks | Done | The comparison is done and its gaps are listed in `docs/API-DEPTH.md`; closing the gaps is optional work, each one a candidate parameter |

## 12. Quality and delivery

| ID | Requirement | Source | Milestone | Verification | Status | Notes |
|---|---|---|---|---|---|---|
| R-100 | Unit tests for resolvers, validation, error mapping, formatting | Design | M1+ | CI | Done | 633 tests (2026-12-17) |
| R-101 | REST behaviour tests with a fake request handler (no network) | Design | M2 | CI | Done | |
| R-102 | MCP protocol tests over an in-memory transport (`tools/list`, sample `tools/call`) | Design | M1 | CI | Done | |
| R-103 | Opt-in live smoke test against a scratch guild (env-gated) | Design | M3 | Manual/CI-optional | Done | `LiveSmokeTests`, skipped unless `CHORDLY_LIVE_GUILD_ID` is set; `.github/workflows/live.yml` runs it for pull requests from this repository's branches, `main` and by hand; how to run it is in CONTRIBUTING.md; runs take turns between up to four test bots (`LiveBotPool`) |
| R-104 | CI builds and tests on Windows and Linux; `dotnet format --verify-no-changes`; `dotnet pack` | Design | M1, M5 | GitHub Actions | Done | Build and unit tests on Windows and Linux, `dotnet format --verify-no-changes`, container build and Trivy scan, all jobs of the `CI` workflow. Its Package jobs add `dotnet pack` and a run of the package (2026-12-17) |
| R-105 | The README and the guides in `docs/` cover Discord bot setup (token, privileged intents, permissions), install via `dnx` and `dotnet run`, and client configs (Claude Code, Claude Desktop, Cursor, Codex, n8n) | User | M5 | Doc review | Done | The README has a quickstart (bot, token, invite, `dnx`, client). The guides in `docs/` cover install (`dnx`, `dotnet run`, your own build), the five clients, permissions, intents, the container and the settings |
| R-106 | MIT licence | Design | M1 | LICENSE file | Done | |
| R-107 | Project lives in a GitHub repository under the `KineticSoftware` organisation (`KineticSoftware/Chordly`), with `main` as the default branch and `origin` set to it | User | M1 | `git remote -v`; first push succeeds | Done | Created in phase 4 (R-085). `origin` points at it over SSH, and `main` is the default branch. Never force-push, which the `main` ruleset also blocks (R-089) |
| R-108 | `.gitignore`/`.gitattributes` are committed before anything else; no secrets, `.env`, or build output in history | Design | M1 | Repo check; secret scanning + push protection enabled | Done | |
| R-109 | Test coverage is measured and reported for free: a coverage figure and a readable report (HTML or Markdown) on each pull request, and per-test results in the GitHub Actions job summary | User | Phase 3 | A pull request shows the coverage report; the report lists coverage per class; the build fails below the minimum line coverage | Done | Built 2026-12-17: `--coverage` (Microsoft extension, Cobertura), ReportGenerator as a pinned local tool, `--report-gh` for the per-test list, in the `CI` workflow; first run verified on pull request 19 (87.9% lines when added). Raised to about 98.8% of hand-written lines (generated code left out of the report) with unit tests, tests that run the server binary as a child process, and a fake gateway for the presence and `/botname` services (see PLAN.md section 8). The `CI` workflow fails when line coverage on Linux drops below the minimum (`MIN_LINE_COVERAGE` in `ci.yml`); the confirmed Linux run of pull request 20 showed 97% lines and 88% branches before the fake gateway. The summary is on the run page, not a pull request comment; a comment or badge needs a hosted service, which is free only on a public repository (phase 4) |
| R-110 | Every method in the server has an XML comment that matches its signature (a summary, one `param` for each parameter, a `returns` unless it returns nothing, a `typeparam` for each type parameter), and the comments are kept up to date as the code changes | User | Phase 3 | The build fails (warnings are errors) when a comment names a parameter that does not exist or leaves some out (CS1572, CS1573); `DocCommentTests` fails for a method with no comment or a missing `param`, `returns` or `typeparam` | Done | Asked 2026-12-18. Generated logging methods are exempt (their message is the description) and so are types, properties and fields. Whether the wording is still true is for review to judge; a pull request that changes a method updates its comment |
| R-111 | Work proceeds on milestone branches merged by PR; `main` requires the CI check; docs inventories updated in the same PR as the code | Design | M1+ | Branch protection settings | Done | Every change is a pull request with the inventories updated alongside. Since the repository went public, the `main` ruleset requires a pull request and the eight CI checks (R-089) |
| R-112 | Dependency updates (NuGet, NetCord beta pin) arrive as reviewable PRs (Dependabot or Renovate) | Design | M1 | Config present | Done | `.github/dependabot.yml`: NuGet (NetCord, ModelContextProtocol and test packages grouped), GitHub Actions and the .NET SDK; `DependabotConfigTests`. R-089 still covers the other protections |
| R-113 | Maintain this inventory and FINDINGS.md as work proceeds; update before closing each milestone | User | all | Milestone checklist | In progress | An ongoing practice, applied in every pull request since M1, so it stays open. Statuses of R-010, R-105, R-107 and R-111 were brought up to date on 2026-12-20 |

## 13. Phase 6: limits, previews, setup help, incoming messages, change plans (user request, 2026-12-22)

The plan is in [PLAN.md](../PLAN.md) §17.

| ID | Requirement | Source | Milestone | Verification | Status | Notes |
|---|---|---|---|---|---|---|
| R-115 | `CHORDLY_ALLOWED_GUILD_IDS` limits every call to the listed servers, whichever ID the call names, and refuses a route it cannot classify | User | Phase 6 | Tests per route shape; every route in `API-COVERAGE.md` is classified; refused calls send nothing | Done | `Access/GuardedRequestHandler`. A test runs every covered operation against another server and names the ones that may pass |
| R-116 | `CHORDLY_DIRECT_MESSAGES` turns direct messages off, or limits them to listed users; off by default when a server allow-list is set | User | Phase 6 | Tests for sending and reading, by user ID and by channel ID | Done | |
| R-117 | `CHORDLY_PREVIEW=true` sends no request that changes anything and reports what would have been sent, with secrets masked | User | Phase 6 | A test calls every writing tool and sees no write leave | Done | `Access/PreviewRequestHandler`. `PreviewModeTests` calls every writing tool; opening a direct message and the reply to `/botname` are still sent |
| R-118 | Messages can carry files from base64 data, a guarded `https` download, or a file inside `CHORDLY_FILES_DIR` | User | Phase 6 | Tests for each source, for escapes from the folder and for private addresses | Dropped | Dropped by the owner on 2026-12-22: an upload tool could be made to send the bot token file out of the machine |
| R-119 | `--doctor` reports what is wrong with a setup without changing anything, and `--client-config` prints client settings without the token | User | Phase 6 | Process tests with a fake Discord | Done | `Hosting/Setup/`. The checks run against the fake Discord in process; `ProgramTests` runs both options on the built server without contacting Discord |
| R-120 | Direct messages and mentions of the bot can be fetched by a tool, using no privileged intent | User | Phase 6 | Tests with a fake gateway; a live check on the scratch server | Parked | Parked 2026-12-23 until the server itself can keep such a chat from reaching other channels (PLAN.md §17) |
| R-121 | A change to existing channels, roles and overwrites can be planned, applied only if nothing drifted, and restored | User | Phase 6 | Tests for drift, partial failure and restore | Planned | |
| R-122 | A set of new categories, channels and roles can be planned, applied and removed again | User | Phase 6 | Tests; a live check on the scratch server | Planned | Built only if the owner says so after change plans work (PLAN.md §17) |
| R-123 | The live test server is put back before and after every live test, however the test ended, without the run's help, changing nothing in any other server and naming nothing of the server's in a log | User | Phase 6 | Tests against the fake Discord; a run on the test server | In progress | `LiveRestoreJob`, `restore-live-server.yml`, `live-restore.yml` and `live.yml`; docs/LIVE-TEST-RESTORE.md. First run against Discord 2026-12-30, with nothing to put back |

## Milestone close-out checklist

Before marking any milestone done:
1. Every requirement assigned to it is `Done` or has a recorded reason it moved.
2. Every open finding it was meant to resolve is closed in FINDINGS.md (with evidence).
3. New requirements discovered along the way have rows here.
