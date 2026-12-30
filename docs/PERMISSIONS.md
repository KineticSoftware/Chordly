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

The command reads the application ID from `CHORDLY_DISCORD_TOKEN` (or `--application-id`), makes no network call, and adds `--guild <id>` if you pass it. Group names: Channels, Emojis, Events, Identity, Invites, Members, Messages, Monetization, Roles, Server, Webhooks.

## 3. Permission sets by tool group

Required = needed for the group's tools to work. With optional = also the permissions needed only for some uses (for example deleting other people's messages). Permissions are the labels shown in the Developer Portal.

| Group | Tools | Required | Required integer | Also optional | Integer with optional |
|---|---|---|---|---|---|
| Channels | 14 | Manage Channels, View Channels, Connect, Mute Members, Move Members, Manage Roles, Manage Webhooks | `827327504` | Send Messages, Read Message History, Manage Threads, Create Public Threads, Create Private Threads, Send Messages in Threads, Set Voice Channel Status | `281870941096976` |
| Emojis | 3 | Manage Expressions, Create Expressions | `8797166764032` | - | `8797166764032` |
| Events | 5 | Create Events | `17592186044416` | Manage Channels, View Channels, Connect, Mute Members, Move Members, Manage Events | `17600798000144` |
| Identity | 3 | Change Nickname | `67108864` | - | `67108864` |
| Invites | 4 | Create Invite, Manage Channels, View Channels | `1041` | Manage Server, View Audit Log | `1201` |
| Members | 7 | Kick Members, Ban Members, View Channels | `1030` | Manage Server, Mute Members, Deafen Members, Move Members, Change Nickname, Manage Nicknames, Manage Roles, Moderate Members | `1100010751014` |
| Messages | 12 | Add Reactions, View Channels, Send Messages, Read Message History, Pin Messages | `2251799813753920` | Manage Messages, Embed Links, Use External Emojis, Send Messages in Threads, Create Polls | `2815024645368896` |
| Monetization | 2 | - | `0` | - | `0` |
| Roles | 5 | Manage Roles | `268435456` | - | `268435456` |
| Server | 11 | Kick Members, Manage Server, View Audit Log | `162` | Manage Roles, Moderate Members | `1099780063394` |
| Webhooks | 4 | View Channels, Manage Webhooks | `536871936` | - | `536871936` |

### Ready-made sets

| Set | Permissions | Integer |
|---|---|---|
| Read-only (read tools only) | View Channels, Read Message History | `66560` |
| All 70 tools, required only | Create Invite, Kick Members, Ban Members, Manage Channels, Manage Server, Add Reactions, View Audit Log, View Channels, Send Messages, Read Message History, Connect, Mute Members, Move Members, Change Nickname, Manage Roles, Manage Webhooks, Manage Expressions, Create Expressions, Create Events, Pin Messages | `2278190060997879` |
| All 70 tools, with optional | Create Invite, Kick Members, Ban Members, Manage Channels, Manage Server, Add Reactions, View Audit Log, View Channels, Send Messages, Manage Messages, Embed Links, Read Message History, Use External Emojis, Connect, Mute Members, Deafen Members, Move Members, Change Nickname, Manage Nicknames, Manage Roles, Manage Webhooks, Manage Expressions, Manage Events, Manage Threads, Create Public Threads, Create Private Threads, Send Messages in Threads, Moderate Members, Create Expressions, Create Events, Set Voice Channel Status, Create Polls, Pin Messages | `3124118372576503` |
| Administrator (do not use) | Administrator | `8` |

Link shape: `https://discord.com/oauth2/authorize?client_id=<application id>&scope=bot&permissions=<integer>` (`scope=bot%20applications.commands` with `--commands`).

## 4. Per-tool matrix

`-` means no server permission is needed beyond the bot being in the server. Every row was exercised against a real server with the bot holding exactly the listed permissions (see FINDINGS F-018 onwards).

| Tool | Needs | Also needs when | Status | Notes |
|---|---|---|---|---|
| `add_thread_member` | View Channels | Send Messages in Threads | implemented | Adding another member needs the bot to be able to send messages in the thread |
| `create_thread` | View Channels | Send Messages, Create Public Threads, Create Private Threads | implemented | Create Public Threads for a thread in a text or announcement channel, Create Private Threads for a private one, Send Messages for a forum post (Create Public Threads is not needed there) |
| `delete_channel` | Manage Channels, View Channels | Manage Threads | implemented | Deleting a thread or forum post needs Manage Threads instead of Manage Channels |
| `end_stage_instance` | Manage Channels, View Channels, Connect, Mute Members, Move Members | - | implemented |  |
| `follow_announcement_channel` | View Channels, Manage Webhooks | - | implemented | Manage Webhooks is needed in the channel that receives the posts |
| `get_channel` | View Channels | - | implemented |  |
| `list_channels` | - | - | implemented |  |
| `list_threads` | View Channels | Read Message History, Manage Threads | implemented | Read Message History for archived threads; Manage Threads for private archived threads |
| `remove_channel_permissions` | View Channels, Manage Roles | - | implemented |  |
| `remove_thread_member` | View Channels | Manage Threads | implemented | Removing another member needs Manage Threads, or having started the thread if it is private |
| `reorder_channels` | Manage Channels | - | implemented |  |
| `save_channel` | Manage Channels | View Channels, Connect, Manage Threads, Send Messages in Threads, Set Voice Channel Status | implemented | Editing a thread or forum post needs Manage Threads (or having started it) instead of Manage Channels, and Send Messages in Threads; setting voiceStatus needs Set Voice Channel Status and Connect, and also Manage Channels unless the bot is in the channel |
| `set_channel_permissions` | View Channels, Manage Roles | - | implemented | The bot can only allow or deny permissions it holds itself |
| `set_stage_instance` | Manage Channels, View Channels, Connect, Mute Members, Move Members | - | implemented |  |
| `delete_expression` | Manage Expressions | - | implemented | Application emojis need no permission |
| `get_expressions` | - | - | implemented | No permission; every member can see the server's emojis and stickers |
| `save_expression` | Create Expressions | Manage Expressions | implemented | Manage Expressions is needed to edit expressions made by someone else; application emojis need no permission |
| `delete_event` | Create Events | Manage Channels, View Channels, Connect, Mute Members, Move Members, Manage Events | implemented | Create Events covers events the bot created itself, Manage Events the others. An event in a voice channel also needs View Channels and Connect there; one in a stage channel needs Manage Channels, Mute Members and Move Members there |
| `delete_event_exception` | Create Events | Manage Channels, View Channels, Connect, Mute Members, Move Members, Manage Events | implemented | Create Events covers events the bot created itself, Manage Events the others. An event in a voice channel also needs View Channels and Connect there; one in a stage channel needs Manage Channels, Mute Members and Move Members there |
| `get_events` | - | - | implemented |  |
| `save_event` | Create Events | Manage Channels, View Channels, Connect, Mute Members, Move Members, Manage Events | implemented | Create Events covers events the bot created itself, Manage Events the others. An event in a voice channel also needs View Channels and Connect there; one in a stage channel needs Manage Channels, Mute Members and Move Members there |
| `save_event_exception` | Create Events | Manage Channels, View Channels, Connect, Mute Members, Move Members, Manage Events | implemented | Create Events covers events the bot created itself, Manage Events the others. An event in a voice channel also needs View Channels and Connect there; one in a stage channel needs Manage Channels, Mute Members and Move Members there |
| `edit_bot_identity` | Change Nickname | - | implemented | Change Nickname is needed to set the nickname; changing only the bio needs no permission |
| `get_bot_identity` | - | - | implemented |  |
| `leave_server` | - | - | implemented |  |
| `create_invite` | Create Invite, View Channels | - | implemented |  |
| `delete_invite` | Manage Channels, View Channels | Manage Server | implemented | Manage Channels is enough for invites of channels the bot can manage, except one that only some people may use, unless the bot made it or is one of them; Manage Server covers every invite |
| `edit_invite_targets` | - | Manage Server | implemented | An invite the bot made itself needs no permission; any other needs Manage Server |
| `get_invites` | - | Manage Channels, Manage Server, View Audit Log, View Channels | implemented | Listing needs Manage Server or View Audit Log for the whole server's invites, or View Channels and Manage Channels with a channelId. Looking up one inviteCode needs no permission and works for any public invite, but not for one that only some people may use, unless the bot made it or is one of them |
| `ban_member` | Ban Members | Manage Server | implemented | Role hierarchy applies; banning several users at once also needs Manage Server |
| `edit_member` | - | Mute Members, Deafen Members, Move Members, Change Nickname, Manage Nicknames, Manage Roles, Moderate Members | implemented | Only the fields given need their permission: nickname needs Manage Nicknames (Change Nickname for the bot itself), role changes Manage Roles, timeoutMinutes Moderate Members, voiceChannelId Move Members, mute Mute Members, deafen Deafen Members, bypassVerification Manage Server or Manage Roles. Role hierarchy applies |
| `edit_voice_state` | View Channels | Mute Members | implemented | Changing somebody else, or letting the bot itself speak, needs Mute Members; the bot can always move itself to the audience |
| `get_bans` | Ban Members | - | implemented | View Audit Log is enough in place of Ban Members |
| `get_members` | - | View Channels | implemented | Listing a page of members, or the members of a role (`roleId`), also needs the Server Members intent switched on for the bot in the Developer Portal |
| `kick_member` | Kick Members | - | implemented | Role hierarchy applies; cannot act on the server owner |
| `unban_member` | Ban Members | - | implemented |  |
| `add_reaction` | Add Reactions, View Channels, Read Message History | Use External Emojis | implemented | Add Reactions is needed only for an emoji that is not on the message yet; Use External Emojis for a custom emoji from another server |
| `delete_message` | View Channels | Manage Messages | implemented | Manage Messages is needed to delete messages written by other people and for bulk delete. A webhook message is deleted with the webhook's own token and needs no permission |
| `edit_message` | View Channels | Manage Messages | implemented | Discord only lets the bot edit messages it sent itself; on others it can only hide or show link previews, with Manage Messages. A webhook message is edited with the webhook's own token and needs no permission |
| `end_poll` | View Channels, Read Message History | - | implemented | Discord only lets the bot end polls it posted itself |
| `get_poll_voters` | View Channels, Read Message History | - | implemented |  |
| `get_reactions` | View Channels, Read Message History | - | implemented |  |
| `pin_message` | View Channels, Read Message History, Pin Messages | - | implemented |  |
| `publish_message` | View Channels, Send Messages, Read Message History | Manage Messages | implemented | Manage Messages is needed to publish other people's messages |
| `read_messages` | View Channels, Read Message History | - | implemented | A direct message needs no permission |
| `remove_reaction` | View Channels, Read Message History | Manage Messages | implemented | Manage Messages is needed to remove other people's reactions (scopes user, emoji and all) |
| `search_messages` | View Channels, Read Message History | - | implemented |  |
| `send_message` | View Channels, Send Messages | Embed Links, Send Messages in Threads, Create Polls | implemented | Send Messages in Threads is needed to post inside a thread; Embed Links for an embed; Create Polls for a poll. A direct message needs no permission, but the user must share a server with the bot and allow DMs |
| `consume_entitlement` | - | - | implemented | Uses the bot application, not a server: no server permission |
| `get_monetization` | - | - | implemented | Uses the bot application, not a server: no server permission. The application needs monetization enabled |
| `delete_role` | Manage Roles | - | implemented | The bot's top role must be above the role it manages |
| `get_permissions` | - | - | implemented |  |
| `list_roles` | - | - | implemented |  |
| `reorder_roles` | Manage Roles | - | implemented | The bot's top role must be above the role it manages |
| `save_role` | Manage Roles | - | implemented | The bot's top role must be above the role it manages |
| `delete_automod_rule` | Manage Server | - | implemented |  |
| `delete_template` | Manage Server | - | implemented |  |
| `edit_server` | Manage Server | Manage Roles | implemented | Manage Roles is also needed to change the onboarding settings. Discord refuses publicUpdatesChannelId to a bot that has Manage Server but not Administrator |
| `get_audit_log` | View Audit Log | - | implemented |  |
| `get_automod_rules` | Manage Server | - | implemented |  |
| `get_server` | - | Kick Members, Manage Server, Manage Roles | implemented | Only for some include values: vanity_url, widget, templates and integrations need Manage Server, onboarding needs Manage Server and Manage Roles, prune_estimate needs Kick Members and Manage Server (Administrator on a server with PRUNE_REQUIRES_ADMIN), welcome_screen needs Manage Server unless the server is a Community server, join_requests needs Manage Server, and templates also need the bot to view every channel. A section the bot may not read is reported in place; the rest is still shown |
| `prune_members` | Kick Members, Manage Server | - | implemented | A server with the PRUNE_REQUIRES_ADMIN feature asks for Administrator instead |
| `remove_integration` | Manage Server | - | implemented |  |
| `review_join_request` | Manage Server | - | implemented | Not verified live: Discord does not say which permission it checks |
| `save_automod_rule` | Manage Server | Moderate Members | implemented | Moderate Members is needed for a rule that times members out (timeoutSeconds) |
| `save_template` | Manage Server | - | implemented | Creating and syncing also need the bot to view every channel of the server |
| `delete_webhook` | Manage Webhooks | - | implemented |  |
| `get_webhooks` | Manage Webhooks | - | implemented |  |
| `save_webhook` | View Channels, Manage Webhooks | - | implemented |  |
| `send_webhook_message` | - | - | implemented | Uses the webhook's own token; no bot permission |

## 5. Gateway intents

The server never connects to the gateway, so intents only change what Discord's REST API returns.

| Intent | Needed | Effect |
|---|---|---|
| Server Members | To list all members, and a thread's members | **Verified:** with it off, listing members returns 403 (code 50001) while searching by name prefix still works. `get_members` with `query` uses search; with neither `userId` nor `query` (a page, or `roleId`) it lists. `get_channel` lists a thread's members, which is refused the same way. The live test checks each of these with the intent switched off |
| Message Content | Needed to read other people's messages | **Verified:** with it off, REST returns empty `content` and no embeds or attachments for other people's messages (the bot's own messages stay readable). The message tools then append a notice saying so, because otherwise results look empty or `search_messages` finds nothing. Discord refuses the server-wide `search_messages` altogether (403, code 50001); the error says so |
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
