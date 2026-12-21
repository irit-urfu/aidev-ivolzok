using System.Globalization;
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
    public async Task<FeedResult> GetAsync(long tripId, long userId, string? cursor, int limit, CancellationToken cancellationToken, string? kindFilter = null)
    {
        if (kindFilter is not null && kindFilter is not ("EXPENSE" or "TRANSFER"))
            return new FeedResult(null, null, true);
        var filterKey = kindFilter ?? "ALL";
        var check = await access.CheckAsync(tripId, userId, cancellationToken);
        if (check == TripMutationAccess.Forbidden) return new FeedResult(null, ExpenseFailure.Forbidden);
        if (check == TripMutationAccess.NotFound) return new FeedResult(null, ExpenseFailure.NotFound);
        DateOnly date = default;
        long id = 0;
        string? kind = null;
        if (cursor is not null && !TryReadCursor(cursor, tripId, filterKey, out date, out id, out kind)) return new FeedResult(null, null, true);

        var expenses = new List<ExpenseEntity>();
        if (kindFilter != "TRANSFER")
        {
            var query = db.Expenses.AsNoTracking().Where(e => e.TripId == tripId && e.DeletedAt == null);
            if (cursor is not null)
                query = query.Where(e => e.Date < date || e.Date == date && e.Id < id);
            expenses = await query.OrderByDescending(e => e.Date).ThenByDescending(e => e.Id)
                .Take(limit + 1).Include(e => e.Splits).ToListAsync(cancellationToken);
        }
        var transferItems = kindFilter == "EXPENSE"
            ? []
            : await transfers.ListPageAsync(
                tripId,
                cursor is not null ? date : null,
                cursor is not null ? id : null,
                cursor is not null && kind == "EXPENSE",
                limit + 1,
                cancellationToken);
        var canMutate = check == TripMutationAccess.Allowed;
        var items = expenses.Select(item => new FeedRow(item.Date, item.Id, "EXPENSE", item))
            .Concat(transferItems.Select(item => new FeedRow(item.Date, item.Id, "TRANSFER", item)))
            .OrderByDescending(item => item.Date).ThenByDescending(item => item.Id).ThenBy(item => item.Kind).ToArray();
        if (cursor is not null) items = items.Where(item => item.Date < date ||
            item.Date == date && (item.Id < id || item.Id == id && string.CompareOrdinal(item.Kind, kind) > 0)).ToArray();
        var page = items.Take(limit + 1).ToArray();
        var hasNext = page.Length > limit;
        page = page.Take(limit).ToArray();
        var last = page.LastOrDefault();
        return new FeedResult(new FeedPage(page.Select(item => Map(item, userId, canMutate)).ToArray(),
            hasNext && last is not null ? WriteCursor(tripId, last.Date, last.Id, last.Kind, filterKey) : null), null);
    }

    private static object Map(FeedRow row, long userId, bool canMutate)
    {
        if (row.Value is ExpenseEntity expense)
        {
            var allowed = canMutate && expense.AuthorId == userId;
            return new { kind = row.Kind, id = expense.Id, date = expense.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), amount_cents = expense.AmountCents,
                version = expense.Version, permissions = new { can_edit = allowed, can_delete = allowed }, expense = ExpenseService.ToResponse(expense) };
        }
        var transfer = (TransferFeedItem)row.Value;
        var transferAllowed = canMutate && transfer.SenderId == userId;
        var transferBody = new { id = transfer.Id, trip_id = transfer.TripId, sender_id = transfer.SenderId, receiver_id = transfer.ReceiverId,
            date = transfer.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), amount_cents = transfer.AmountCents, status = transfer.Status,
            version = transfer.Version, created_at = transfer.CreatedAt, updated_at = transfer.UpdatedAt };
        return new { kind = row.Kind, id = transfer.Id, date = transfer.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), amount_cents = transfer.AmountCents,
            version = transfer.Version, permissions = new { can_edit = transferAllowed && transfer.Status == "PENDING", can_delete = transferAllowed }, transfer = transferBody };
    }

    private string WriteCursor(long tripId, DateOnly date, long id, string kind, string filterKey)
    {
        var payload = string.Create(CultureInfo.InvariantCulture, $"{tripId}:{date:yyyyMMdd}:{id}:{kind}:{filterKey}");
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(payload + ":" + Sign(payload)));
    }

    private bool TryReadCursor(string cursor, long tripId, string expectedFilter, out DateOnly date, out long id, out string? kind)
    {
        date = default; id = 0; kind = null;
        try
        {
            var parts = Encoding.UTF8.GetString(Convert.FromBase64String(cursor)).Split(':');
            if (parts.Length != 6) return false;
            var payload = $"{parts[0]}:{parts[1]}:{parts[2]}:{parts[3]}:{parts[4]}";
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(parts[5]), Encoding.UTF8.GetBytes(Sign(payload))))
                return false;
            if (!long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var cursorTrip) || cursorTrip != tripId ||
                !DateOnly.TryParseExact(parts[1], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date) ||
                !long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out id) ||
                parts[3] is not ("EXPENSE" or "TRANSFER") || parts[4] != expectedFilter) return false;
            kind = parts[3];
            return true;
        }
        catch (FormatException) { return false; }
    }

    private string Sign(string payload) => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(cursorKey), Encoding.UTF8.GetBytes(payload)));

    private sealed record FeedRow(DateOnly Date, long Id, string Kind, object Value);
}
