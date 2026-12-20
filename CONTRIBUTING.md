# Contributing to Chordly

Thanks for helping. Small, focused pull requests are the easiest to review.

## Set up

You need the .NET SDK pinned in `global.json`. No Discord token or network is needed to build or test.

```powershell
dotnet build Chordly.slnx
dotnet test --solution Chordly.slnx
dotnet format Chordly.slnx
```

The build treats warnings as errors. Tests run the real tools against a fake Discord HTTP layer (`tests/Chordly.Tests/Support`), so a new tool or option needs a test there. Run `dotnet format Chordly.slnx --verify-no-changes` before you push; CI checks it.

## How the code is laid out

The source is organised by domain. Each tool group (`Channels`, `Messages`, `Members`, `Roles`, `Server`, `Emojis`, `Events`, `Invites`, `Webhooks`, `Monetization`) has a folder with its tool classes, helpers and argument records; `Access`, `Identity`, `Presence`, `Common` and `Hosting` hold what several groups share. Tests mirror the folders. PLAN.md describes the layout and the reasons for it.

## Rules the tests enforce

- **Every method has an XML comment** that covers all its parameters (`DocCommentTests`). A tool's description is its comment.
- **Every tool declares the Discord permissions it needs** with `[RequiresDiscordPermissions]`; `docs/PERMISSIONS.md` is generated from them (`scripts/gen-permissions.cs`) and checked.
- **Tool names, groups and the map to NetCord methods** are listed in `docs/TOOLS.md`; `docs/API-COVERAGE.md` accounts for every Discord API operation. Adding or changing a tool means updating these.
- **Coverage** of hand-written code must stay at or above the minimum in `.github/workflows/test.yml`. Raise the minimum when coverage rises; never lower it to get a build through.

## Style

- Keep per-call code allocation-free where it is sensible: spans, pooled `StringBuilder`s, `SearchValues`, `FrozenDictionary`, source-generated JSON, regex and logging; no LINQ, closures or throwaway strings on paths that run on every call. Say in the pull request what you avoided.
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
