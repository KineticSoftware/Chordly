namespace Chordly.Tests.Support;

/// <summary>The tools the server offers. Tests that need the list, or its size, read it here so adding a tool means one edit.</summary>
internal static class ExpectedTools
{
    /// <summary>Every tool name, in ordinal order.</summary>
    public static readonly string[] Names = [.. new[]
    {
        // Server
        "get_server", "edit_server", "review_join_request", "prune_members", "save_template", "delete_template", "remove_integration",
        "get_audit_log", "get_automod_rules", "save_automod_rule", "delete_automod_rule",
        // Messages
        "send_message", "edit_message", "delete_message", "read_messages", "search_messages", "add_reaction", "remove_reaction",
        "get_reactions", "pin_message", "publish_message", "get_poll_voters", "end_poll",
        // Channels, threads and stages
        "list_channels", "get_channel", "save_channel", "delete_channel", "reorder_channels", "set_channel_permissions", "remove_channel_permissions",
        "create_thread", "list_threads", "add_thread_member", "remove_thread_member", "follow_announcement_channel", "set_stage_instance", "end_stage_instance",
        // Members
        "get_members", "edit_member", "kick_member", "ban_member", "unban_member", "get_bans", "edit_voice_state",
        // Identity and monetization
        "get_bot_identity", "edit_bot_identity", "leave_server", "get_monetization", "consume_entitlement",
        // Webhooks
        "get_webhooks", "save_webhook", "delete_webhook", "send_webhook_message",
        // Roles
        "list_roles", "save_role", "delete_role", "reorder_roles", "get_permissions",
        // Scheduled events
        "get_events", "save_event", "delete_event", "save_event_exception", "delete_event_exception",
        // Invites
        "create_invite", "get_invites", "edit_invite_targets", "delete_invite",
        // Emojis and stickers
        "get_expressions", "save_expression", "delete_expression",
    }.Order(StringComparer.Ordinal)];

    public static int Count => Names.Length;
}
