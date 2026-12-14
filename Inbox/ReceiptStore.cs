using System.Collections.Concurrent;

namespace WebhookInbox.Inbox;

public sealed record Receipt(string DeliveryId, string EventType, string PayloadHash,
    DateTimeOffset ReceivedAt, DateTimeOffset? ReviewedAt);
public sealed record RecordResult(Receipt Receipt, bool Duplicate);
public sealed record InboxCounts(int Received, int Reviewed, int Overdue);

public interface IReceiptStore
{
    Task<RecordResult?> RecordAsync(Receipt receipt, CancellationToken ct);
    Task<IReadOnlyList<Receipt>> ListAsync(bool? reviewed, int take, CancellationToken ct);
    Task<bool> ReviewAsync(string id, DateTimeOffset at, CancellationToken ct);
    Task<InboxCounts> CountAsync(DateTimeOffset since, DateTimeOffset overdueBefore, CancellationToken ct);
}

public sealed class MemoryReceiptStore : IReceiptStore
{
    private readonly ConcurrentDictionary<string, Receipt> _receipts = new(StringComparer.Ordinal);

    public Task<RecordResult?> RecordAsync(Receipt receipt, CancellationToken ct)
    {
        var saved = _receipts.GetOrAdd(receipt.DeliveryId, receipt);
        return Task.FromResult<RecordResult?>(new RecordResult(saved, !ReferenceEquals(saved, receipt)));
    }

    public Task<IReadOnlyList<Receipt>> ListAsync(bool? reviewed, int take, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Receipt>>(_receipts.Values
            .Where(receipt => reviewed is null || receipt.ReviewedAt.HasValue == reviewed)
            .OrderByDescending(receipt => receipt.ReceivedAt).ThenBy(receipt => receipt.DeliveryId, StringComparer.Ordinal)
            .Take(take).ToArray());

    public Task<bool> ReviewAsync(string id, DateTimeOffset at, CancellationToken ct)
    {
        if (!_receipts.TryGetValue(id, out var receipt)) return Task.FromResult(false);
        _receipts.TryUpdate(id, receipt with { ReviewedAt = receipt.ReviewedAt ?? at }, receipt);
        return Task.FromResult(true);
    }

    public Task<InboxCounts> CountAsync(DateTimeOffset since, DateTimeOffset overdueBefore, CancellationToken ct)
    {
        var receipts = _receipts.Values;
        return Task.FromResult(new InboxCounts(
            receipts.Count(receipt => receipt.ReceivedAt >= since),
            receipts.Count(receipt => receipt.ReviewedAt >= since),
            receipts.Count(receipt => receipt.ReviewedAt is null && receipt.ReceivedAt < overdueBefore)));
    }
}
