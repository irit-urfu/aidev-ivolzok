namespace TripSplit.Domain.Expenses;

public sealed record TransferFeedItem(long Id, long TripId, long SenderId, long ReceiverId, DateOnly Date, long AmountCents, string Status, int Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public interface ITransferFeedReader
{
    Task<IReadOnlyList<TransferFeedItem>> ListAsync(long tripId, CancellationToken cancellationToken);

    Task<IReadOnlyList<TransferFeedItem>> ListPageAsync(
        long tripId,
        DateOnly? beforeDate,
        long? beforeId,
        bool inclusiveBoundary,
        int limit,
        CancellationToken cancellationToken) =>
        ListAsync(tripId, cancellationToken);
}
