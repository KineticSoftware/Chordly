because otherwise results look empty or `search_messages` finds nothing. Discord refuses the server-wide `search_messages` altogether (403, code 50001); the error says so |// Generates docs/PERMISSIONS.md. Integers are computed here from Discord's documented bit positions (checked against NetCord's
// Permissions enum). The C# test PermissionDocTests keeps the implemented tools in sync.
//
// The tool list is read from the app itself, so the code stays the source of truth:
//   dotnet run --project src/Chordly -- --print-tool-permissions > tools.json
//   dotnet scripts/gen-permissions.cs tools.json docs/PERMISSIONS.md
using System.Text;
using System.Text.Json.Nodes;

var bits = new Dictionary<string, int>(StringComparer.Ordinal)
{
    ["Create Invite"] = 0, ["Kick Members"] = 1, ["Ban Members"] = 2, ["Administrator"] = 3, ["Manage Channels"] = 4, ["Manage Server"] = 5,
    ["Add Reactions"] = 6, ["View Audit Log"] = 7, ["Video"] = 9, ["View Channels"] = 10, ["Send Messages"] = 11, ["Manage Messages"] = 13,
    ["Read Message History"] = 16, ["Use External Emojis"] = 18, ["Connect"] = 20, ["Speak"] = 21, ["Mute Members"] = 22, ["Deafen Members"] = 23,
    ["Move Members"] = 24, ["Change Nickname"] = 26, ["Manage Nicknames"] = 27, ["Manage Roles"] = 28, ["Manage Webhooks"] = 29,
    ["Manage Expressions"] = 30, ["Request To Speak"] = 32, ["Manage Events"] = 33, ["Manage Threads"] = 34, ["Create Public Threads"] = 35,
    ["Send Messages in Threads"] = 38, ["Embed Links"] = 14, ["Attach Files"] = 15, ["Mention Everyone"] = 17, ["View Server Insights"] = 19,
    ["Use External Stickers"] = 37, ["Create Private Threads"] = 36, ["Set Voice Channel Status"] = 48, ["Create Polls"] = 49, ["Pin Messages"] = 51,
    ["Bypass Slowmode"] = 52, ["Send TTS Messages"] = 12, ["Priority Speaker"] = 8, ["Use Slash Commands"] = 31, ["Moderate Members"] = 40,
    ["Create Expressions"] = 43, ["Create Events"] = 44,
};

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: dotnet scripts/gen-permissions.cs tools.json docs/PERMISSIONS.md");
    return 1;
}

// tool -> (group, needs, optional, note), in the order the app lists them.
var tools = new List<(string Tool, string Group, string[] Needs, string[] Optional, string Note)>();
foreach (var row in JsonNode.Parse(File.ReadAllText(args[0]))!.AsArray())
{
    string[] Labels(string key) => [.. row![key]!.AsArray().Select(x => x!.GetValue<string>())];
    tools.Add((row!["tool"]!.GetValue<string>(), row["group"]!.GetValue<string>(), Labels("required"), Labels("optional"), row["note"]!.GetValue<string>().Replace("|", "\\|", StringComparison.Ordinal)));
}

foreach (var (tool, _, needs, optional, _) in tools)
{
    foreach (var label in needs.Concat(optional))
    {
        if (!bits.ContainsKey(label))
        {
            throw new InvalidOperationException($"{tool}: unknown permission '{label}'");
        }
    }

    if (needs.Concat(optional).Contains("Administrator"))
    {
        throw new InvalidOperationException($"{tool}: a tool must never need Administrator");
    }
}

ulong ToInt(IEnumerable<string> labels) => labels.Aggregate(0UL, (v, l) => v | (1UL << bits[l]));
List<string> Uniq(IEnumerable<string> labels) => [.. labels.Distinct().OrderBy(l => bits[l])];
string Cell(IReadOnlyCollection<string> labels) => labels.Count > 0 ? string.Join(", ", labels) : "-";

var groups = tools.GroupBy(t => t.Group, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Select(t => t.Tool).ToList(), StringComparer.Ordinal);
var groupNames = groups.Keys.Order(StringComparer.Ordinal).ToList();

List<string> Union(IEnumerable<string> names, bool withOptional)
{
    var wanted = names.ToHashSet(StringComparer.Ordinal);
    return Uniq(tools.Where(t => wanted.Contains(t.Group)).SelectMany(t => withOptional ? t.Needs.Concat(t.Optional) : t.Needs));
}

var lines = new List<string>();
void W(string text = "") => lines.AddRange(text.Split('\n'));

W("""
# Permissions, scopes and intents

The bot must **never run as Administrator**. Administrator switches off every permission check, so a bug or a prompt-injected tool call could do anything in the server. This page lists the exact permissions each tool needs, so you can grant only what the tool groups you use require.

Source of truth: each tool carries a `[RequiresDiscordPermissions]` attribute in code. A unit test fails if a tool lacks it, or if a row below disagrees with the code for an implemented tool. The `--print-invite` command builds the link for you.

## 1. OAuth2 scopes

| Scope | Needed | Why |
|---|---|---|
| `bot` | **Yes** | Adds the bot user to a server |
| `applications.commands` | Optional for `/botname` | Not needed: a server added with `scope=bot` alone still shows the global `/botname` command (tested live). `--commands` on `--print-invite` adds the scope anyway, for people who prefer to grant it explicitly |
| Any user-install scope | No | Guild install only |

## 2. Quick start: print the invite link

```powershell
# every tool group, required permissions only
dotnet run --project src/Chordly -- --print-invite
# only some groups, plus the permissions that are needed just for some uses
dotnet run --project src/Chordly -- --print-invite --groups Messages,Channels --include-optional
```
""");
W($"\nThe command reads the application ID from `CHORDLY_DISCORD_TOKEN` (or `--application-id`), makes no network call, and adds `--guild <id>` if you pass it. Group names: {string.Join(", ", groupNames)}.");
W("""

## 3. Permission sets by tool group

Required = needed for the group's tools to work. With optional = also the permissions needed only for some uses (for example deleting other people's messages). Permissions are the labels shown in the Developer Portal.

| Group | Tools | Required | Required integer | Also optional | Integer with optional |
|---|---|---|---|---|---|
""");
foreach (var g in groupNames)
{
    var (r, ro) = (Union([g], false), Union([g], true));
    var extra = ro.Where(x => !r.Contains(x)).ToList();
    W($"| {g} | {groups[g].Count} | {Cell(r)} | `{ToInt(r)}` | {Cell(extra)} | `{ToInt(ro)}` |");
}

string[] readOnly = ["View Channels", "Read Message History"];
var (ra, rao) = (Union(groupNames, false), Union(groupNames, true));
W($"""

### Ready-made sets

| Set | Permissions | Integer |
|---|---|---|
| Read-only (read tools only) | {Cell(readOnly)} | `{ToInt(readOnly)}` |
| All {tools.Count} tools, required only | {Cell(ra)} | `{ToInt(ra)}` |
| All {tools.Count} tools, with optional | {Cell(rao)} | `{ToInt(rao)}` |
| Administrator (do not use) | Administrator | `{ToInt(["Administrator"])}` |

Link shape: `https://discord.com/oauth2/authorize?client_id=<application id>&scope=bot&permissions=<integer>` (`scope=bot%20applications.commands` with `--commands`).

## 4. Per-tool matrix

`-` means no server permission is needed beyond the bot being in the server. Every row was exercised against a real server with the bot holding exactly the listed permissions (see FINDINGS F-018 onwards).

| Tool | Needs | Also needs when | Status | Notes |
|---|---|---|---|---|
""");
foreach (var g in groupNames)
{
    foreach (var tool in groups[g])
    {
        var (_, _, needs, optional, note) = tools.First(t => t.Tool == tool);
        W($"| `{tool}` | {Cell(needs)} | {Cell(optional)} | implemented | {note} |");
    }
}

W("""

## 5. Gateway intents

The server never connects to the gateway, so intents only change what Discord's REST API returns.

| Intent | Needed | Effect |
|---|---|---|
| Server Members | To list all members, and a thread's members | **Verified:** with it off, listing members returns 403 (code 50001) while searching by name prefix still works. `get_members` with `query` uses search; with neither `userId` nor `query` (a page, or `roleId`) it lists. `get_channel` lists a thread's members, which is refused the same way. The live test checks each of these with the intent switched off |
| Message Content | Needed to read other people's messages | **Verified:** with it off, REST returns empty `content` and no embeds or attachments for other people's messages (the bot's own messages stay readable). The message tools then append a notice saying so, because otherwise results look empty or `search_messages` finds nothing |
| Presence | No | No tool uses presence |

## 6. What permission bits do not cover

- **Role hierarchy.** Moderation and role tools only work on members and roles below the bot's highest role. The bot's role must sit above the roles it manages, and nothing can act on the server owner.
- **Channel permission overwrites.** A channel can deny the bot View Channels, Send Messages and others even when the server-wide role allows them. Error 50013 can come from an overwrite.
- **The bot can only grant what it has.** Tools that set permission overwrites or create roles cannot hand out permissions the bot lacks.
- **Two-factor authentication.** If the server requires 2FA for moderation, Discord may refuse some moderation actions until the bot owner has it; not yet verified.
- **Rate limits** apply regardless of permissions.

## 7. Changing the permissions of a bot that is already in a server

Either open Server Settings, Roles, and edit the role named after the bot, or open a new authorize link with the permissions you want and authorise it again for the same server. Check the bot's role afterwards: nothing should require Administrator.

## 8. When a permission is missing

Discord answers 403 with code 50013. The tool error then names the permissions that tool needs, for example: `This tool needs: View Channels, Manage Channels`, and reminds you about overwrites and role order.

## 9. Verification status

The matrix follows Discord's documented requirements. The tools of milestones M2 to M4 were run live against a bot **without Administrator** (see FINDINGS F-004 onwards); the merged M5 tools are checked again the same way. Notes from those runs:

- A server's `@everyone` role can already grant a permission (for example Change Nickname), so a tool may work even though the bot's own role lacks it (F-007).
- Deleting the bot's own messages needs no Manage Messages; deleting someone else's does, and a channel overwrite can take it away in one channel (F-008, F-013).
- A channel overwrite denying View Channels makes every tool fail with `Missing Access (50001)`, and channels the bot cannot view are left out of the channel lists (F-013, F-014).
- Direct messages can fail with 50278 when the recipient has switched off DMs from members of the shared server (F-009).
- A role manager cannot grant bits it does not hold, and a bot cannot edit its own role (F-012).

- Discord answers some missing-permission cases with `Missing Access (50001)` instead of `Missing Permissions (50013)`: assigning roles, editing or deleting events, and changing locked forum posts (F-019).
- Voice moderation ignores the role hierarchy, but Discord rejects the call first when the target is not in a voice channel (error 40032).
""");
await File.WriteAllTextAsync(args[1], string.Join('\n', lines) + "\n", new UTF8Encoding(false));
Console.WriteLine($"tools: {tools.Count} groups: {string.Join(", ", groupNames.Select(g => $"{g}={groups[g].Count}"))}");
Console.WriteLine($"all required: {ToInt(ra)} | all with optional: {ToInt(rao)}");
return 0;
