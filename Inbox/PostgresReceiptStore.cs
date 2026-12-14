using Npgsql;
using NpgsqlTypes;

namespace WebhookInbox.Inbox;

public sealed class PostgresReceiptStore(NpgsqlDataSource source) : IReceiptStore
{
    public async Task<RecordResult?> RecordAsync(Receipt receipt, CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var insert = connection.CreateCommand();
        insert.CommandText = """
            INSERT INTO webhook_receipts (delivery_id, event_type, payload_hash, received_at)
            VALUES ($1, $2, $3, $4)
            ON CONFLICT (delivery_id) DO NOTHING
            """;
        insert.Parameters.AddWithValue(receipt.DeliveryId);
        insert.Parameters.AddWithValue(receipt.EventType);
        insert.Parameters.AddWithValue(receipt.PayloadHash);
        insert.Parameters.AddWithValue(receipt.ReceivedAt);
        if (await insert.ExecuteNonQueryAsync(ct) == 1) return new(receipt, false);

        await using var select = connection.CreateCommand();
        select.CommandText = """
            SELECT delivery_id, event_type, payload_hash, received_at, reviewed_at
            FROM webhook_receipts WHERE delivery_id = $1
            """;
        select.Parameters.AddWithValue(receipt.DeliveryId);
        await using var reader = await select.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        return new(Read(reader), true);
    }

    public async Task<IReadOnlyList<Receipt>> ListAsync(bool? reviewed, int take, CancellationToken ct)
    {
        await using var command = source.CreateCommand("""
            SELECT delivery_id, event_type, payload_hash, received_at, reviewed_at
            FROM webhook_receipts
            WHERE $1 IS NULL OR (reviewed_at IS NOT NULL) = $1
            ORDER BY received_at DESC, delivery_id
            LIMIT $2
            """);
        command.Parameters.AddWithValue(NpgsqlDbType.Boolean, (object?)reviewed ?? DBNull.Value);
        command.Parameters.AddWithValue(take);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var result = new List<Receipt>();
        while (await reader.ReadAsync(ct)) result.Add(Read(reader));
        return result;
    }

    public async Task<bool> ReviewAsync(string id, DateTimeOffset at, CancellationToken ct)
    {
        await using var command = source.CreateCommand("""
            UPDATE webhook_receipts SET reviewed_at = COALESCE(reviewed_at, $2)
            WHERE delivery_id = $1
            """);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(at);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<InboxCounts> CountAsync(DateTimeOffset since, DateTimeOffset overdueBefore, CancellationToken ct)
    {
        await using var command = source.CreateCommand("""
            SELECT count(*) FILTER (WHERE received_at >= $1),
                   count(*) FILTER (WHERE reviewed_at >= $1),
                   count(*) FILTER (WHERE reviewed_at IS NULL AND received_at < $2)
            FROM webhook_receipts
            """);
        command.Parameters.AddWithValue(since);
        command.Parameters.AddWithValue(overdueBefore);
        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return new(checked((int)reader.GetInt64(0)), checked((int)reader.GetInt64(1)), checked((int)reader.GetInt64(2)));
    }

    private static Receipt Read(NpgsqlDataReader reader) => new(reader.GetString(0), reader.GetString(1),
        reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3),
        reader.IsDBNull(4) ? null : reader.GetFieldValue<DateTimeOffset>(4));
}
