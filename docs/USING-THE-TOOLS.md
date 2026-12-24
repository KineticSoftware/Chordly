# Using the tools

This page covers how to narrow, confirm and watch the tools. The full list of tools is in [TOOLS.md](TOOLS.md). You can also see it in a browser at `/tools` (see [HTTP-SERVER.md](HTTP-SERVER.md)).

## Offering fewer tools

70 tools is a lot for a small model's context. Two settings cut the list.

- `CHORDLY_TOOL_GROUPS=Messages,Channels` offers only those groups. The names are as in [PERMISSIONS.md](PERMISSIONS.md).
- `CHORDLY_READONLY=true` offers only the tools that change nothing.

A hidden tool is not listed, and a call to it by name is refused.

Both can be passed as options too: `--tool-groups Messages,Channels` and `--readonly`.

## Previewing changes

`CHORDLY_PREVIEW=true` (or `--preview`) lets you see what a call would do without doing it. Every tool is still offered. It runs its checks and reads from Discord, then stops at the first request that would change something. The result shows:

- the method and route, with webhook tokens hidden
- the audit log reason, when there is one
- the body, with secrets hidden, embedded files described by their length, and anything past 4,000 characters cut

The result is marked as an error, so an agent does not take it for done. A tool that makes several changes shows only the first. You are not asked to confirm a destructive tool, because it changes nothing. An emoji in a body may show as `\uXXXX` escapes.

Two requests are still sent, because nobody else sees them. One opens a direct message, which reading or describing a message by user ID needs. The other is the private reply to `/botname`. The changes the server makes at start-up (the configured identity, stored names and registering `/botname`) are not made, and the log says so.

The bot's own status is not held back. It still shows as online, and its status text follows the calls, including ones that were only previewed.

This differs from `CHORDLY_READONLY`, which hides the tools that write.

## Confirming destructive tools

By default a destructive tool (delete, ban, kick, prune and the like) relies on your MCP client's own approval prompt. The tool annotations drive that prompt.

`CHORDLY_CONFIRM_DESTRUCTIVE=true` adds a second check made by the server. Before a destructive tool runs, the server asks you through MCP elicitation. It names the tool and its arguments, and it runs nothing unless you accept.

When the server cannot ask you, it refuses the call and says why. With this setting on, nothing is destroyed without a yes. The server cannot ask when:

- your client doesn't support elicitation
- you use `--transport http` and your client speaks an MCP protocol version older than 2026-07-28, which has no way to ask over stateless HTTP

If destructive tools are refused and you would rather rely on your client's own approval prompt, turn the setting off.

## Progress of long scans

A few tools scan a lot of data:

- the members of a role (`get_members` with `roleId`)
- the audit log filtered by `targetId`
- the history search or reply search in one channel

When your client sends a progress token with the call, these tools report how far they are as MCP progress notifications, at most four a second. A cancelled call stops the scan at once. Every call still ends at the time limit (`Discord:ToolCallTimeoutSeconds`).

## What the console shows

At start-up the server prints:

- its transport (with HTTP, also the address of the `/tools` page when it is enabled)
- how many tools it offers, and any group or read-only filter
- whether the bot is shown online
- which servers the bot is in, and which is the default

After that there is one line per tool call. It has the time, the tool, whether it only reads, writes or can destroy data, and the arguments. Long values are cut short. Webhook URLs and anything named like a token, secret or password are never printed. The line ends with how the call ended and how long it took.

```
11:59:27 INFO  get_members read query="cres" limit=5 -> ok 243 ms, 108 chars
11:59:27 WARN  get_channel read channelId="1" -> ERROR 274 ms: Discord API error 404: Unknown Channel ...
11:59:28 WARN  delete_channel DESTRUCTIVE channelId="1" -> ERROR 295 ms: ...
```

Requests the HTTP guard refuses (wrong token, wrong origin or host) are logged as warnings with the caller's address.

Details of each Discord request, and waits for Discord's rate limits, come from the Discord client. Set `Logging__LogLevel__NetCord=Debug` to see every request. `Logging__LogLevel__Chordly.Tools=Warning` shows only failures.

With stdio, all log lines go to stderr, because stdout carries the protocol.
