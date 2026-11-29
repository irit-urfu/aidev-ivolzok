namespace TripSplit.Infrastructure.Auth;

public sealed class UserEntity
{
    public long Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class SessionEntity
{
    public Guid Id { get; set; }
    public long UserId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public UserEntity? User { get; set; }
}

public sealed class AuthCodeEntity
{
    public long Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string CodeHash { get; set; } = string.Empty;
    public int AttemptsCount { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public bool IsRevoked { get; set; }
    public DateTimeOffset? BlockedUntil { get; set; }
}

public sealed class AuthRateLimitEntity
{
    public string KeyHash { get; set; } = string.Empty;
    public DateTimeOffset WindowStartedAt { get; set; }
    public int RequestCount { get; set; }
    public DateTimeOffset LastRequestAt { get; set; }
}
