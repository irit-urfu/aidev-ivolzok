using TripSplit.Domain.Trips;

namespace TripSplit.Infrastructure.Trips;

public sealed class EmptyTripOperations : ITripOperations
{
    public Task<TripOperationDates> GetOperationDatesAsync(long tripId, CancellationToken cancellationToken) =>
        Task.FromResult(new TripOperationDates(null, null));
}

public sealed class SettledTripSettlement : ITripSettlement
{
    public Task<TripSettlement> GetSettlementAsync(long tripId, long? userId, CancellationToken cancellationToken) =>
        Task.FromResult(TripSettlement.Settled);
}
