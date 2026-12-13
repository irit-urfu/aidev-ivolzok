using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using TripSplit.Domain.Expenses;
using TripSplit.Domain.Trips;

namespace TripSplit.Infrastructure.Expenses;

public sealed record FeedPage(IReadOnlyList<object> Items, string? NextCursor);
public sealed record FeedResult(FeedPage? Page, ExpenseFailure? Failure, bool BadCursor = false);

public sealed class FeedService(ExpensesDbContext db, ITripMutationAccess access, ITransferFeedReader transfers, string cursorKey)
{
    public async Task<FeedResult> GetAsync(long tripId, long userId, string? cursor, int limit, CancellationToken cancellationToken)
    {
        var check = await access.CheckAsync(tripId, userId, cancellationToken);
        if (check == TripMutationAccess.Forbidden) return new FeedResult(null, ExpenseFailure.Forbidden);
        if (check == TripMutationAccess.NotFound) return new FeedResult(null, ExpenseFailure.NotFound);
        DateOnly date = default;
        long id = 0;
        if (cursor is not null && !TryReadCursor(cursor, tripId, out date, out id)) return new FeedResult(null, null, true);

        var expenses = await db.Expenses.AsNoTracking().Include(item => item.Splits)
            .Where(item => item.TripId == tripId && item.DeletedAt == null).ToListAsync(cancellationToken);
        var transferItems = await transfers.ListAsync(tripId, cancellationToken);
        var canMutate = check == TripMutationAccess.Allowed;
        var items = expenses.Select(item => new FeedRow(item.Date, item.Id, "EXPENSE", item))
            .Concat(transferItems.Select(item => new FeedRow(item.Date, item.Id, "TRANSFER", item)))
            .OrderByDescending(item => item.Date).ThenByDescending(item => item.Id).ThenBy(item => item.Kind).ToArray();
        if (cursor is not null) items = items.Where(item => item.Date < date || item.Date == date && item.Id < id).ToArray();
        var page = items.Take(limit + 1).ToArray();
        var hasNext = page.Length > limit;
        page = page.Take(limit).ToArray();
        var last = page.LastOrDefault();
        return new FeedResult(new FeedPage(page.Select(item => Map(item, userId, canMutate)).ToArray(),
            hasNext && last is not null ? WriteCursor(tripId, last.Date, last.Id) : null), null);
    }

    private static object Map(FeedRow row, long userId, bool canMutate)
    {
        if (row.Value is ExpenseEntity expense)
        {
            var allowed = canMutate && expense.AuthorId == userId;
            return new { kind = row.Kind, id = expense.Id, date = expense.Date.ToString("yyyy-MM-dd"), amount_cents = expense.AmountCents,
                version = expense.Version, permissions = new { can_edit = allowed, can_delete = allowed }, expense = ExpenseService.ToResponse(expense) };
        }
        var transfer = (TransferFeedItem)row.Value;
        var transferAllowed = canMutate && transfer.SenderId == userId;
        var transferBody = new { id = transfer.Id, trip_id = transfer.TripId, sender_id = transfer.SenderId, receiver_id = transfer.ReceiverId,
            date = transfer.Date.ToString("yyyy-MM-dd"), amount_cents = transfer.AmountCents, status = transfer.Status,
            version = transfer.Version, created_at = transfer.CreatedAt, updated_at = transfer.UpdatedAt };
        return new { kind = row.Kind, id = transfer.Id, date = transfer.Date.ToString("yyyy-MM-dd"), amount_cents = transfer.AmountCents,
            version = transfer.Version, permissions = new { can_edit = transferAllowed && transfer.Status == "PENDING", can_delete = transferAllowed }, transfer = transferBody };
    }

    private string WriteCursor(long tripId, DateOnly date, long id)
    {
        var payload = $"{tripId}:{date:yyyyMMdd}:{id}";
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(payload + ":" + Sign(payload)));
    }

    private bool TryReadCursor(string cursor, long tripId, out DateOnly date, out long id)
    {
        date = default; id = 0;
        try
        {
            var parts = Encoding.UTF8.GetString(Convert.FromBase64String(cursor)).Split(':');
            if (parts.Length != 4 || !long.TryParse(parts[0], out var cursorTrip) || cursorTrip != tripId ||
                !DateOnly.TryParseExact(parts[1], "yyyyMMdd", out date) || !long.TryParse(parts[2], out id)) return false;
            var payload = $"{parts[0]}:{parts[1]}:{parts[2]}";
            return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(parts[3]), Encoding.UTF8.GetBytes(Sign(payload)));
        }
        catch (FormatException) { return false; }
    }

    private string Sign(string payload) => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(cursorKey), Encoding.UTF8.GetBytes(payload)));

    private sealed record FeedRow(DateOnly Date, long Id, string Kind, object Value);
}
