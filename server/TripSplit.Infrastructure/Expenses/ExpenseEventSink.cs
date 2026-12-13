using TripSplit.Domain.Expenses;

namespace TripSplit.Infrastructure.Expenses;

public sealed class ContractExpenseEventSink : IExpenseEventSink
{
    public Task PublishAsync(long expenseId, string eventType, CancellationToken cancellationToken) => Task.CompletedTask;
}
