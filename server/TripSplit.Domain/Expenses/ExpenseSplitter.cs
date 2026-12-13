namespace TripSplit.Domain.Expenses;

public sealed record ExpenseShare(long UserId, long AmountCents);

public static class ExpenseSplitter
{
    public static IReadOnlyList<ExpenseShare> Split(long amountCents, IEnumerable<long> participantIds)
    {
        throw new NotImplementedException();
    }
}
