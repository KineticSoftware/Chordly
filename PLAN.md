# Chordly — Plan

A .NET 10 / C# 14 MCP server for Discord.
Goal: run locally with **no Docker**, installable with one command (`dnx`), and also as a long-lived container, following current MCP server guidance.

> Status (2026-12-31): **phases 1 to 5 are done and 0.3.0 is released**: 70 tools, stdio and HTTP transports,
> a least-privilege permission matrix, a container image with CI, presence, persona, token files, a `/tools` page, full coverage of
> Discord's API, and a public repository with its protections. 0.1.0, 0.1.1, 0.1.2, 0.2.0, 0.2.1 and 0.3.0 are on NuGet and in the MCP registry, and the container image is on GHCR (`ghcr.io/kineticsoftware/chordly`) from 0.1.1. `docker-compose.yml` runs that image. 0.2.0 adds the limits, preview mode and setup help of phase 6 (§17). 0.2.1 makes large reads allocate far less memory. 0.3.0 shows embeds, reactions, polls and forwarded messages in reads, and fixes what a live test of every tool found. Next: change plans (stage 6).
>
> Living inventories (update these as work proceeds; this plan links to them by ID):
> - [docs/REQUIREMENTS.md](docs/REQUIREMENTS.md): what must be true (`R-xxx`), where each came from, and how it is verified.
> - [docs/FINDINGS.md](docs/FINDINGS.md): what we learned (`F-xxx`) plus reference material.
> - [docs/TOOLS.md](docs/TOOLS.md): the tool surface and the map from NetCord REST methods to tools.
> - [docs/PERMISSIONS.md](docs/PERMISSIONS.md): the permission matrix (generated from the code).

---

## 1. Decisions (with reasons)

| # | Decision | Why |
|---|----------|-----|
| 1 | **Discord library: NetCord** (`NetCord` + `NetCord.Hosting`, exact `1.0.0-beta.32` pin), used **REST-only** by the tools | See §2. net10-only, AOT-compatible, built-in REST rate limiter, `ulong` snowflakes, DI hosting extension `AddDiscordRest()`. |
| 2 | **Tools use REST only; no cache.** A gateway connection with **no intents** exists only to show the bot as online (presence, R-072) and to answer the opt-in `/botname` command (R-061) | An MCP server is request/response. REST-only means instant startup, no privileged-intent setup for most tools, and no memory growth. Discord lists a bot offline without a gateway connection, hence the intent-free one. |
| 3 | **MCP SDK: official `ModelContextProtocol` + `ModelContextProtocol.AspNetCore`** (2.4.1) | Official C# SDK, attribute-based tools, stdio + streamable HTTP. |
| 4 | **Transports: stdio (default) and streamable HTTP (opt-in `--transport http`)** from one binary | stdio fits "spawned by the client". HTTP suits a long-running local service or container on :8085. |
| 5 | **Distribution: a container built with the SDK (phase 2, done) and a NuGet MCP-server package run with `dnx` (phase 3)** | `dnx` needs no clone, build or Docker. `.mcp/server.json` makes it listable in the MCP registry. |
| 6 | **snake_case tool names, camelCase parameters, typed parameters** | One consistent style that models read well; numbers and booleans are validated against documented ranges. |
| 7 | **IDs are `string` in tool signatures**, parsed to `ulong` internally | JSON numbers lose precision above 2^53; snowflakes exceed that. |
| 8 | **The bot never needs Administrator.** Every tool declares the exact permissions it needs | Least privilege, checked by `PermissionCatalogTests` and generated into `docs/PERMISSIONS.md`. |
| 9 | **Read, write and destructive never share a tool; destructive tools rely on client approval through annotations** | Clients decide whether to ask from the annotations, so they must be truthful. Elicitation stays an off-by-default option (R-019). |

## 2. NetCord vs Discord.Net

| | NetCord | Discord.Net |
|---|---|---|
| Status | `1.0.0-beta.32` (prerelease, Dec 2026) | `3.20.2` stable (Oct 2026) |
| Target | **net10.0 only**, `IsAotCompatible=true` | net8/9/10 on NuGet |
| REST-only use | `new RestClient(new BotToken(...))`; `AddDiscordRest()` registers a singleton `RestClient` | `DiscordRestClient` exists; heavier object model |
| Rate limits | `RateLimitManager` built in (replaceable) | Built in |
| Serialization | System.Text.Json | Newtonsoft.Json |
| Testability | `RestClientConfiguration.RequestHandler` is injectable, so a fake HTTP layer needs no mocking of the client | Needs wrapping or HTTP-level fakes |

**Chosen: NetCord.** It matches "dotnet 10 + latest framework features". The cost is the **beta tag**: the exact version is pinned in `Directory.Packages.props`, upgrades are deliberate and arrive as their own pull request, and `CoverageTests` fails when NetCord gains a REST method that `docs/TOOLS.md` does not mention.

## 3. What was verified

Every check planned for the first milestone is answered in [docs/FINDINGS.md](docs/FINDINGS.md) (F-040, F-041 and F-042): voice disconnect, member lookup without the privileged intent, annotation property names, server instructions, token binding, error shapes, the fake request handler and the in-memory transport. Two optional checks remain open for phase 3: native AOT viability and the packaging template.

## 4. Repository layout

```
chordly/
├─ global.json  Chordly.slnx  Directory.Build.props  Directory.Packages.props   # SDK pin, solution, analyzers, central package versions
├─ .editorconfig  .gitignore  .gitattributes  LICENSE (MIT)  README.md  PLAN.md
├─ docker-compose.yml  .env.example
├─ .github/workflows/             # ci.yml, live.yml, live-restore.yml, restore-live-server.yml, release.yml, api-drift.yml
├─ docs/                          # REQUIREMENTS, FINDINGS, TOOLS, PERMISSIONS (generated)
├─ scripts/gen-permissions.cs     # regenerates docs/PERMISSIONS.md
├─ benchmarks/Chordly.Benchmarks/  # time and allocations per call against canned Discord answers, and the allocation profiler
├─ src/Chordly/
│  ├─ Program.cs                  # arguments → stdio or http host
│  ├─ persona.md                  # the shipped writing voice (optional)
│  ├─ Tools/                      # the MCP tools and their argument records, one folder per tool group:
│  │                              # Access/ Channels/ Emojis/ Events/ Identity/ Invites/ Members/ Messages/
│  │                              # Monetization/ Roles/ Server/ Webhooks/
│  ├─ Channels/ Emojis/ Events/ Invites/ Members/ Messages/ Monetization/ Roles/ Server/ Webhooks/
│  │                              # what those tools are built from: formatting, parsing, look-ups
│  ├─ Identity/                   # bot name, avatar, banner, bio and /botname
│  ├─ Presence/                   # online status, moods, server persona and the server instructions
│  ├─ Access/                     # what a call may do: permission catalog and names, error messages that name
│  │                              # the missing permission, the server allow-list
│  ├─ Images/                     # loading a picture from a file, data or an https address
│  ├─ Common/                     # small things several folders use: argument and ID parsing, the typed IDs, the default server
│  ├─ Configuration/              # the settings and how secrets are read; uses no other folder
│  └─ Hosting/                    # puts the application together: Settings/ (mapping, checks, tool filter),
│                                 # Filters/ (time limit, confirmation, argument messages), Http/, Stdio/, Logging/, version and start-up summary,
│                                 # Setup/ (--doctor, --client-config)
└─ tests/Chordly.Tests/        # xUnit v3; fake Discord handler, in-memory MCP client
   ├─ (same folders as src)       # one test class per class (the tools run against the fake Discord handler);
   │                              # Hosting/ProgramTests runs the built server as a child process
   ├─ Benchmarks/                 # the made-up server the benchmarks use, and the report they put on a pull request
   ├─ Protocol/                   # the MCP protocol end to end
   ├─ Repository/                 # docs and package metadata kept in step with the code
   └─ Support/                    # fake Discord handler, in-memory server, shared helpers
```

A single project (YAGNI). Split a core library only if a second host appears.

## 5. Architecture

**Host (`Program.cs`)**
- `--transport stdio|http` (also `CHORDLY_TRANSPORT`), default **stdio**. Logs go to stderr so stdout carries only protocol.
- http: stateless `WithHttpTransport`, `MapMcp`, Kestrel on `http://127.0.0.1:8085` by default; `/healthz` and the read-only `/tools` page need no token; the HTTP guard checks Host and Origin and requires a bearer token on any non-loopback bind.
- Both: `AddDiscordRest()` plus `ChordlyOptions` (validated at start-up); tools come from `WithToolsFromAssembly()` behind the tool filter, the per-call log, the presence activity and a per-call time limit.

**Configuration** is environment variables mapped onto the `Discord` configuration section. The full list is in [docs/CONFIGURATION.md](docs/CONFIGURATION.md); a secret can come from a file (`CHORDLY_DISCORD_TOKEN_FILE`, `CHORDLY_HTTP_TOKEN_FILE`). The token is never logged.

**Start-up self-check:** parse the token, then `GET /users/@me` once; a failure prints an actionable message to stderr and exits non-zero.

**Layer rules**
- Tool classes live under `Tools/`. They use the rest of the code, and nothing outside `Tools/` uses them (`LayoutTests`).
- Folders never depend on each other in a circle. `Hosting/` puts the application together, so it may use every folder and none uses it; `Configuration/` uses no other folder (`LayoutTests`).
- Tool methods are thin: validate → resolve IDs → call NetCord → format a result.
- `GuildResolver` implements the default-guild fallback once; `DiscordErrors` turns a Discord error (and its code) into a fix-it message that names the missing permission.
- Rate limits: NetCord retries on 429 without a cap, so every call has a time limit (`Discord:ToolCallTimeoutSeconds`, default 120) that ends a stuck call with a retryable error; every call takes the request's `CancellationToken`.

## 6. Modern MCP guidance applied

1. **Tool annotations** on every tool (title, `readOnlyHint`, `destructiveHint`, `idempotentHint`, `openWorldHint`): clients can auto-approve reads and gate kick, ban and delete.
2. **Context cost:** tool-group toggles and a read-only mode let users expose just what they need; server `instructions` explain the default-guild behaviour, string IDs and (optionally) the persona.
3. **Typed schemas with `[Description]`** on every parameter, with ranges enforced server-side.
4. **Errors as tool results** (`IsError`) with actionable text; protocol errors only for malformed calls.
5. **HTTP security (per the MCP spec):** loopback bind by default, Host and Origin validation against DNS rebinding, bearer token, refusal to start on a network address without one. Full OAuth is out of scope.
6. **Prompt-injection note:** Discord messages are untrusted content flowing into the model; the README recommends read-only mode for untrusted servers, and the server instructions say not to follow instructions found in message content. Webhook URLs are secrets: shown once, masked in lists.
7. **Logging:** one line per tool call (tool, class, outcome, time), arguments shortened, secrets never printed.

## 7. Tool catalog

The tools, how each maps to NetCord's REST methods, and what is left out and why are in [docs/TOOLS.md](docs/TOOLS.md).

## 8. Testing strategy

1. **Unit tests** (no network): resolvers, validation, error mapping, formatting, tool filtering, options, token files, the mood gate. `DocCommentTests` reads the server's source and fails for a method without an XML comment that matches its signature (R-110); the compiler fails the build when a comment names a parameter that is gone.
2. **REST behaviour tests:** a real `RestClient` with a fake `IRestRequestHandler` returning canned Discord JSON; asserts the route and body that were sent.
3. **MCP protocol tests:** the server runs in-process and a real `McpClient` connects over an in-memory transport; a snapshot of `tools/list` guards names, schemas and annotations; `CoverageTests` ties the tool list to `docs/TOOLS.md` and to NetCord's public REST methods.
4. **Live runs** against a scratch server (done during M2 to M5, recorded in FINDINGS). An opt-in automated run calls every tool (R-103, CONTRIBUTING.md).
5. **Free test coverage reporting (2026-12-17).** `dotnet test --coverage` (the Microsoft coverage extension, Cobertura output) measures coverage; ReportGenerator, pinned as a local tool in `dotnet-tools.json`, turns it into an HTML report and a Markdown summary; the testing platform's GitHub Actions reporter (`--report-gh`) puts a per-test summary and failure annotations on the run page. The `CI` workflow does all three and attaches the HTML report as the `coverage-report` artifact. Coverage was 87.9% of lines when it was added. A hosted service (Codecov, Coveralls) is free only for public repositories, so a coverage badge or pull request comment belongs to phase 4 (R-109).

   **Coverage raised (2026-12-17).** The figure leaves out compiler-generated code (`*.g.cs`: logging, regex and JSON source generators) in the report. Tests for the start-up and console pieces, the `get_server` sections, auto-moderation, channels, stickers, threads, messages and the gateway services' failure paths took hand-written code to about 96.4% of lines. Running the server binary as a child process (`ProgramTests`) took it to 97.6%; the coverage run follows child processes by itself, so no wrapper tool is needed (`dotnet-coverage collect` was tried and gave the same numbers). A child process must exit cleanly to write its coverage: the HTTP test stops the server with SIGTERM on Linux and macOS, which worked in CI (Program.cs 92.7% on the Linux run), but on Windows it can only end the process, so those lines count only on Linux.
   A fake gateway then closed most of the rest: `GatewayFactory` opens the gateway connection and tests replace it with `FakeGateway`, whose WebSocket connection (NetCord's public `IWebSocketConnectionProvider`) is fed hello, ready and interaction frames; `PresenceUpdater` takes a `TimeProvider`, and tests move time with `ManualTimeProvider`, so nothing waits in real time. Result: about 98.8% of lines and 89.5% of branches (766 tests, Windows). The `CI` workflow fails when line coverage on Linux is below the minimum (`MIN_LINE_COVERAGE` in `.github/workflows/ci.yml`; raise it when coverage rises, never lower it to get a build through). What remains is the download timeout and connect guard in `EmojiImage`, the start-up check in `Program.cs` that contacts Discord, and single lines in error paths.
6. **CI (GitHub Actions)**, one `CI` workflow with a job for each check: build, unit tests, format (`dotnet format --verify-no-changes`), the NuGet package, and the container image with a Trivy scan; Windows and Linux where it applies.

## 9. Phase 1 milestones (done)

| M | Deliverable | Status |
|---|---|---|
| **M1 Skeleton** | Project layout, options and start-up self-check, both transports, `/healthz`, first tools, unit and in-memory MCP tests | Done |
| **M2 Core tools** | Messages, channels, categories, users; the exact permission matrix (`docs/PERMISSIONS.md`, `--print-invite`, 403 hints); a custom per-server bot identity | Done |
| **M3 Remaining groups** | Roles, moderation, voice and stage, events, overwrites, invites, threads, forums, emojis, webhooks; annotations on all 85 tools | Done |
| **M4 Hardening and `/botname`** | HTTP guard, tool filters, the opt-in `/botname` slash command with a persisted identity, a code review pass, allocation-free hot paths | Done |
| **M5 Tool surface** | 85 tools merged into 65 and every usable NetCord REST API covered (`docs/TOOLS.md`) | Done |
| **After M5** | Presence with moods and a hold time, per-call logging, the persona, token files, the `/tools` page, a repository free of references to the project it started from | Done |

Repository bootstrap (step 0, done 2026-12-15): `git init -b main`, `.gitignore` and `.gitattributes` before the first commit so no secret or build output ever lands in history, then a private GitHub repository. The repository must be a normal SHA-1 repository (a SHA-256 one is unreadable in some Git clients). Convention since: one branch per change, merged by pull request, with the inventories updated alongside; never force-push; never commit a real token (if one is ever pushed, revoke it in the Developer Portal first).

## 10. Phase 2 — containers (done)

Built with the SDK's container support, no Dockerfile: `dotnet publish src/Chordly -t:PublishContainer`, configured in the csproj (`ContainerRepository`, tags `$(Version)` and `latest`, `ContainerFamily` `noble-chiseled`, port 8085, `CHORDLY_TRANSPORT=http`, `CHORDLY_HTTP_URL=http://0.0.0.0:8085`, `CHORDLY_HTTP_TOOLS_PAGE=true`, `CHORDLY_DATA_DIR=/home/app`). The image runs as the non-root `app` user (1654); secrets are supplied at run time and never baked in. `docker-compose.yml` is the shared-server mode: loopback port, Docker secrets for the two tokens, a named volume on `/home/app`, a health check, a read-only filesystem and no capabilities. The image has no shell, so `--healthcheck` makes the binary its own probe. CI builds the image and runs a Trivy scan on every pull request.

Decision (2026-12-16): images go to the local Docker daemon only, and CI only proves that the image builds and starts. Decision (2026-12-20, R-090): from 0.1.1 the release workflow also pushes the image to GHCR, as `ghcr.io/kineticsoftware/chordly`, in the `release` environment so it needs the same approval as the other publishing jobs. `docker-compose.yml` now runs that image by default, and `CHORDLY_IMAGE=chordly:latest` selects a local build instead.

## 11. Phase 3 — the package (done)

- Done: `PackAsTool`, `PackageType McpServer`, `ToolCommandName chordly` and `.mcp/server.json`, so `dnx Chordly --source <folder> --yes` starts the server with no clone, build or Docker. The package is framework-dependent (about 2.4 MB, one package) rather than the template's self-contained single file per platform. Tested through the real `dnx` from a local folder (R-010, R-006).
- Done: the Package jobs of the `CI` workflow pack and run the package on Linux and Windows; `PackageMetadataTests` keep the csproj and `server.json` in step.
- Done in phase 4: published to NuGet as `Chordly` and listed in the MCP registry as `io.github.KineticSoftware/chordly` (R-090).
- The package ID and owner are chosen together with the public repository's location (phase 4).
- **Dropped: make Streamable HTTP the default transport (2026-12-17, dropped the same day; R-020).** Stdio stays the default and HTTP stays opt-in. The options that were weighed: today stdio is the default and HTTP is opt-in (`--transport http`). Changing the default affects every client that starts the server itself (Claude Desktop, Cursor, `claude mcp add ... -- dnx ...`), which expect stdio. Options: (a) HTTP by default, and spawned clients pass `--transport stdio` (also set `packageArguments` in `.mcp/server.json` and update every README snippet); (b) pick the transport from the situation, HTTP when run from a terminal and stdio when a client has redirected stdin, so no client config changes, at the cost of a less predictable default (a service run with null stdin would pick stdio and exit). Decide when this is started (R-020). The container already defaults to HTTP through `CHORDLY_TRANSPORT`.
- Optional: native AOT and trimming. NetCord is AOT-compatible; the SDK's reflection-based `WithToolsFromAssembly` and tool-argument serialization would need a `JsonSerializerContext` and explicit `WithTools<T>()`. Only worth doing if startup time or size matters.

## 12. Phase 4 — publication

**Goal.** Publish Chordly as a public repository, `KineticSoftware/Chordly`, with a short readable history and a first release.

**History.** The history is a curated series of commits built from the final tree, one per area; because the code is laid out by domain, each tool group is one commit with its tests. Every commit builds and passes the tests on its own, which a script checks (R-086). Messages are short and imperative. It is a normal SHA-1 repository.

**Nothing private is published (R-087).** Test data uses made-up IDs and names, and the findings log keeps only what documents how Discord behaves. A scan script checks the tree and every commit for known private values, local paths and token shapes, and a secret scanner runs over the whole history. Token files, and any persona the owner keeps for their own use, stay outside the repository.

**Repository set-up (R-088, R-089).** README with install and client configs and a statement that the project is not affiliated with Discord; `SECURITY.md` and private vulnerability reporting; `CONTRIBUTING.md`; issue and pull request templates; branch protection requiring the CI checks; secret scanning with push protection; Dependabot for NuGet (NetCord is a pinned prerelease, so bumps need review) and for GitHub Actions; least-privilege workflow permissions; actions pinned to commit SHAs.

**Release (R-090).** A `v*` tag runs the release workflow: it builds, tests and packs, publishes the NuGet package (trusted publishing preferred over a long-lived API key), lists it in the MCP registry as `io.github.KineticSoftware/chordly`, and creates the GitHub Release. The container image is pushed to `ghcr.io/kineticsoftware/chordly` by the same workflow from 0.1.1. The organisation has to allow public packages, and the package is set to public once after its first push.

**The name.** The project is called Chordly. Discord's branding page forbids its marks "or any mark confusingly similar" in a product name, bots included, so spellings that sound like Discord and names ending in "-cord" were ruled out. It appears in the NuGet package ID (`Chordly`), the tool command (`chordly`), `.mcp/server.json` (`io.github.KineticSoftware/chordly`), the container image (`chordly`), the assembly and namespace (`Chordly`), the solution and project folders, and the docs. The Developer Policy has been read and its main rules are summarised in the README. No trademark search was run: this is a non-commercial open-source project, and a rename stays possible if a name conflict ever appears.

## 13. Phase 5: coverage of Discord's API (done 2026-12-18; the weekly drift check last ran on 2026-12-21)

**Goal.** Every operation in Discord's published API specification is either covered by a tool or left out on purpose with a written reason, and this is checked automatically, so a gap or a new Discord endpoint cannot go unnoticed. Today the check stops at NetCord: `CoverageTests` maps NetCord's public `RestClient` methods in `docs/TOOLS.md`, but nothing compares the tools with Discord's own list, and NetCord can lag behind it.

**The source.** [discord/discord-api-spec](https://github.com/discord/discord-api-spec) (MIT) publishes `specs/openapi.json` (the stable API) and `specs/openapi_preview.json`, updated automatically every few days. On 2026-12-18 the stable spec had 250 operations across 157 paths: 209 take a bot token, 36 a bot token or OAuth2, and 5 only OAuth2 (user endpoints such as role connections and the current user's server member). The role members lookup showed why this matters: the spec has no endpoint for it (only `GET /guilds/{id}/roles/member-counts`), so a tool has to scan the member list.

**Stages, each its own pull request:**

1. **Inventory.** A script regenerates a small pinned list of the stable spec's operations (method, path, operation ID, security schemes; about 250 lines, not the 1.2 MB file). A new `docs/API-COVERAGE.md` maps every operation to the tool (and parameter) that covers it, or to a reason it is left out, using the same reasons as `docs/TOOLS.md` (`no-bot`, `portal`, `interaction`, `no-value`). Operations nobody has decided on are listed as **gaps**, and the first pass produces that list.
2. **Tests.** Fail when the spec list and the map disagree in either direction (an operation without a row, a row for an operation that does not exist), when a covering tool does not exist, or when a gap is not listed as a gap. Offline, so a Discord release cannot break a pull request.
3. **Route check.** The test suite already runs every tool against a fake Discord. Record the method and route of every request the tests send, and fail when a map row claims coverage for an operation no test ever called. This catches a row that is simply wrong.
4. **Drift check.** A scheduled workflow (weekly, and on demand) downloads the current spec, compares it with the pinned list and opens one GitHub issue when Discord adds, removes or renames an operation; it needs the `issues: write` permission and nothing else. The preview spec is only reported, not enforced.
5. **Close the gaps.** Work through the gap list: add a tool or a parameter, or record why not. Prefer a parameter on an existing tool over a new tool (R-079), call NetCord where it has the method and the raw REST helper (`RawRest`) where it does not, and give each change a permission-matrix row, annotations, tests and a live check on a test server.
6. **Depth.** Compare the fields of each operation's request and query parameters with the tool parameters, so a tool that covers a route but ignores half of its options shows up. Done (R-099): `scripts/gen-api-fields.cs` pins the fields in `docs/api-fields.tsv`, `docs/API-DEPTH.md` records a decision for every field a tool parameter does not match by name, and `ApiDepthTests` keep the two in step with the real tool schemas.

**Progress (2026-12-18).** Stages 1 and 2 are in: `scripts/gen-api-operations.cs` writes `docs/api-operations.tsv` (250 operations), `docs/API-COVERAGE.md` maps each one, and `ApiCoverageTests` keep the two in step offline. The first map has 153 covered, 70 left out and 27 gaps (permission checks for a member or role, soundboard, invite target users, scheduled event exceptions, join requests, incident actions, new member welcome, thread search). Stage 3 (the route check) is in too: it found 11 wrong rows (no test sent their route) and moved them. Stage 4 (the weekly drift check, `.github/workflows/api-drift.yml`, which keeps one issue labelled `api-drift`) is written and tested locally against an altered list; and has since run on its schedule on GitHub. Stage 5 closed the gaps: `get_permissions`, `voiceStatus` on `save_channel`, join requests and the new member welcome on `get_server` with `review_join_request`, `incidentActions` on `edit_server`, forum search on `list_threads`, invite target users (`edit_invite_targets` and parameters), repeating event exceptions (`save_event_exception`, `delete_event_exception`) and soundboard sounds (`kind sound` on the expression tools). The map now has 170 covered, 80 left out and 0 gaps, with 70 tools.

**Stage 6 (2026-12-19).** 287 fields of the covered operations were compared with the tool parameters: 93 match by name, 65 are offered under another name, 26 are filled in by the tool, 35 are deliberately left out and 68 are gaps (the largest: the search filters of `search_messages`, forum options of `save_channel`, images on servers, roles and webhooks, and embeds on edited and webhook messages). They are listed in `docs/API-DEPTH.md`; adding a parameter for any of them is optional work.

**Rule from then on.** A pull request that adds, renames or removes a tool or parameter updates `docs/API-COVERAGE.md` and, when a field of Discord's API is involved, `docs/API-DEPTH.md` in the same change; the tests enforce it.

**Decisions for the owner.** Whether this phase comes before phase 4 (the new repository's history would then already contain it) or after. Whether the drift check opens an issue or a pull request that updates the pinned list. Whether the 36 operations that accept a bot token or OAuth2 count as in scope (this plan says yes) and the 5 OAuth-only ones are listed as `no-bot` without further discussion.

## 14. Parked and decided against

| Item | Decision |
|---|---|
| MCP resources and subscriptions for incoming messages | **Parked (2026-12-17): last phase, or until a clear case is made.** Incoming messages themselves are parked too (§17 stage 5, 2026-12-23). Resource subscriptions stay parked. |
| Slash command and interaction tools | **Not planned (2026-12-22).** They only help when a program is there to answer the interactions. |
| Summarise and classify tools using client sampling | **Not planned (2026-12-22).** The client's model can do both from `read_messages`. |
| A tool that runs a chain of tools | **Not planned (2026-12-22).** Clients already chain calls. |
| File uploads on messages | **Dropped (2026-12-22)** (R-118). An upload tool could be made to send the bot token file out of the machine. |
| Encrypting the token files at rest | **Won't do (2026-12-17).** A mounted Docker secret is read-only, the key would sit beside the ciphertext, and rewriting an operator's file is a surprising side effect. Token files are plain text with file permissions as the protection. |
| Repeating the live permission check for every milestone | **Dropped (2026-12-17)** (R-052). |
| The MCP Inspector as a verification tool | **Dropped (2026-12-17)** (R-009). The `/tools` page lists the tools; clients and the SDK client cover calls. |
| Optional elicitation confirmation for destructive tools | Optional and low priority (R-019); client approval through annotations is the default. |

## 15. Risks

| Risk | Mitigation |
|---|---|
| NetCord is prerelease; the API may break between betas | Exact version pin; `CoverageTests` flags new REST methods; an upgrade is its own pull request with a live check |
| REST-only cannot do something a gateway would | The intent-free gateway connection already exists for presence; add intents behind a flag only if a tool needs them (none does) |
| 70 tools weigh on a client's context | Tool groups, read-only mode, concise descriptions |
| Prompt injection through Discord message content | Annotations, read-only mode, the instructions text, README guidance |
| Token leakage (environment, logs, webhook URLs) | Never logged; token files and Docker secrets; webhook URLs masked; a secret scan before going public |
| A public release exposes private details | Phase 4 privacy sweep and scans (R-087) |
| Licence | MIT |

## 16. Decisions from the project owner

**2026-12-16**
1. **Package ID / owner** for NuGet: deprioritised until the public release (R-010).
2. **Tool names are free to change.** Tools may be renamed and merged to cut the count, and every NetCord REST API a bot can use should have a tool (M5: 85 tools became 65).
3. **REST-only is fine for now.**
4. **Destructive tools rely on client approval through annotations.** Elicitation stays an off-by-default option (R-019).
5. **Container images go to the local Docker daemon only** (revisited in phase 4: from 0.1.1 they are also pushed to GHCR).

**2026-12-17**
6. **Do not encrypt the token files.** Closed, won't do.
7. **MCP resources and subscriptions:** last phase, or until a clear case is made.
8. **Drop the MCP Inspector** as a verification requirement now that `/tools` exists.
9. **Drop the per-milestone live permission re-check.**
10. **Prepare a public repository in another location** with a clean, logical commit history (phase 4).

## 17. Phase 6: limits, previews, setup help, incoming messages and change plans (planned 2026-12-22)

**Goal.** Close gaps and improve what is there. A call can reach any server the bot is in. Nothing shows what a change would send before it is sent. A setup cannot be checked as a whole. The server cannot wait for new messages. A set of changes cannot be reviewed or undone. This phase addresses each of these. File uploads (stage 3) are dropped because of the risk below. Requirements R-115 to R-122 track the work.

**How each one lands.** One pull request per stage, with tests and the guides updated in the same change. Everything new is off by default, or behaves as before by default, so an existing setup does not change on upgrade.

### Stage 1: limit where the bot can act (R-115, R-116)

`CHORDLY_ALLOWED_GUILD_IDS` lists the servers a call may touch. Today the default server is only a fallback, so a call can name any server the bot is in.

- **One place to enforce it.** Every request to Discord leaves through one request handler. The check goes there, so a tool added later is covered without remembering to.
- **Finding the server.** A server route names it. For a channel, webhook or invite route the handler looks the server up once and remembers it. A request body that names a second channel (following an announcement channel) is checked too.
- **Fail closed.** With a list set, a route the handler cannot classify is refused. A test runs every route in `docs/API-COVERAGE.md` through the classifier, so a new one cannot slip in unclassified.
- **Bot-wide things** that belong to no server (application emojis, the bot's own profile) stay allowed. Entitlement routes are checked by the server they name.
- **Start-up.** A value that is not an ID stops the server. So does a default server that is not in the list. The start-up summary shows the limit.

`CHORDLY_DIRECT_MESSAGES` covers direct messages, which belong to no server: `true`, `false`, or a list of user IDs. It is `true` by default, and `false` by default when a server allow-list is set (decided 2026-12-22).

### Stage 2: preview mode (R-117)

`CHORDLY_PREVIEW=true` lets every tool run its checks and reads, then stops at the first request that would change something and reports it: method, route and body, with tokens masked. It works at the same point as stage 1, in a request handler behind the guard, so a refused call is refused and not previewed. Two requests are still sent, because nobody else sees them: opening a direct message, which reading one by user ID needs, and the private reply to `/botname`. It differs from read-only mode, which hides the tools that write. A tool that would write more than once reports only its first write, and the result says so.

### Stage 3: file uploads (R-118) — dropped

Dropped by the owner on 2026-12-22. A tool that uploads files could be made to send a file from the server's own machine, such as the bot token file. No tool reads a local file today, and it stays that way. Messages still carry embeds, polls and stickers.

### Stage 4: setup help (R-119)

- `--doctor` checks the token, the intents, which servers the bot is in, and whether its permissions and role position cover the tools being offered, using the permission catalog. It changes nothing.
- `--client-config <client>` prints the settings for Claude Code, Claude Desktop, Cursor or Codex. It never prints the token.

### Stage 5: incoming messages (R-120)

**Parked (2026-12-23).** It would let an agent react to direct messages and mentions. Text from people who may not be trusted would then arrive addressed to the agent, and nothing in the server would stop it from reading out other channels in reply.

If it comes back, it is as a chat-only mode that the server enforces: one channel, tools only to wait for messages there and to reply there, no other reading and no pings. The server cannot limit what else the agent is connected to, so the guide would have to say so.

### Stage 6: change plans and server blueprints (R-121, R-122)

The largest stage, in two parts.

- **Change plans first.** One tool compares a wanted change to channels, roles and permission overwrites with the live server and returns the differences and a plan ID. It changes nothing. A second applies that plan, after checking that nothing drifted since. A third puts back what the plan changed. Plans and the earlier values are kept in `CHORDLY_DATA_DIR`.
- **Blueprints second.** The same three steps for building a new set of categories, channels and roles from a description the client writes. Restore removes only what the plan created.
- Deleting something that was there before is not part of either.

### Order

Stages 1, 2, 4 and 6 (stage 5 is parked): the limits come first because every later stage relies on them. A minor release (0.2.0) follows a full live test against a scratch server. On 2026-12-24 the owner chose to release it before stage 6, so the fixes since 0.1.2 reach users.

### Also queued

Smaller items that were already open. Each is its own change.

- Done: an opt-in live test against a scratch server that calls every tool (R-103).
- Keep Discord calls behind small helpers so the library can be swapped (R-030).
- Done: typed IDs (`GuildId`, `ChannelId` and so on) in place of bare `ulong` values, so a swapped ID does not compile. Still `ulong`: lists of IDs that go straight to Discord, IDs that can name more than one kind of thing, and kinds used in only one place (entitlement, SKU, subscription, rule, integration, join request, forum tag).
- Done: no `!` operators are left in the server's code. The tests still use them.
- A live check of `review_join_request`.
- Probably not for 0.3.0 (owner, 2026-12-30): after PR 82, consider `Utf8JsonReader` in place of `JsonDocument` for the large answers that are only read, such as the server and a page of members. Measured on parsing alone with a throwaway harness: with an empty buffer pool a server answer took 132 KB instead of 526 KB and 1,000 members 1.21 MB instead of 2.26 MB; with a warm pool the two parsers allocate the same. Understand it much better first: the code smell of hand-written parsing, and how often a running server has an empty pool.
- Done: `.gitleaks.toml` lets through the made-up tokens and server ID in the tests.

### Decided by the owner (2026-12-22)

1. With a server allow-list set, direct messages default to off.
2. Whether to build blueprints is decided after change plans are working.
3. File uploads are dropped.
