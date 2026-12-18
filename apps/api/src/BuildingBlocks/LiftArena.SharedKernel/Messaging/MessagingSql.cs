using System.Text.RegularExpressions;

namespace LiftArena.SharedKernel.Messaging;

/// <summary>
/// The raw SQL of the outbox and inbox. Table names can't be SQL parameters, so the module's schema is put into the
/// text; it comes from code (each module's schema constant), and is checked to be a plain identifier anyway. Every
/// value is still passed as a parameter.
/// </summary>
internal static partial class MessagingSql
{
    public static string ClaimOutbox(string schema) => $"""
        SELECT * FROM {Checked(schema)}.outbox_messages
        WHERE processed_at IS NULL AND failed_at IS NULL AND next_attempt_at <= @now
        ORDER BY occurred_at
        LIMIT @limit
        FOR UPDATE SKIP LOCKED
        """;

    public static string ClaimInbox(string schema) => $"""
        SELECT * FROM {Checked(schema)}.inbox_messages
        WHERE processed_at IS NULL AND failed_at IS NULL AND next_attempt_at <= @now
        ORDER BY received_at
        LIMIT @limit
        FOR UPDATE SKIP LOCKED
        """;

    public static string StoreInbox(string schema) => $"""
        INSERT INTO {Checked(schema)}.inbox_messages (id, source, external_key, type, payload, received_at, next_attempt_at, attempts)
        VALUES (@id, @source, @key, @type, @payload, @now, @now, 0)
        ON CONFLICT (source, external_key) DO NOTHING
        """;

    public static string DeleteProcessedOutbox(string schema) =>
        $"DELETE FROM {Checked(schema)}.outbox_messages WHERE processed_at < @before";

    public static string DeleteProcessedInbox(string schema) =>
        $"DELETE FROM {Checked(schema)}.inbox_messages WHERE processed_at < @before";

    public static string DeleteOldFailedOutbox(string schema) =>
        $"DELETE FROM {Checked(schema)}.outbox_messages WHERE failed_at < @before";

    public static string DeleteOldFailedInbox(string schema) =>
        $"DELETE FROM {Checked(schema)}.inbox_messages WHERE failed_at < @before";

    /// <summary>Gives failed (parked) messages a new set of attempts, e.g. after the bug that made them fail was fixed.</summary>
    public static string RetryFailedOutbox(string schema) =>
        $"UPDATE {Checked(schema)}.outbox_messages SET failed_at = NULL, attempts = 0, next_attempt_at = @now WHERE failed_at IS NOT NULL";

    public static string RetryFailedInbox(string schema) =>
        $"UPDATE {Checked(schema)}.inbox_messages SET failed_at = NULL, attempts = 0, next_attempt_at = @now WHERE failed_at IS NOT NULL";

    public static string CountFailedOutbox(string schema) =>
        $"SELECT count(*)::int AS \"Value\" FROM {Checked(schema)}.outbox_messages WHERE failed_at IS NOT NULL";

    public static string CountFailedInbox(string schema) =>
        $"SELECT count(*)::int AS \"Value\" FROM {Checked(schema)}.inbox_messages WHERE failed_at IS NOT NULL";

    public static string DeleteOldIdempotencyKeys(string schema) =>
        $"DELETE FROM {Checked(schema)}.idempotency_keys WHERE started_at < @before";

    private static string Checked(string schema) =>
        Identifier().IsMatch(schema) ? schema : throw new ArgumentException($"Not a plain schema name: '{schema}'.", nameof(schema));

    [GeneratedRegex("^[a-z][a-z0-9_]{0,62}$")]
    private static partial Regex Identifier();
}
