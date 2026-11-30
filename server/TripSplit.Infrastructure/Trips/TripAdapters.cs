using TripSplit.Domain.Trips;

namespace TripSplit.Infrastructure.Trips;

public sealed class UnavailableInviteTokenGenerator : IInviteTokenGenerator
{
    public string Generate() => throw new InvalidOperationException("Invite token generator is not configured");
}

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

public sealed class PendingTripMutationAccess : ITripMutationAccess
{
    public Task<TripMutationAccess> CheckAsync(long tripId, long userId, CancellationToken cancellationToken) =>
        Task.FromResult(TripMutationAccess.Allowed);
}
