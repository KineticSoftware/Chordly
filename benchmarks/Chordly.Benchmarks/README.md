# Benchmarks and allocation profiling

Both run the real tools, filters and logging against canned Discord answers (`Harness/`). No token or network is needed. The services, tools and filters are registered by the methods `Program.cs` uses, so a change there is measured too. The HTTP guard and endpoint are set up again in `Harness/HttpServer.cs`; keep that in step with `Program.cs`. Left out: real HTTP to Discord, TLS, rate limits, and the gateway connection behind the bot's status. A `Discord__` setting in the environment stops the run, since it would change the figures.

The benchmarks use server GC, as the server does, with a fixed number of heaps. With a changing number, which is the default, .NET 10 miscounts allocated bytes ([dotnet/runtime#118826](https://github.com/dotnet/runtime/issues/118826)) and BenchmarkDotNet's Allocated column is wrong.

Run from the repository root. Everything is written under `artifacts/benchmarks/`.

## Benchmarks (time and bytes per operation)

```powershell
dotnet run -c Release --project benchmarks/Chordly.Benchmarks -- --filter "*"
```

| Class | What it measures |
| --- | --- |
| `ToolCallBenchmarks` | A whole call on stdio: one JSON-RPC line in, one out |
| `HttpToolCallBenchmarks` | The same over stateless HTTP |
| `LayerBenchmarks` | NetCord's share ("Fetch") apart from Chordly's ("Format") |
| `PerCallBenchmarks` | The argument log, and the server-wide search |

Add `--job short` for a quicker run with rougher times. The allocation column stays accurate.

## Allocations only (what a pull request shows)

```powershell
dotnet run -c Release --project benchmarks/Chordly.Benchmarks -- allocations
```

Prints the bytes a call for every scenario in about a minute. `--json <file>` keeps the figures, and `--baseline <file>` shows the change against figures kept earlier. The Test workflow runs it on a pull request and on its base branch, and puts both in the pull request's report comment. Each side is measured with its own benchmark code, so a changed scenario or canned answer shows as a change too.

## Allocation profile (which code and which types)

```powershell
dotnet run -c Release --project benchmarks/Chordly.Benchmarks -- profile
```

Give parts of scenario names after `profile` to run only those, such as `profile list_ http:`. The report is `artifacts/benchmarks/profile/report.md`: for each scenario the exact bytes a call, and from the runtime's allocation sampling the components, types, allocation sites and Chordly methods behind them. The `.nettrace` files beside it open in PerfView or Visual Studio.

Shares come from samples, so small rows move a little between runs.
