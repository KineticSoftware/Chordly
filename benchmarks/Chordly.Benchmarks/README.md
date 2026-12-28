# Benchmarks and allocation profiling

Both run the real tools, filters and logging against canned Discord answers (`Harness/`). No token or network is needed. The services, tools and filters are registered by the methods `Program.cs` uses, so a change there is measured too. The HTTP guard and endpoint are set up again in `Harness/HttpServer.cs`; keep that in step with `Program.cs`. Most calls get their Discord answers without HTTP; the `discord:` scenarios and `DiscordHttpBenchmarks` get the same answers over a loopback port (`Harness/LoopbackDiscord.cs`), to show what the connection costs. Left out: TLS, HTTP/2, rate limits, and the gateway connection behind the bot's status. A `Discord__` setting in the environment stops the run, since it would change the figures.

The benchmarks use server GC, as the server does, with a fixed number of heaps. With a changing number, which is the default, .NET 10 miscounts allocated bytes ([dotnet/runtime#118826](https://github.com/dotnet/runtime/issues/118826)) and BenchmarkDotNet's Allocated column is wrong.

Run from the repository root. Everything is written under `artifacts/benchmarks/`.

## The made-up server

`Harness/*Fixtures.cs` describe one very large server, within Discord's limits, so that costs that grow with a server show:

| What | How much |
| --- | --- |
| Members | 100,000, in order of ID; 0 to 30 roles each, about 8 on average |
| Roles | 150, one of them held by 1 member in 50 |
| Channels | 500 of every type, 20 of them categories; 0 to 20 permission overwrites each, for roles and for members |
| Emojis and stickers | 500 and 60 |
| Messages | 300 authors; 2 to 2,000 characters; some with embeds, files, mentions, a replied-to message and reactions |
| Server-wide search | 10,000 hits, 25 a page |

`CannedDiscord` honours `limit`, `after`, `before` and `offset`, and fails for a request it has no answer to or Discord would refuse. A page is built when it is first asked for, which is the call that checks a scenario before it is measured, and is the same array after that. The check also looks for text that shows the size and the last page, such as "Stopped after scanning 20000 members (up to ID ...)". Tests are in `tests/Chordly.Tests/Benchmarks/`.

Changing the server changes every figure, so do it in a pull request of its own.

## Benchmarks (time and bytes per operation)

```powershell
dotnet run -c Release --project benchmarks/Chordly.Benchmarks -- --filter "*"
```

| Class | What it measures |
| --- | --- |
| `ToolCallBenchmarks` | A whole call on stdio: one JSON-RPC line in, one out |
| `HttpToolCallBenchmarks` | The same over stateless HTTP |
| `DiscordHttpBenchmarks` | Calls that reach the made-up Discord over real HTTP, with Chordly's request handler and with NetCord's |
| `LayerBenchmarks` | NetCord's share ("Fetch") apart from Chordly's ("Format") |
| `PerCallBenchmarks` | The argument log, and the reads and searches that take Discord's JSON as it is: messages and the channel list |

Add `--job short` for a quicker run with rougher times. The allocation column stays accurate.

## Allocations only (what a pull request shows)

```powershell
dotnet run -c Release --project benchmarks/Chordly.Benchmarks -- allocations
```

Prints the bytes a call for every scenario in about a minute. Three runs agree to within 0.5%; the largest calls are repeated less often, as set in `Harness/Scenarios.cs`. `--json <file>` keeps the figures, and `--baseline <file>` shows the change against figures kept earlier. The CI workflow runs it on a pull request and on its base branch, and puts both in the pull request's report comment. Each side is measured with its own benchmark code, so a changed scenario or canned answer shows as a change too.

## Allocation profile (which code and which types)

```powershell
dotnet run -c Release --project benchmarks/Chordly.Benchmarks -- profile
```

Give parts of scenario names after `profile` to run only those, such as `profile list_ http:`. The report is `artifacts/benchmarks/profile/report.md`: for each scenario the exact bytes a call, and from the runtime's allocation sampling the components, types, allocation sites and Chordly methods behind them. The `.nettrace` files beside it open in PerfView or Visual Studio.

Shares come from samples, so small rows move a little between runs.
