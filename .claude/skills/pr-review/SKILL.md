---
name: pr-review
description: >-
  Review a Chordly pull request or branch: behaviour, layout rules, tests, comments and an allocation-free pass over the
  changed code. Use when asked to review a pull request, a branch or a diff in this repository, and before opening one.
---

# Reviewing a Chordly pull request

Review the difference between the branch and its **base**, not `main`: a stacked pull request is based on the branch below it.

```powershell
gh pr view <number> --json baseRefName,headRefName,title,body
git diff origin/<base>...origin/<head>
```

Only report. Do not change the branch, post comments or merge unless you were asked to.

## 1. Behaviour

Read every changed line, and for moved code read it next to the code it replaces.

- Tool names, parameters, descriptions, permissions and the text each tool returns are what clients depend on. A refactor changes none of them.
- Arguments are still checked in the same order, before the first request to Discord, so the same bad call gets the same error.
- Requests to Discord are the same ones, in the same order. A change to the server is not made before the checks that could refuse it.
- `DiscordErrors.RunAsync` takes the caller's method name to find the permissions for its error hint. It must still be called from
  the tool method, or be given `nameof` that method.
- Exceptions that were caught are still caught around the same calls, and no wider.
- NetCord types are not always related the way their names suggest (`StageGuildChannel` is not a `VoiceGuildChannel`). Check a type
  test against the NetCord source or an interface.

## 2. Layout

`LayoutTests` enforces most of this; check what it cannot.

- `Tools/<group>/` holds tool classes and their argument types. A tool method validates, resolves IDs, calls Discord and returns.
- Code outside `Tools/` does not use a tool class. One tool group does not use another. No folders depend on each other in a circle.
- A new folder is added to the layout in `PLAN.md`.

## 3. Tests and comments

- Every new class has its own test class in the mirroring folder, not only tests that reach it through a tool.
- A bug fix has a test that fails without the fix.
- Every method has an XML comment covering its parameters, and the comment is still true after a move.
- A new or changed tool has `[RequiresDiscordPermissions]` and updated `docs/TOOLS.md` and `docs/PERMISSIONS.md`.

## 4. Allocations

The project keeps per-call code allocation-free where it is sensible (R-071, "Style" in `CONTRIBUTING.md`). Go through **every
added line**, including code that was only moved: a move is the cheap moment to fix it, but say that it was there before.

First decide how often the line runs: per item of a list, per call, only on an error, or only at start-up. Per item matters most.

| Look for | Use instead |
|---|---|
| `new StringBuilder()` for text built and returned at once | `StringBuilders.Rent()` and `ToStringAndReturn` |
| An `await` between `Rent` and `ToStringAndReturn`, or an early return that skips the second | Fetch first, then build. This is a bug, not a style point |
| `string.Join` over `Select`, a string per line, then joined | Append to the one builder, or `ListText.Build` |
| `sb.Append(x.ToString(...))`, or `sb.Append($"...")` without a culture | `sb.Append(x)`, or `sb.Append(CultureInfo.InvariantCulture, $"...")` |
| An interpolated string nested inside another one | Append in steps |
| LINQ (`Where`, `Select`, `Any`, `Concat`, `Intersect`, `ToList`) | A loop |
| `foreach` over a list typed as `IReadOnlyList<T>` or `IEnumerable<T>` (the enumerator is boxed) | Type it as `List<T>`, or use an index |
| A lambda that captures a local or `this` on a repeated path | A `static` lambda, with the state passed in |
| `Split`, `Substring`, `ToLower`, `ToUpper`, `Replace` to inspect text | Spans, `StringComparison`, `ToolArguments.EnumerateWords`, `SearchValues` |
| An array, dictionary or set built on each call with fixed content | `static readonly`, `FrozenDictionary`, `FrozenSet` |
| A list or dictionary filled with a known number of items | Pass the capacity |
| Boxing: a struct passed as `object` or through a non-generic interface | A generic method or an overload |
| Logging or regex built at run time | Source-generated logging and regex |

Do not ask for a change that only saves a few bytes on an error path or at start-up, or that makes the code much harder to read for
one small allocation next to a request to Discord.

A claim about savings needs a measurement. A new path that runs per item or on every call gets a budget in `AllocationTests` (or a
note saying why not). Never raise an existing budget to get a change through.

## Report

Say what you read and which checks you ran. Then list findings, most serious first, each with:

- file and line,
- what is wrong and the input or state that shows it,
- the fix,
- whether the change introduced it or moved it.

Keep the allocation findings under their own heading, and include the heading with "none" when there are none. If nothing needs to
change, say so; do not invent findings.

End with two or three sentences that can go into the pull request description under "Review".
