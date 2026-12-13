namespace TripSplit.Domain.Expenses;

public sealed record ExpenseShare(long UserId, long AmountCents);

public static class ExpenseSplitter
{
    public static IReadOnlyList<ExpenseShare> Split(long amountCents, IEnumerable<long> participantIds)
    {
        if (amountCents <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amountCents));
        }

        var ids = participantIds.OrderBy(id => id).ToArray();
        if (ids.Length == 0 || ids.Distinct().Count() != ids.Length)
        {
            throw new ArgumentException("Participants must be non-empty and unique", nameof(participantIds));
        }

        var baseShare = amountCents / ids.Length;
        var remainder = amountCents % ids.Length;
        return ids.Select((id, index) => new ExpenseShare(id, baseShare + (index < remainder ? 1 : 0))).ToArray();
    }
}
