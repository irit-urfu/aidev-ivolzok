using TripSplit.Domain.Expenses;

namespace TripSplit.Infrastructure.Expenses;

public sealed class EmptyTransferFeedReader : ITransferFeedReader
{
    public Task<IReadOnlyList<TransferFeedItem>> ListAsync(long tripId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<TransferFeedItem>>([]);
}
