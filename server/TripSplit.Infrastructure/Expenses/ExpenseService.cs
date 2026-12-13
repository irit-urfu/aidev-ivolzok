using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TripSplit.Domain.Expenses;
using TripSplit.Domain.Trips;
using TripSplit.Infrastructure.Trips;

namespace TripSplit.Infrastructure.Expenses;

public sealed record ExpenseCommand(string? Title, string? Date, long AmountCents, long PayerId, long[]? ParticipantIds, int? Version = null);

public enum ExpenseFailure { NotFound, Forbidden, ValidationFailed, Conflict, IdempotencyMismatch }

public sealed record ExpenseResult(ExpenseEntity? Expense, ExpenseFailure? Failure, string? Field = null, string? ReplayBody = null, int ReplayStatus = 0);

public sealed class ExpenseService(
    ExpensesDbContext db,
    TripsDbContext trips,
    ITripMutationAccess access,
    IExpenseEventSink events,
    TimeProvider timeProvider)
{
    public async Task<ExpenseResult> CreateAsync(long tripId, long userId, ExpenseCommand input, Guid key, CancellationToken cancellationToken)
    {
        var replay = await FindReplayAsync(userId, key, tripId, "POST", input, cancellationToken);
        if (replay is not null) return replay;

        var check = await access.CheckAsync(tripId, userId, cancellationToken);
        if (check != TripMutationAccess.Allowed) return FailureForAccess(check);
        var validation = await ValidateAsync(tripId, input, cancellationToken);
        if (validation is not null) return validation;

        var now = timeProvider.GetUtcNow();
        var expense = new ExpenseEntity
        {
            TripId = tripId, AuthorId = userId, PayerId = input.PayerId,
            Title = input.Title!.Trim(), Date = DateOnly.Parse(input.Date!), AmountCents = input.AmountCents,
            Version = 1, CreatedAt = now, UpdatedAt = now,
            Splits = ExpenseSplitter.Split(input.AmountCents, input.ParticipantIds!)
                .Select(share => new ExpenseSplitEntity { UserId = share.UserId, ShareAmountCents = share.AmountCents }).ToList()
        };
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.Expenses.Add(expense);
        await db.SaveChangesAsync(cancellationToken);
        await events.PublishAsync(expense.Id, "EXPENSE_CREATED", cancellationToken);
        var body = JsonSerializer.Serialize(ToResponse(expense));
        db.ExpenseIdempotencyRecords.Add(Idempotency(tripId, userId, key, "POST", input, 201, body, now));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new ExpenseResult(expense, null);
    }

    public async Task<ExpenseResult> UpdateAsync(long tripId, long expenseId, long userId, ExpenseCommand input, Guid key, CancellationToken cancellationToken)
    {
        var replay = await FindReplayAsync(userId, key, tripId, $"PUT:{expenseId}", input, cancellationToken);
        if (replay is not null) return replay;

        var check = await access.CheckAsync(tripId, userId, cancellationToken);
        if (check != TripMutationAccess.Allowed) return FailureForAccess(check);
        var expense = await db.Expenses.Include(item => item.Splits)
            .SingleOrDefaultAsync(item => item.Id == expenseId && item.TripId == tripId && item.DeletedAt == null, cancellationToken);
        if (expense is null) return new ExpenseResult(null, ExpenseFailure.NotFound);
        if (expense.AuthorId != userId) return new ExpenseResult(null, ExpenseFailure.Forbidden);
        if (expense.Version != input.Version) return new ExpenseResult(null, ExpenseFailure.Conflict);
        var validation = await ValidateAsync(tripId, input, cancellationToken);
        if (validation is not null) return validation;

        db.Entry(expense).Property(item => item.Version).OriginalValue = expense.Version;
        expense.Title = input.Title!.Trim();
        expense.Date = DateOnly.Parse(input.Date!);
        expense.AmountCents = input.AmountCents;
        expense.PayerId = input.PayerId;
        expense.Version++;
        expense.UpdatedAt = timeProvider.GetUtcNow();
        db.ExpenseSplits.RemoveRange(expense.Splits);
        expense.Splits = ExpenseSplitter.Split(input.AmountCents, input.ParticipantIds!)
            .Select(share => new ExpenseSplitEntity { ExpenseId = expense.Id, UserId = share.UserId, ShareAmountCents = share.AmountCents }).ToList();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await events.PublishAsync(expense.Id, "EXPENSE_UPDATED", cancellationToken);
            var body = JsonSerializer.Serialize(ToResponse(expense));
            db.ExpenseIdempotencyRecords.Add(Idempotency(tripId, userId, key, $"PUT:{expenseId}", input, 200, body, expense.UpdatedAt));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ExpenseResult(null, ExpenseFailure.Conflict);
        }
        return new ExpenseResult(expense, null);
    }

    public async Task<ExpenseResult> DeleteAsync(long tripId, long expenseId, long userId, CancellationToken cancellationToken)
    {
        var check = await access.CheckAsync(tripId, userId, cancellationToken);
        if (check != TripMutationAccess.Allowed) return FailureForAccess(check);
        var expense = await db.Expenses.SingleOrDefaultAsync(item => item.Id == expenseId && item.TripId == tripId, cancellationToken);
        if (expense is null) return new ExpenseResult(null, ExpenseFailure.NotFound);
        if (expense.AuthorId != userId) return new ExpenseResult(null, ExpenseFailure.Forbidden);
        if (expense.DeletedAt is null)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            expense.DeletedAt = timeProvider.GetUtcNow();
            expense.UpdatedAt = expense.DeletedAt.Value;
            await db.SaveChangesAsync(cancellationToken);
            await events.PublishAsync(expense.Id, "EXPENSE_DELETED", cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        return new ExpenseResult(expense, null);
    }

    private async Task<ExpenseResult?> ValidateAsync(long tripId, ExpenseCommand input, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Trim().Length > 100)
            return new ExpenseResult(null, ExpenseFailure.ValidationFailed, "title");
        if (input.AmountCents is < 1 or > 1000000000)
            return new ExpenseResult(null, ExpenseFailure.ValidationFailed, "amount_cents");
        if (!DateOnly.TryParseExact(input.Date, "yyyy-MM-dd", out var date))
            return new ExpenseResult(null, ExpenseFailure.ValidationFailed, "date");
        var trip = await trips.Trips.AsNoTracking().SingleOrDefaultAsync(item => item.Id == tripId, cancellationToken);
        if (trip is null || date < trip.StartDate || date > trip.EndDate)
            return new ExpenseResult(null, ExpenseFailure.ValidationFailed, "date");
        if (input.ParticipantIds is null || input.ParticipantIds.Length == 0 || input.ParticipantIds.Distinct().Count() != input.ParticipantIds.Length)
            return new ExpenseResult(null, ExpenseFailure.ValidationFailed, "participant_ids");
        var activeIds = await trips.TripMembers.AsNoTracking()
            .Where(member => member.TripId == tripId && member.Status == TripMemberStatus.ACTIVE)
            .Select(member => member.UserId).ToListAsync(cancellationToken);
        if (!activeIds.Contains(input.PayerId))
            return new ExpenseResult(null, ExpenseFailure.ValidationFailed, "payer_id");
        if (input.ParticipantIds.Any(id => !activeIds.Contains(id)))
            return new ExpenseResult(null, ExpenseFailure.ValidationFailed, "participant_ids");
        return null;
    }

    private async Task<ExpenseResult?> FindReplayAsync(long userId, Guid key, long tripId, string route, ExpenseCommand input, CancellationToken cancellationToken)
    {
        var record = await db.ExpenseIdempotencyRecords.SingleOrDefaultAsync(item => item.ActorId == userId && item.Key == key, cancellationToken);
        if (record is null) return null;
        if (record.TripId != tripId || record.RequestHash != Hash(route, input))
            return new ExpenseResult(null, ExpenseFailure.IdempotencyMismatch);
        return new ExpenseResult(null, null, ReplayBody: record.ResponseBody, ReplayStatus: record.ResponseStatus);
    }

    private static ExpenseIdempotencyEntity Idempotency(long tripId, long userId, Guid key, string route, ExpenseCommand input, int status, string body, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(), TripId = tripId, ActorId = userId, Key = key, RequestHash = Hash(route, input),
        ResponseStatus = status, ResponseBody = body, CreatedAt = now, ExpiresAt = now.AddHours(24)
    };

    private static string Hash(string route, ExpenseCommand input) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(route + JsonSerializer.Serialize(input))));

    private static ExpenseResult FailureForAccess(TripMutationAccess access) => access switch
    {
        TripMutationAccess.NotFound => new ExpenseResult(null, ExpenseFailure.NotFound),
        TripMutationAccess.Closed => new ExpenseResult(null, ExpenseFailure.Conflict),
        _ => new ExpenseResult(null, ExpenseFailure.Forbidden)
    };

    public static object ToResponse(ExpenseEntity expense) => new
    {
        id = expense.Id, trip_id = expense.TripId, title = expense.Title,
        date = expense.Date.ToString("yyyy-MM-dd"), amount_cents = expense.AmountCents,
        payer_id = expense.PayerId, participant_ids = expense.Splits.OrderBy(split => split.UserId).Select(split => split.UserId).ToArray(),
        splits = expense.Splits.OrderBy(split => split.UserId).Select(split => new { user_id = split.UserId, share_amount_cents = split.ShareAmountCents }),
        author_id = expense.AuthorId, version = expense.Version, created_at = expense.CreatedAt, updated_at = expense.UpdatedAt
    };
}
