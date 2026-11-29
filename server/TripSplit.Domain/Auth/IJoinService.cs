namespace TripSplit.Domain.Auth;

public interface IJoinService
{
    Task<long> JoinAsync(long userId, string inviteToken, CancellationToken cancellationToken);
}
