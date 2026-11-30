using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using TripSplit.Domain.Auth;
using TripSplit.Domain.Trips;
using TripSplit.Infrastructure.Auth;

namespace TripSplit.Infrastructure.Trips;

public enum TripFailure
{
    NotFound,
    Forbidden,
    ValidationFailed,
    Conflict,
    InviteInvalid
}

public sealed record TripResult(TripEntity? Trip, TripMemberEntity? Membership, TripFailure? Failure = null, string? Field = null);
public sealed record JoinResult(long TripId, bool AlreadyMember, TripFailure? Failure = null);
public sealed record InviteResult(string? Url, DateTimeOffset ExpiresAt, TripFailure? Failure = null);
public sealed record LeaveResult(TripFailure? Failure = null, long? NewOwnerId = null, string? Field = null);

public sealed class TripService(
    TripsDbContext db,
    TimeProvider timeProvider,
    ITripOperations operations,
    ITripSettlement settlement,
    IInviteTokenGenerator tokenGenerator) : ITripMutationAccess
{
    public async Task<IReadOnlyList<TripResult>> ListAsync(long userId, CancellationToken cancellationToken)
    {
        var memberships = await db.TripMembers.AsNoTracking()
            .Include(member => member.Trip)
            .Where(member => member.UserId == userId)
            .OrderByDescending(member => member.JoinedAt)
            .ThenByDescending(member => member.TripId)
            .ToListAsync(cancellationToken);
        return memberships.Select(member => new TripResult(member.Trip, member)).ToList();
    }

    public async Task<TripResult> GetAsync(long tripId, long userId, CancellationToken cancellationToken)
    {
        var trip = await db.Trips.AsNoTracking().Include(item => item.Members).ThenInclude(member => member.User)
            .SingleOrDefaultAsync(item => item.Id == tripId, cancellationToken);
        if (trip is null)
        {
            return new TripResult(null, null, TripFailure.NotFound);
        }

        var membership = trip.Members.SingleOrDefault(member => member.UserId == userId);
        return membership is null
            ? new TripResult(null, null, TripFailure.Forbidden)
            : new TripResult(trip, membership);
    }

    public async Task<TripResult> CreateAsync(
        long userId,
        string? title,
        string? startDate,
        string? endDate,
        string? currency,
        CancellationToken cancellationToken)
    {
        if (!TripRules.TryValidate(title, startDate, endDate, currency, out var normalizedTitle, out var start, out var end, out var field))
        {
            return new TripResult(null, null, TripFailure.ValidationFailed, field);
        }

        var now = timeProvider.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(userId, cancellationToken);
        var trip = new TripEntity
        {
            Title = normalizedTitle,
            StartDate = start,
            EndDate = end,
            Currency = currency!,
            Status = TripStatus.ACTIVE,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Trips.Add(trip);
        await db.SaveChangesAsync(cancellationToken);
        var owner = new TripMemberEntity
        {
            TripId = trip.Id,
            UserId = userId,
            Role = TripRole.OWNER,
            Status = TripMemberStatus.ACTIVE,
            JoinedAt = now
        };
        db.TripMembers.Add(owner);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        trip.Members = [owner];
        return new TripResult(trip, owner);
    }

    public async Task<TripResult> UpdateAsync(
        long tripId,
        long userId,
        string? title,
        string? startDate,
        string? endDate,
        CancellationToken cancellationToken)
    {
        if (!TripRules.TryValidate(title, startDate, endDate, null, out var normalizedTitle, out var start, out var end, out var field))
        {
            return new TripResult(null, null, TripFailure.ValidationFailed, field);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(tripId, cancellationToken);
        var trip = await db.Trips.Include(item => item.Members).ThenInclude(member => member.User)
            .SingleOrDefaultAsync(item => item.Id == tripId, cancellationToken);
        if (trip is null)
        {
            return new TripResult(null, null, TripFailure.NotFound);
        }

        var membership = trip.Members.SingleOrDefault(member => member.UserId == userId);
        if (membership?.Role != TripRole.OWNER || membership.Status != TripMemberStatus.ACTIVE)
        {
            return new TripResult(null, null, TripFailure.Forbidden);
        }

        if (trip.Status == TripStatus.CLOSED)
        {
            return new TripResult(null, null, TripFailure.Conflict);
        }

        var dates = await operations.GetOperationDatesAsync(tripId, cancellationToken);
        if (!TripRules.Covers(start, end, dates))
        {
            return new TripResult(null, null, TripFailure.ValidationFailed, "start_date");
        }

        trip.Title = normalizedTitle;
        trip.StartDate = start;
        trip.EndDate = end;
        trip.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new TripResult(trip, membership);
    }

    public async Task<InviteResult> RotateInviteAsync(long tripId, long userId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(tripId, cancellationToken);
        var trip = await db.Trips.Include(item => item.Members).SingleOrDefaultAsync(item => item.Id == tripId, cancellationToken);
        if (trip is null)
        {
            return new InviteResult(null, default, TripFailure.NotFound);
        }

        var membership = trip.Members.SingleOrDefault(member => member.UserId == userId);
        if (membership?.Role != TripRole.OWNER || membership.Status != TripMemberStatus.ACTIVE)
        {
            return new InviteResult(null, default, TripFailure.Forbidden);
        }

        if (trip.Status == TripStatus.CLOSED)
        {
            return new InviteResult(null, default, TripFailure.Conflict);
        }

        var activeInvites = await db.TripInvites
            .Where(invite => invite.TripId == tripId && invite.Status == TripInviteStatus.ACTIVE)
            .ToListAsync(cancellationToken);
        foreach (var invite in activeInvites)
        {
            invite.Status = TripInviteStatus.REVOKED;
        }

        var now = timeProvider.GetUtcNow();
        var token = tokenGenerator.Generate();
        var expiresAt = now.AddDays(30);
        db.TripInvites.Add(new TripInviteEntity
        {
            TripId = tripId,
            TokenHash = TokenHasher.HashToken(token),
            Status = TripInviteStatus.ACTIVE,
            ExpiresAt = expiresAt,
            CreatedAt = now
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new InviteResult($"/join/{token}", expiresAt);
    }

    public async Task<bool> IsInviteValidAsync(string token, CancellationToken cancellationToken) =>
        await FindValidInviteAsync(token, timeProvider.GetUtcNow(), cancellationToken) is not null;

    public async Task<JoinResult> JoinAsync(long userId, string token, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        var invite = await FindValidInviteAsync(token, now, cancellationToken);
        if (invite is null)
        {
            return new JoinResult(0, false, TripFailure.InviteInvalid);
        }

        await LockAsync(invite.TripId, cancellationToken);
        var existing = await db.TripMembers.SingleOrDefaultAsync(
            member => member.TripId == invite.TripId && member.UserId == userId, cancellationToken);
        if (existing?.Status == TripMemberStatus.ACTIVE)
        {
            return new JoinResult(invite.TripId, true);
        }

        if (existing is not null)
        {
            return new JoinResult(0, false, TripFailure.Conflict);
        }

        var activeCount = await db.TripMembers.CountAsync(
            member => member.TripId == invite.TripId && member.Status == TripMemberStatus.ACTIVE, cancellationToken);
        if (activeCount >= 50)
        {
            return new JoinResult(0, false, TripFailure.Conflict);
        }

        db.TripMembers.Add(new TripMemberEntity
        {
            TripId = invite.TripId,
            UserId = userId,
            Role = TripRole.MEMBER,
            Status = TripMemberStatus.ACTIVE,
            JoinedAt = now
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new JoinResult(invite.TripId, false);
    }

    public async Task<LeaveResult> LeaveAsync(long tripId, long userId, long? newOwnerId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(tripId, cancellationToken);
        var members = await db.TripMembers.Where(member => member.TripId == tripId).ToListAsync(cancellationToken);
        if (members.Count == 0)
        {
            return new LeaveResult(TripFailure.NotFound);
        }

        var current = members.SingleOrDefault(member => member.UserId == userId && member.Status == TripMemberStatus.ACTIVE);
        if (current is null)
        {
            return new LeaveResult(TripFailure.Forbidden);
        }

        var trip = await db.Trips.SingleAsync(item => item.Id == tripId, cancellationToken);
        if (trip.Status == TripStatus.CLOSED)
        {
            return new LeaveResult(TripFailure.Conflict);
        }

        var balance = await settlement.GetSettlementAsync(tripId, userId, cancellationToken);
        if (balance.HasNonZeroDebts || balance.HasPendingTransfers)
        {
            return new LeaveResult(TripFailure.Conflict);
        }

        TripMemberEntity? successor = null;
        if (current.Role == TripRole.OWNER)
        {
            var otherActive = members.Where(member => member.UserId != userId && member.Status == TripMemberStatus.ACTIVE).ToList();
            if (otherActive.Count == 0)
            {
                return new LeaveResult(TripFailure.ValidationFailed, Field: "new_owner_id");
            }

            successor = otherActive.SingleOrDefault(member => member.UserId == newOwnerId);
            if (successor is null)
            {
                return new LeaveResult(TripFailure.ValidationFailed, Field: "new_owner_id");
            }
        }

        if (successor is not null)
        {
            successor.Role = TripRole.OWNER;
        }

        current.Status = TripMemberStatus.LEFT;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new LeaveResult(NewOwnerId: successor?.UserId);
    }

    public async Task<TripResult> CloseAsync(long tripId, long userId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(tripId, cancellationToken);
        var trip = await db.Trips.Include(item => item.Members).ThenInclude(member => member.User)
            .SingleOrDefaultAsync(item => item.Id == tripId, cancellationToken);
        if (trip is null)
        {
            return new TripResult(null, null, TripFailure.NotFound);
        }

        var membership = trip.Members.SingleOrDefault(member => member.UserId == userId);
        if (membership?.Role != TripRole.OWNER || membership.Status != TripMemberStatus.ACTIVE)
        {
            return new TripResult(null, null, TripFailure.Forbidden);
        }

        if (trip.Status == TripStatus.CLOSED)
        {
            return new TripResult(null, null, TripFailure.Conflict);
        }

        var balance = await settlement.GetSettlementAsync(tripId, null, cancellationToken);
        if (balance.HasNonZeroDebts || balance.HasPendingTransfers)
        {
            return new TripResult(null, null, TripFailure.Conflict);
        }

        trip.Status = TripStatus.CLOSED;
        trip.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new TripResult(trip, membership);
    }

    public async Task<TripMutationAccess> CheckAsync(long tripId, long userId, CancellationToken cancellationToken)
    {
        var trip = await db.Trips.AsNoTracking().SingleOrDefaultAsync(item => item.Id == tripId, cancellationToken);
        if (trip is null)
        {
            return TripMutationAccess.NotFound;
        }

        var activeMember = await db.TripMembers.AsNoTracking().AnyAsync(
            member => member.TripId == tripId && member.UserId == userId && member.Status == TripMemberStatus.ACTIVE,
            cancellationToken);
        if (!activeMember)
        {
            return TripMutationAccess.Forbidden;
        }

        return trip.Status == TripStatus.CLOSED ? TripMutationAccess.Closed : TripMutationAccess.Allowed;
    }

    private Task<TripInviteEntity?> FindValidInviteAsync(string token, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.TripInvites.SingleOrDefaultAsync(invite => invite.TokenHash == TokenHasher.HashToken(token)
            && invite.Status == TripInviteStatus.ACTIVE && invite.ExpiresAt > now, cancellationToken);

    private async Task LockAsync(long key, CancellationToken cancellationToken)
    {
        if (db.Database.IsRelational())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock({key})", cancellationToken);
        }
    }
}

public sealed class TripJoinService(TripService trips) : IJoinService
{
    public async Task<long> JoinAsync(long userId, string inviteToken, CancellationToken cancellationToken)
    {
        var result = await trips.JoinAsync(userId, inviteToken, cancellationToken);
        if (result.Failure is not null)
        {
            throw new InvalidOperationException("The pending invite cannot be accepted");
        }

        return result.TripId;
    }
}

public sealed class CryptographicInviteTokenGenerator : IInviteTokenGenerator
{
    public string Generate() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
