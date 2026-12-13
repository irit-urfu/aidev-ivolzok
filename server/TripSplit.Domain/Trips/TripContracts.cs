namespace TripSplit.Domain.Trips;

public sealed record TripOperationDates(DateOnly? FirstDate, DateOnly? LastDate);

public sealed record TripSettlement(bool HasNonZeroDebts, bool HasPendingTransfers)
{
    public static TripSettlement Settled { get; } = new(false, false);
}

public interface ITripOperations
{
    Task<TripOperationDates> GetOperationDatesAsync(long tripId, CancellationToken cancellationToken);
}

public interface ITripSettlement
{
    Task<TripSettlement> GetSettlementAsync(long tripId, long? userId, CancellationToken cancellationToken);
}

public enum TripMutationAccess
{
    Allowed,
    NotFound,
    Forbidden,
    Closed
}

public interface ITripMutationAccess
{
    Task<TripMutationAccess> CheckAsync(long tripId, long userId, CancellationToken cancellationToken);
}

public interface IInviteTokenGenerator
{
    string Generate();
}
