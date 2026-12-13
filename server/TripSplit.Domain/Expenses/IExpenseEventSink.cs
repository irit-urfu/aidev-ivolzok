namespace TripSplit.Domain.Expenses;

public interface IExpenseEventSink
{
    Task PublishAsync(long expenseId, string eventType, CancellationToken cancellationToken);
}
