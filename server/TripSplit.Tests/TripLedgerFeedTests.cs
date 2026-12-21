using Microsoft.EntityFrameworkCore;
using TripSplit.Infrastructure.Expenses;
using Xunit;

namespace TripSplit.Tests;

public sealed class TripLedgerFeedTests
{
    [Fact]
    public async Task ListPageAsync_FiltersOrdersAndRespectsInclusiveBoundaryAndDeletedAt()
    {
        var options = new DbContextOptionsBuilder<ExpensesDbContext>()
            .UseInMemoryDatabase($"trip-ledger-{Guid.NewGuid():N}")
            .Options;
        await using var db = new ExpensesDbContext(options);

        var now = AuthTestFixture.Now;
        db.Transfers.AddRange(
            new TransferEntity { Id = 1, TripId = 1, SenderId = 2, ReceiverId = 5, Date = new DateOnly(2026, 11, 2), AmountCents = 100, Status = "PENDING", Version = 1, CreatedAt = now, UpdatedAt = now },
            new TransferEntity { Id = 2, TripId = 1, SenderId = 2, ReceiverId = 5, Date = new DateOnly(2026, 11, 3), AmountCents = 200, Status = "CONFIRMED", Version = 1, CreatedAt = now, UpdatedAt = now },
            new TransferEntity { Id = 3, TripId = 1, SenderId = 5, ReceiverId = 2, Date = new DateOnly(2026, 11, 3), AmountCents = 300, Status = "REJECTED", Version = 1, CreatedAt = now, UpdatedAt = now },
            new TransferEntity { Id = 4, TripId = 1, SenderId = 2, ReceiverId = 5, Date = new DateOnly(2026, 11, 4), AmountCents = 400, Status = "PENDING", Version = 1, CreatedAt = now, UpdatedAt = now, DeletedAt = now },
            new TransferEntity { Id = 5, TripId = 2, SenderId = 2, ReceiverId = 5, Date = new DateOnly(2026, 11, 3), AmountCents = 500, Status = "PENDING", Version = 1, CreatedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync();

        var ledger = new TripLedger(db);

        var firstPage = await ledger.ListPageAsync(1, null, null, inclusiveBoundary: false, limit: 2, CancellationToken.None);
        Assert.Equal([3L, 2L], firstPage.Select(t => t.Id).ToArray());

        var exclusivePage = await ledger.ListPageAsync(1, new DateOnly(2026, 11, 3), 3, inclusiveBoundary: false, limit: 2, CancellationToken.None);
        Assert.Equal([2L, 1L], exclusivePage.Select(t => t.Id).ToArray());

        var inclusivePage = await ledger.ListPageAsync(1, new DateOnly(2026, 11, 3), 3, inclusiveBoundary: true, limit: 2, CancellationToken.None);
        Assert.Equal([3L, 2L], inclusivePage.Select(t => t.Id).ToArray());
    }
}
