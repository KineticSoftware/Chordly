# Tool surface (M5)

See also [API-COVERAGE.md](API-COVERAGE.md), which maps every operation in Discord's own API spec the same way. This page is the design: the rules the tools follow, the full list, and a map from every NetCord REST method to the tool that covers it or the reason it is left out. `CoverageTests` fails when NetCord gains a REST method that this page does not mention, so coverage cannot silently go stale.

## Rules

1. **Read, write and destructive never share a tool.** MCP clients decide whether to ask the user from a tool's annotations (`readOnlyHint`, `destructiveHint`). A tool that does both would make the client ask before every read, or never ask before a delete. Destructive here means it removes or overwrites something that cannot be put back: delete, kick, ban, prune, edit of message text.
2. **Merge by safety class and permission set.** `get`, `list` and `find` become one read tool with filters. `create` and `edit` become one `save_*` tool (id absent creates, id present edits) when the fields are the same. Operations that need different permissions stay apart unless the extra permission is only needed for an optional field.
3. **Delete tools stay per domain**, so each has its own permission row, hint, audit reason and tool group.
4. **One tool per Discord resource, not per Discord endpoint.** A thread is a channel, a DM is a channel, so `edit_message` takes either; Discord's one member-PATCH covers nickname, roles, voice move, mute, deafen and timeout, so `edit_member` does too.
5. **Destructive tools rely on client approval through annotations** (decision 2026-12-16). Elicitation confirmation stays an off-by-default option (R-019).
6. **REST only** (decision 2026-12-16). Nothing here needs the gateway. MCP resources and subscriptions for incoming messages are parked (decision 2026-12-17): last phase, or until a clear case is made. They would need a gateway connection and a cache.
7. IDs are strings, every guild-scoped tool takes an optional `guildId`, every write takes an optional audit-log `reason`, ranges are enforced (unchanged from M1 to M4).

## The tools (70)

Class: R read-only, W write, D destructive. Permissions are in [PERMISSIONS.md](PERMISSIONS.md), generated from the `[RequiresDiscordPermissions]` attributes.

### Messages (group `Messages`)

| Tool | Class | Notes |
|---|---|---|
| `send_message` | W | `channelId` or `userId` (opens the DM); `replyToMessageId`; optional embed and poll; `stickerIds` (up to 3), `suppressEmbeds`, `silent` |
| `edit_message` | D | `channelId` or `userId`; or `webhookUrl` + `messageId` (+ `threadId`) for a webhook message. Changes `content`, `embed` and `suppressEmbeds` |
| `delete_message` | D | one `messageId` or up to 100 `messageIds` (bulk); `webhookUrl` (+ `threadId`) for a webhook message |
| `read_messages` | R | newest N, `around`, one `messageId` (with attachments), `repliesToMessageId`, `pinned`; `channelId` or `userId`; `threadId` finds a webhook's message that sits in a thread. A forwarded message shows the forwarded text and files under a label, without their original author (F-046). Embeds show title, author, link, text, fields and footer, cut to 300 characters (author, footer, field names and values to 100), 5 fields and 3 embeds except with `messageId`, which also gives the image and thumbnail links; reactions show each emoji and its count (F-047). A poll shows its question, its end and the votes for each answer after the answer's ID (F-064) |
| `search_messages` | R | channel scan (matches message text, forwarded text and the question and answers of polls included, but not embed text), or the server-wide search API when no channel is given; the server-wide search takes Discord's filters (author, `authorType`, `mentions`, `mentionsRoleId`, `repliedToUserId`, `repliedToMessageId`, `has`, links, embeds, files, `pinned`, `minId`/`maxId`, sorting, `offset`); Discord leaves reactions out of its hits |
| `add_reaction` | W | Unicode or custom emoji |
| `remove_reaction` | D | own, one user's, all of one emoji, or all |
| `get_reactions` | R | who reacted with an emoji; `type` super lists the super reactions |
| `pin_message` | W | `pinned` true or false |
| `publish_message` | W | crosspost from an announcement channel |
| `get_poll_voters` | R | |
| `end_poll` | W | |

### Channels, threads, stage (group `Channels`)

| Tool | Class | Notes |
|---|---|---|
| `list_channels` | R | sidebar order when unfiltered; filters `type`, `parentId`, `nameContains` |
| `get_channel` | R | any channel or thread; includes overwrites, forum tags and defaults (reaction emoji, thread slowmode, tag required), the tags on a forum post, video quality, thread members, stage instance |
| `save_channel` | W | `type` on create (text, announcement, voice, stage, forum, media, category); edit covers move, archive, lock, rename and a voice channel's status line (`voiceStatus`); forum settings `defaultReactionEmoji`, `defaultThreadSlowmode`, `defaultAutoArchiveDuration`, `defaultTagSetting`, `requireTag`, `availableTags` (a tag with an id changes it, one without is added, `delete` removes; tags left out are kept); `videoQualityMode`; a thread's `autoArchiveDuration` and `invitable` |
| `delete_channel` | D | channels, categories, threads |
| `reorder_channels` | W | bulk positions and parents |
| `set_channel_permissions` | W | role or member overwrite; self-lockout guard kept |
| `remove_channel_permissions` | D | |
| `create_thread` | W | from a message, standalone, or a forum post with its first message |
| `list_threads` | R | `status` active (server or one channel), archived (public), private; `search`, `tagIds` (with `tagSetting` all or any), `sortBy` with `sortOrder`, `minId`, `maxId` and `offset` search the posts of a forum or media channel; forum posts are threads of a forum. The joined-private listing is left out (F-030) |
| `add_thread_member` | W | no `userId` = the bot joins |
| `remove_thread_member` | D | no `userId` = the bot leaves |
| `follow_announcement_channel` | W | |
| `set_stage_instance` | W | create or edit the live stage |
| `end_stage_instance` | D | |

### Members and moderation (group `Members`)

| Tool | Class | Notes |
|---|---|---|
| `get_members` | R | one id, a name prefix, the holders of a role (`roleId`), or a page; optional voice state; falls back to the global user. Discord has no "members of a role" call, so `roleId` scans the member list in ID order and keeps those with the role. The scan covers at most 20,000 members per call (the members route allows 10 requests of 1,000 per 10 seconds, so about 20 seconds) and says where to continue; the documented `GET /guilds/{id}/roles/member-counts` answers a role nobody has at once and ends a scan from the start when every holder is found. Discord allows only a few reads of it in a couple of minutes (F-045), so it is read only for a scan from the start and never waited for: without it the scan runs on and no total is shown; `limit` and `after` page through the holders |
| `edit_member` | W | nickname, `addRoleIds`, `removeRoleIds`, `timeoutMinutes` (0 clears), `voiceChannelId` (empty disconnects), mute, deafen, `bypassVerification`. Only the fields given need their permission |
| `kick_member` | D | |
| `ban_member` | D | one or many users (bulk ban API) |
| `unban_member` | W | |
| `get_bans` | R | list, or one user |
| `edit_voice_state` | W | stage suppress and un-suppress, for a member or the bot. NetCord has no request-to-speak timestamp, so that part is left out |

### Roles (group `Roles`)

|---|---|---|
|---|---|
| `list_roles` | R | |
| `save_role` | W | name, `color` with `secondaryColor` and `tertiaryColor` (gradients), `icon` or `iconUrl`, `unicodeEmoji` (an empty `icon` or `unicodeEmoji` removes it), hoist, mentionable, permissions |
| `delete_role` | D | |
| `reorder_roles` | W | |
| `get_permissions` | R | |

### Server (group `Server`)

| Tool | Class | Notes |
|---|---|---|
| `get_server` | R | `include`: preview, vanity_url, widget, welcome_screen, new_member_welcome, onboarding, join_requests, integrations, voice_regions, templates, prune_estimate (`pruneDays`, `pruneRoleIds`) |
| `review_join_request` | W | approve or reject a request to join a screened server; the waiting ones come from `get_server` (`join_requests`) |
| `edit_server` | W | name, description, verification, notices, AFK, system channels; nested `widget`, `welcomeScreen`, `onboarding`, `incidentActions` (pause invites or DMs during a raid); pictures `icon`, `splash`, `banner`, `discoverySplash`, `homeHeader` (base64, data URI or https address; empty removes); `systemChannelFlags` |
| `prune_members` | D | `dryRun` defaults to true |
| `save_template` | W | create, edit or sync a server template |
| `delete_template` | D | |
| `remove_integration` | D | |
| `get_audit_log` | R | filters user, action type, `targetId` (checked in the newest 1000 entries), before, limit |
| `get_automod_rules` | R | list, or one rule |
| `save_automod_rule` | W | |
| `delete_automod_rule` | D | |

### Smaller domains

| Tool | Group | Class | Notes |
|---|---|---|---|
| `create_invite` | Invites | W | `targetUserIds` restricts it to some users; `roleIds` are given to whoever joins |
| `get_invites` | Invites | R | by code (`withTargetUsers` shows who it is restricted to, `eventId` shows the event it points to), by channel, or the whole server |
| `edit_invite_targets` | Invites | W | add, remove or replace the users an invite is restricted to |
| `delete_invite` | Invites | D | |
| `get_webhooks` | Webhooks | R | URLs masked |
| `save_webhook` | Webhooks | W | create or edit (name, channel, `avatar`); the full URL is shown once, on create |
| `delete_webhook` | Webhooks | D | |
| `send_webhook_message` | Webhooks | W | optional embed and poll, `username` and `avatarUrl` for one message, `suppressEmbeds`, `silent`, `threadId` or `threadName` with `appliedTagIds` (a forum post); edit and delete of its messages are `edit_message` and `delete_message` with `webhookUrl` |
| `get_expressions` | Emojis | R | `kind` emoji, sticker or sound; server, application, or the standard sticker packs and default sounds |
| `save_expression` | Emojis | W | same SSRF-guarded download for images and for a sound's MP3 or OGG audio (`volume`, `emoji`) |
| `delete_expression` | Emojis | D | |
| `get_events` | Events | R | list, one event (with `exceptionIds`: counts per changed occurrence), or its interested users (with `exceptionId`: one occurrence) |
| `save_event` | Events | W | `repeats` makes an event repeat (daily, weekdays, weekly, every_other_week, monthly or yearly) or stops it (`none`); `image` is the cover picture |
| `delete_event` | Events | D | |
| `save_event_exception` | Events | W | change or cancel one occurrence of a repeating event |
| `delete_event_exception` | Events | D | undo that change |
| `get_bot_identity` | Identity | R | plus the servers the bot is in and the application |
| `edit_bot_identity` | Identity | W | nickname, bio, and the bot's `avatar` and `banner` in one server |
| `leave_server` | Identity | D | |
| `get_monetization` | Monetization | R | SKUs, entitlements, subscriptions |
| `consume_entitlement` | Monetization | W | |

The surface is 70 tools covering about 35 more REST areas than the first version (85 separate tools).

## NetCord REST coverage

Every public `RestClient` method, in NetCord 1.0.0-beta.32. `CoverageTests` reads this table. A method is either **covered** by a tool, or **left out** with one of these reasons:

- **no-bot**: only works with a user's OAuth2 token, or only for the account that owns the server or application, so a bot token cannot use it.
- **interaction**: needs an interaction token or a live gateway session. Only the opt-in `/botname` command uses these, internally.
- **portal**: manages the application in the developer portal, not a server. Not something an agent should do with a bot token.
- **no-value**: works, but nothing useful for an MCP client.

### Covered

| Area | NetCord methods | Tool |
|---|---|---|
| Messages | `SendMessageAsync` | `send_message`, `send_webhook_message` |
| | `ModifyMessageAsync` | `edit_message` |
| | `DeleteMessageAsync`, `DeleteMessagesAsync` | `delete_message` |
| | `GetMessagesAsync`, `GetMessagesAroundAsync`, `GetMessageAsync`, `GetChannelPinsAsync` | `read_messages`, `search_messages` |
| | `SearchGuildMessagesAsync` | `search_messages` |
| | `AddMessageReactionAsync` | `add_reaction` |
| | `DeleteCurrentUserMessageReactionAsync`, `DeleteUserMessageReactionAsync`, `DeleteAllMessageReactionsAsync`, `DeleteAllMessageReactionsForEmojiAsync` | `remove_reaction` |
| | `GetMessageReactionsAsync` | `get_reactions` |
| | `PinMessageAsync`, `UnpinMessageAsync` | `pin_message` |
| | `CrosspostMessageAsync` | `publish_message` |
| | `GetMessagePollAnswerVotersAsync` | `get_poll_voters` |
| | `EndMessagePollAsync` | `end_poll` |
| | `GetDMChannelAsync` | `send_message`, `edit_message`, `delete_message`, `read_messages` (with `userId`) |
| Channels | `GetGuildChannelsAsync`, `GetChannelAsync` | `list_channels`, `get_channel` |
| | `CreateGuildChannelAsync`, `ModifyGuildChannelAsync`, `SetVoiceGuildChannelStatusAsync` | `save_channel` |
| | `DeleteChannelAsync` | `delete_channel` |
| | `ModifyGuildChannelPositionsAsync` | `reorder_channels` |
| | `ModifyGuildChannelPermissionsAsync` | `set_channel_permissions` |
| | `DeleteGuildChannelPermissionAsync` | `remove_channel_permissions` |
| | `FollowAnnouncementGuildChannelAsync` | `follow_announcement_channel` |
| Threads | `CreateGuildThreadAsync`, `CreateForumGuildThreadAsync` | `create_thread` |
| | `GetActiveGuildThreadsAsync`, `GetPublicArchivedGuildThreadsAsync`, `GetPrivateArchivedGuildThreadsAsync` | `list_threads` |
| | `GetGuildThreadUserAsync`, `GetGuildThreadUsersAsync` | `get_channel` |
| | `AddGuildThreadUserAsync`, `JoinGuildThreadAsync` | `add_thread_member` |
| | `DeleteGuildThreadUserAsync`, `LeaveGuildThreadAsync` | `remove_thread_member` |
| Stage | `CreateStageInstanceAsync`, `ModifyStageInstanceAsync` | `set_stage_instance` |
| | `GetStageInstanceAsync` | `get_channel` |
| | `DeleteStageInstanceAsync` | `end_stage_instance` |
| Members | `GetGuildUserAsync`, `GetGuildUsersAsync`, `FindGuildUserAsync`, `GetUserAsync` | `get_members` |
| | `ModifyGuildUserAsync`, `AddGuildUserRoleAsync`, `RemoveGuildUserRoleAsync` | `edit_member` |
| | `KickGuildUserAsync` | `kick_member` |
| | `BanGuildUserAsync`, `BanGuildUsersAsync` | `ban_member` |
| | `UnbanGuildUserAsync` | `unban_member` |
| | `GetGuildBanAsync`, `GetGuildBansAsync` | `get_bans` |
| | `GuildPruneAsync` | `prune_members` |
| | `GetGuildPruneCountAsync` | `get_server` (`prune_estimate`) |
| Voice | `GetGuildUserVoiceStateAsync`, `GetCurrentGuildUserVoiceStateAsync` | `get_members` |
| | `ModifyGuildUserVoiceStateAsync`, `ModifyCurrentGuildUserVoiceStateAsync` | `edit_voice_state` |
| | `GetVoiceRegionsAsync`, `GetGuildVoiceRegionsAsync` | `get_server` (`voice_regions`) |
| Roles | `GetGuildRolesAsync`, `GetGuildRoleAsync` | `list_roles` |
| | `CreateGuildRoleAsync`, `ModifyGuildRoleAsync` | `save_role` |
| | `DeleteGuildRoleAsync` | `delete_role` |
| | `ModifyGuildRolePositionsAsync` | `reorder_roles` |
| Server | `GetGuildAsync`, `GetGuildPreviewAsync`, `GetGuildVanityInviteAsync`, `GetGuildWidgetAsync`, `GetGuildWidgetSettingsAsync`, `GetGuildWelcomeScreenAsync`, `GetGuildOnboardingAsync`, `GetGuildIntegrationsAsync` | `get_server` |
| | `ModifyGuildAsync`, `ModifyGuildWidgetSettingsAsync`, `ModifyGuildWelcomeScreenAsync`, `ModifyGuildOnboardingAsync` | `edit_server` |
| | `DeleteGuildIntegrationAsync` | `remove_integration` |
| | `GetGuildAuditLogAsync` | `get_audit_log` |
| Templates | `GetGuildTemplateAsync`, `GetGuildTemplatesAsync` | `get_server` (`templates`) |
| | `CreateGuildTemplateAsync`, `ModifyGuildTemplateAsync`, `SyncGuildTemplateAsync` | `save_template` |
| | `DeleteGuildTemplateAsync` | `delete_template` |
| Auto moderation | `GetAutoModerationRuleAsync`, `GetAutoModerationRulesAsync` | `get_automod_rules` |
| | `CreateAutoModerationRuleAsync`, `ModifyAutoModerationRuleAsync` | `save_automod_rule` |
| | `DeleteAutoModerationRuleAsync` | `delete_automod_rule` |
| Invites | `CreateGuildChannelInviteAsync` | `create_invite` |
| | `GetInviteAsync`, `GetGuildInvitesAsync`, `GetGuildChannelInvitesAsync` | `get_invites` |
| | `GetInviteTargetUsersAsync`, `GetInviteTargetUsersJobStatusAsync` | `get_invites` (`withTargetUsers`) |
| | `UpdateInviteTargetUsersAsync` | `edit_invite_targets` (`replaceUserIds`), and `create_invite` (`targetUserIds`) |
| | `DeleteInviteAsync` | `delete_invite` |
| Webhooks | `GetChannelWebhooksAsync`, `GetGuildWebhooksAsync`, `GetWebhookAsync` | `get_webhooks` |
| | `CreateWebhookAsync`, `ModifyWebhookAsync` | `save_webhook` |
| | `DeleteWebhookAsync` | `delete_webhook` |
| | `ExecuteWebhookAsync` | `send_webhook_message` |
| | `GetWebhookMessageAsync` | `read_messages` (with `webhookUrl`) |
| | `ModifyWebhookMessageAsync` | `edit_message` (with `webhookUrl`) |
| | `DeleteWebhookMessageAsync` | `delete_message` (with `webhookUrl`) |
| Emoji and stickers | `GetGuildEmojisAsync`, `GetGuildEmojiAsync`, `GetApplicationEmojisAsync`, `GetApplicationEmojiAsync`, `GetGuildStickersAsync`, `GetGuildStickerAsync`, `GetStickerAsync`, `GetStickerPacksAsync` | `get_expressions` |
| | `CreateGuildEmojiAsync`, `ModifyGuildEmojiAsync`, `CreateApplicationEmojiAsync`, `ModifyApplicationEmojiAsync`, `CreateGuildStickerAsync`, `ModifyGuildStickerAsync` | `save_expression` |
| | `DeleteGuildEmojiAsync`, `DeleteApplicationEmojiAsync`, `DeleteGuildStickerAsync` | `delete_expression` |
| Soundboard (no NetCord methods) | raw requests: `/guilds/{id}/soundboard-sounds`, `/soundboard-default-sounds` | `get_expressions`, `save_expression`, `delete_expression` (`kind sound`) |
| Scheduled events | `GetGuildScheduledEventsAsync`, `GetGuildScheduledEventAsync`, `GetGuildScheduledEventUsersAsync` | `get_events` |
| | `CreateGuildScheduledEventAsync`, `ModifyGuildScheduledEventAsync` | `save_event` |
| | `DeleteGuildScheduledEventAsync` | `delete_event` |
| The bot itself | `GetCurrentUserAsync`, `GetCurrentUserGuildsAsync`, `GetCurrentBotApplicationInformationAsync` | `get_bot_identity` |
| | `ModifyCurrentGuildUserAsync` | `edit_bot_identity` |
| | `LeaveGuildAsync` | `leave_server` |
| Monetization | `GetSkusAsync`, `GetEntitlementsAsync`, `GetEntitlementAsync`, `GetSkuSubscriptionsAsync`, `GetSkuSubscriptionAsync` | `get_monetization` |
| | `ConsumeEntitlementAsync` | `consume_entitlement` |

### Left out

| NetCord methods | Reason | Why |
|---|---|---|
| `CreateGuildAsync`, `DeleteGuildAsync`, `CreateGuildFromGuildTemplateAsync`, `ModifyGuildMfaLevelAsync` | no-bot | Bots can only create servers while in fewer than 10, and delete or change MFA only as the owner. Creating or deleting whole servers is too far from "manage this server" |
| `AddGuildUserAsync` | no-bot | Needs the user's OAuth2 access token |
| `CreateGroupDMChannelAsync`, `ModifyGroupDMChannelAsync`, `GroupDMChannelAddUserAsync`, `GroupDMChannelDeleteUserAsync` | no-bot | Group DMs need user OAuth2 tokens |
| `GetCurrentUserConnectionsAsync`, `GetCurrentUserApplicationRoleConnectionAsync`, `UpdateCurrentUserApplicationRoleConnectionAsync`, `GetCurrentAuthorizationInformationAsync` | no-bot | Bearer-token endpoints |
| `ModifyCurrentUserAsync` | portal | Changes the bot's global username and avatar. Avatar and banner come from operator-configured files only (R-054); the per-server nickname and bio are `edit_bot_identity` |
| `ModifyCurrentApplicationAsync`, `GetApplicationRoleConnectionMetadataRecordsAsync`, `UpdateApplicationRoleConnectionMetadataRecordsAsync`, `CreateGoogleCloudPlatformStorageBucketsAsync` | portal | Application settings, not server administration |
| `GetGatewayAsync`, `GetGatewayBotAsync` | portal | Gateway discovery; the server is REST-only |
| `BulkOverwriteGlobalApplicationCommandsAsync`, `BulkOverwriteGuildApplicationCommandsAsync`, `CreateGlobalApplicationCommandAsync`, `CreateGuildApplicationCommandAsync`, `DeleteGlobalApplicationCommandAsync`, `DeleteGuildApplicationCommandAsync`, `GetApplicationCommandGuildPermissionsAsync`, `GetApplicationCommandsGuildPermissionsAsync`, `GetGlobalApplicationCommandAsync`, `GetGlobalApplicationCommandsAsync`, `GetGuildApplicationCommandAsync`, `GetGuildApplicationCommandsAsync`, `ModifyGlobalApplicationCommandAsync`, `ModifyGuildApplicationCommandAsync`, `OverwriteApplicationCommandGuildPermissionsAsync` | interaction | A command is useless without a process that answers it. `/botname` registers its own |
| `SendInteractionResponseAsync`, `GetInteractionResponseAsync`, `ModifyInteractionResponseAsync`, `DeleteInteractionResponseAsync`, `SendInteractionFollowupMessageAsync`, `GetInteractionFollowupMessageAsync`, `ModifyInteractionFollowupMessageAsync`, `DeleteInteractionFollowupMessageAsync` | interaction | Need an interaction token from the gateway |
| `GetWebhookWithTokenAsync`, `ModifyWebhookWithTokenAsync`, `DeleteWebhookWithTokenAsync` | no-value | The bot reaches a webhook by its ID, so the token routes add nothing (found by the route check, R-095) |
| `TriggerTypingAsync`, `EnterTypingScopeAsync` | no-value | A typing indicator lasts ten seconds and the agent answers in one call |
| `CreateTestEntitlementAsync`, `DeleteTestEntitlementAsync` | portal | Developer testing of paid apps |
| `GetJoinedPrivateArchivedGuildThreadsAsync` | no-value | NetCord sends it to the same route as the private-archived call, not Discord's `users/@me` route (F-030); `list_threads` `status=private` lists the same threads |
| `GetStickerPackAsync` | no-value | NetCord's `StickerPack` has no ID (F-031), so a pack cannot be asked for by ID; `get_expressions` (`scope=standard`) lists every pack with its stickers through `GetStickerPacksAsync` |
| `GetCurrentUserGuildUserAsync` | no-bot | Needs the `guilds.members.read` OAuth2 scope; the bot's own nickname comes from `GetGuildUserAsync` in `get_bot_identity` |
| `GetCurrentApplicationAsync`, `GetApplicationAsync` | no-value | The same application data `GetCurrentBotApplicationInformationAsync` already gives (`get_bot_identity` `include=application`), and a public lookup of other applications |
| `SearchGuildUsersAsync` | no-value | Calls an undocumented Discord endpoint (NetCord files it under `RestClient.Undocumented`); `get_members` `query` covers name search with the documented one |
| `SendRequestAsync` | no-value | The raw request escape hatch, not a Discord API. A tool for it would let the model call any endpoint, which defeats the per-tool permissions and annotations |

## TODO

- MCP resources and subscriptions for incoming messages (parked, decision 2026-12-17: last phase, or until a clear case is made; needs the gateway and a cache; the server is REST-only, R-029).
- Embeds with attachments, file uploads and message components in `send_message` (URL downloads need the same guard as the emoji tool).
- Invite target users (see above).
