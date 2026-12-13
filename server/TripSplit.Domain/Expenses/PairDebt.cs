namespace TripSplit.Domain.Expenses;

public sealed record Debt(long DebtorId, long CreditorId, long AmountCents);

public static class PairDebt
{
    public static Debt[] Calculate(IEnumerable<Debt> shares, IEnumerable<Debt> confirmedPayments)
    {
        var entries = shares.Concat(confirmedPayments.Select(payment =>
            new Debt(payment.CreditorId, payment.DebtorId, payment.AmountCents)));
        var balances = new Dictionary<(long Low, long High), long>();
        foreach (var entry in entries)
        {
            if (entry.DebtorId == entry.CreditorId) continue;
            var pair = (Math.Min(entry.DebtorId, entry.CreditorId), Math.Max(entry.DebtorId, entry.CreditorId));
            var signed = entry.DebtorId == pair.Item1 ? entry.AmountCents : -entry.AmountCents;
            balances[pair] = checked(balances.GetValueOrDefault(pair) + signed);
        }
        return balances.Where(pair => pair.Value != 0)
            .Select(pair => pair.Value > 0
                ? new Debt(pair.Key.Low, pair.Key.High, pair.Value)
                : new Debt(pair.Key.High, pair.Key.Low, -pair.Value))
            .OrderByDescending(debt => debt.AmountCents)
            .ThenBy(debt => debt.DebtorId)
            .ThenBy(debt => debt.CreditorId)
            .ToArray();
    }
}
