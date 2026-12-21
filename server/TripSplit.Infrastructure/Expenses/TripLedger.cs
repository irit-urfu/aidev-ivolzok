using Microsoft.EntityFrameworkCore;
using TripSplit.Domain.Expenses;
using TripSplit.Domain.Trips;

namespace TripSplit.Infrastructure.Expenses;

public sealed class TripLedger(ExpensesDbContext db) : ITripOperations, ITripSettlement, ITransferFeedReader
{
    private IQueryable<TransferEntity> Transfers(long tripId) =>
        db.Transfers.AsNoTracking().Where(t => t.TripId == tripId && t.DeletedAt == null);

    private IQueryable<ExpenseEntity> Expenses(long tripId) =>
        db.Expenses.AsNoTracking().Where(e => e.TripId == tripId && e.DeletedAt == null);

    public async Task<Debt[]> DebtsAsync(long tripId, CancellationToken ct)
    {
        var shares = await Expenses(tripId).Join(db.ExpenseSplits, e => e.Id, s => s.ExpenseId, (e,s) =>
            new { s.UserId, e.PayerId, s.ShareAmountCents })
            .GroupBy(s => new { s.UserId, s.PayerId })
            .Select(g => new Debt(g.Key.UserId, g.Key.PayerId, g.Sum(s => s.ShareAmountCents)))
            .ToListAsync(ct);
        var payments = await Transfers(tripId).Where(t => t.Status == "CONFIRMED")
            .Select(t => new Debt(t.SenderId, t.ReceiverId, t.AmountCents)).ToListAsync(ct);
        return PairDebt.Calculate(shares, payments);
    }

    public async Task<TripSettlement> GetSettlementAsync(long tripId, long? userId, CancellationToken ct)
    {
        var debts = await DebtsAsync(tripId, ct);
        var pending = await Transfers(tripId).AnyAsync(t => t.Status == "PENDING" &&
            (userId == null || t.SenderId == userId || t.ReceiverId == userId), ct);
        return new(debts.Any(d => userId == null || d.DebtorId == userId || d.CreditorId == userId), pending);
    }

    public async Task<TripOperationDates> GetOperationDatesAsync(long tripId, CancellationToken ct)
    {
        var dates = Expenses(tripId).Select(e => (DateOnly?)e.Date)
            .Concat(Transfers(tripId).Select(t => (DateOnly?)t.Date));
        return new(await dates.MinAsync(ct), await dates.MaxAsync(ct));
    }

    public async Task<IReadOnlyList<TransferFeedItem>> ListAsync(long tripId, CancellationToken ct) =>
        await Transfers(tripId).Select(t => new TransferFeedItem(t.Id,t.TripId,t.SenderId,t.ReceiverId,
            t.Date,t.AmountCents,t.Status,t.Version,t.CreatedAt,t.UpdatedAt)).ToListAsync(ct);

    public async Task<IReadOnlyList<TransferFeedItem>> ListPageAsync(
        long tripId,
        DateOnly? beforeDate,
        long? beforeId,
        bool inclusiveBoundary,
        int limit,
        CancellationToken ct)
    {
        var query = Transfers(tripId);
        if (beforeDate is DateOnly d && beforeId is long cursorId)
        {
            query = inclusiveBoundary
                ? query.Where(t => t.Date < d || t.Date == d && t.Id <= cursorId)
                : query.Where(t => t.Date < d || t.Date == d && t.Id < cursorId);
        }
        return await query
            .OrderByDescending(t => t.Date)
            .ThenByDescending(t => t.Id)
            .Take(limit)
            .Select(t => new TransferFeedItem(t.Id, t.TripId, t.SenderId, t.ReceiverId,
                t.Date, t.AmountCents, t.Status, t.Version, t.CreatedAt, t.UpdatedAt))
            .ToListAsync(ct);
    }
}

