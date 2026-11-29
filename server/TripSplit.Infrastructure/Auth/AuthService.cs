using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TripSplit.Domain.Auth;

namespace TripSplit.Infrastructure.Auth;

public enum AuthFailure
{
    BadRequest,
    ValidationFailed,
    RateLimited
}

public sealed record RequestCodeResult(AuthFailure? Failure = null);
public sealed record VerifyCodeResult(AuthFailure? Failure, UserEntity? User, string? SessionToken, string? CsrfToken, long? PendingTripId);

public sealed class AuthService(
    AuthDbContext db,
    TimeProvider timeProvider,
    IConfiguration configuration,
    IEmailSender emailSender,
    IJoinService joinService)
{
    public async Task<RequestCodeResult> RequestCodeAsync(string? email, string? ipAddress, CancellationToken cancellationToken)
    {
        var normalizedEmail = AuthRules.NormalizeEmail(email);
        if (!AuthRules.IsValidEmail(normalizedEmail))
        {
            return new RequestCodeResult(AuthFailure.BadRequest);
        }

        var now = timeProvider.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(normalizedEmail, cancellationToken);
        await LockAsync($"ip:{ipAddress ?? "unknown"}", cancellationToken);

        var latestCode = await db.AuthCodes
            .Where(code => code.Email == normalizedEmail)
            .OrderByDescending(code => code.CreatedAt)
            .ThenByDescending(code => code.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (latestCode is not null && AuthRules.IsBlocked(latestCode.BlockedUntil, now))
        {
            return new RequestCodeResult(AuthFailure.RateLimited);
        }

        var emailLimit = await GetRateLimitAsync($"email:{normalizedEmail}", now, cancellationToken);
        if (!AuthRules.CanRequest(emailLimit.LastRequestAt, now))
        {
            return new RequestCodeResult(AuthFailure.RateLimited);
        }

        var ipLimit = await GetRateLimitAsync($"ip:{ipAddress ?? "unknown"}", now, cancellationToken);
        if (AuthRules.IpLimitReached(ipLimit.RequestCount, ipLimit.WindowStartedAt, now))
        {
            return new RequestCodeResult(AuthFailure.RateLimited);
        }

        if (now - emailLimit.WindowStartedAt >= TimeSpan.FromMinutes(15))
        {
            emailLimit.WindowStartedAt = now;
            emailLimit.RequestCount = 0;
        }

        if (now - ipLimit.WindowStartedAt >= TimeSpan.FromMinutes(15))
        {
            ipLimit.WindowStartedAt = now;
            ipLimit.RequestCount = 0;
        }

        var activeCodes = await db.AuthCodes
            .Where(code => code.Email == normalizedEmail && !code.IsRevoked)
            .ToListAsync(cancellationToken);
        foreach (var code in activeCodes)
        {
            code.IsRevoked = true;
        }

        var codeValue = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        db.AuthCodes.Add(new AuthCodeEntity
        {
            Email = normalizedEmail,
            CodeHash = TokenHasher.HashCode(normalizedEmail, codeValue, HashKey),
            ExpiresAt = now.AddMinutes(10),
            CreatedAt = now
        });
        emailLimit.RequestCount++;
        emailLimit.LastRequestAt = now;
        ipLimit.RequestCount++;
        ipLimit.LastRequestAt = now;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await emailSender.SendCodeAsync(normalizedEmail, codeValue, cancellationToken);
        return new RequestCodeResult();
    }

    public async Task<VerifyCodeResult> VerifyCodeAsync(
        string? email,
        string? code,
        string? inviteToken,
        CancellationToken cancellationToken)
    {
        var normalizedEmail = AuthRules.NormalizeEmail(email);
        if (!AuthRules.IsValidEmail(normalizedEmail) || !AuthRules.IsValidCode(code))
        {
            return new VerifyCodeResult(AuthFailure.BadRequest, null, null, null, null);
        }

        var now = timeProvider.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(normalizedEmail, cancellationToken);
        var authCode = await db.AuthCodes
            .Where(candidate => candidate.Email == normalizedEmail)
            .OrderByDescending(candidate => candidate.CreatedAt)
            .ThenByDescending(candidate => candidate.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (authCode is not null && AuthRules.IsBlocked(authCode.BlockedUntil, now))
        {
            return new VerifyCodeResult(AuthFailure.RateLimited, null, null, null, null);
        }

        var expectedHash = TokenHasher.HashCode(normalizedEmail, code!, HashKey);
        var isMatch = authCode is not null && !authCode.IsRevoked && !AuthRules.IsExpired(authCode.ExpiresAt, now)
            && CryptographicOperations.FixedTimeEquals(
                Convert.FromBase64String(authCode.CodeHash),
                Convert.FromBase64String(expectedHash));
        if (!isMatch)
        {
            if (authCode is null)
            {
                return new VerifyCodeResult(AuthFailure.ValidationFailed, null, null, null, null);
            }

            authCode.AttemptsCount++;
            if (authCode.AttemptsCount >= 5)
            {
                authCode.IsRevoked = true;
                authCode.BlockedUntil = AuthRules.BlockUntil(now);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return new VerifyCodeResult(AuthFailure.RateLimited, null, null, null, null);
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new VerifyCodeResult(AuthFailure.ValidationFailed, null, null, null, null);
        }

        authCode!.AttemptsCount = 0;
        authCode.IsRevoked = true;
        var user = await db.Users.SingleOrDefaultAsync(candidate => candidate.Email == normalizedEmail, cancellationToken);
        if (user is null)
        {
            user = new UserEntity
            {
                Email = normalizedEmail,
                DisplayName = "Участник",
                CreatedAt = now,
                UpdatedAt = now
            };
            db.Users.Add(user);
            await db.SaveChangesAsync(cancellationToken);
            user.DisplayName = $"Участник {user.Id}";
        }

        var sessionToken = CreateToken();
        var csrfToken = CreateToken();
        db.Sessions.Add(new SessionEntity
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = TokenHasher.HashToken(sessionToken),
            ExpiresAt = now.AddDays(30),
            CreatedAt = now
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        long? pendingTripId = null;
        if (!string.IsNullOrEmpty(inviteToken))
        {
            pendingTripId = await joinService.JoinAsync(user.Id, inviteToken, cancellationToken);
        }

        return new VerifyCodeResult(null, user, sessionToken, csrfToken, pendingTripId);
    }

    public async Task LogoutAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var session = await db.Sessions.SingleAsync(candidate => candidate.Id == sessionId, cancellationToken);
        db.Sessions.Remove(session);
        await db.SaveChangesAsync(cancellationToken);
    }

    private string HashKey => configuration["Auth:HashKey"]
        ?? throw new InvalidOperationException("Auth:HashKey is not configured");

    private async Task<AuthRateLimitEntity> GetRateLimitAsync(string key, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var hash = TokenHasher.HashToken(key);
        var limit = await db.AuthRateLimits.SingleOrDefaultAsync(candidate => candidate.KeyHash == hash, cancellationToken);
        if (limit is not null)
        {
            return limit;
        }

        limit = new AuthRateLimitEntity
        {
            KeyHash = hash,
            WindowStartedAt = now,
            LastRequestAt = now.AddMinutes(-15)
        };
        db.AuthRateLimits.Add(limit);
        return limit;
    }

    private async Task LockAsync(string key, CancellationToken cancellationToken)
    {
        if (db.Database.IsRelational())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtext({key}))", cancellationToken);
        }
    }

    private static string CreateToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

public sealed class UnavailableEmailSender : IEmailSender
{
    public Task SendCodeAsync(string email, string code, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Email adapter is not configured");
}

public sealed class UnavailableJoinService : IJoinService
{
    public Task<long> JoinAsync(long userId, string inviteToken, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Join adapter is not configured");
}
