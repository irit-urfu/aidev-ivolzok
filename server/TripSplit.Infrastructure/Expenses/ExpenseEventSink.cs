using Microsoft.EntityFrameworkCore;
using TripSplit.Domain.Expenses;

namespace TripSplit.Infrastructure.Expenses;

public sealed class ExpenseEventSink(ExpensesDbContext db, TimeProvider clock) : IExpenseEventSink
{
    public async Task PublishAsync(long expenseId,string eventType,CancellationToken ct)
    {
        var expense = await db.Expenses.Include(e=>e.Splits).SingleAsync(e=>e.Id==expenseId,ct);
        foreach (var recipient in expense.Splits.Select(s=>s.UserId).Append(expense.PayerId).Distinct().Where(id=>id!=expense.AuthorId))
            db.OutboxEvents.Add(OutboxEvent.Create(expense.TripId,eventType,expenseId,recipient,clock.GetUtcNow()));
        await db.SaveChangesAsync(ct);
    }
}
