using TripSplit.Infrastructure.Auth;

namespace TripSplit.Infrastructure.Trips;

public enum TripStatus
{
    ACTIVE,
    CLOSED
}

public enum TripRole
{
    OWNER,
    MEMBER
}

public enum TripMemberStatus
{
    ACTIVE,
    LEFT
}

public enum TripInviteStatus
{
    ACTIVE,
    REVOKED,
    EXPIRED
}

public sealed class TripEntity
{
    public long Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public string Currency { get; set; } = string.Empty;
    public TripStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public List<TripMemberEntity> Members { get; set; } = [];
}

public sealed class TripMemberEntity
{
    public long TripId { get; set; }
    public long UserId { get; set; }
    public TripRole Role { get; set; }
    public TripMemberStatus Status { get; set; }
    public DateTimeOffset JoinedAt { get; set; }
    public TripEntity? Trip { get; set; }
    public UserEntity? User { get; set; }
}

public sealed class TripInviteEntity
{
    public long Id { get; set; }
    public long TripId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public TripInviteStatus Status { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public TripEntity? Trip { get; set; }
}
