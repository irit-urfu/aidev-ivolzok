using TripSplit.Domain.Expenses;
using Xunit;

namespace TripSplit.Tests;

public sealed class PairDebtTests
{
    [Fact]
    public void NetsEachPairSeparatelyAndSortsByOutstandingAmount()
    {
        Debt[] shares = [new(2, 1, 10000), new(3, 1, 10000), new(1, 1, 10000), new(1, 2, 1000)];
        Debt[] payments = [new(2, 1, 4000), new(1, 2, 200)];
        Assert.Equal(new Debt[] { new(3, 1, 10000), new(2, 1, 5200) }, PairDebt.Calculate(shares, payments));
    }

    [Fact]
    public void ExactSettlementDisappearsAndOverpaymentReversesDirection()
    {
        Debt[] shares = [new(1, 2, 100), new(2, 3, 100)];
        Debt[] payments = [new(1, 2, 100), new(2, 3, 101)];
        Assert.Equal(new Debt[] { new(3, 2, 1) }, PairDebt.Calculate(shares, payments));
    }

    [Fact]
    public void EqualAmountsRemainSeparateAcrossAChain()
    {
        Debt[] shares = [new(2, 3, 100), new(1, 2, 100)];
        Assert.Equal(new Debt[] { new(1, 2, 100), new(2, 3, 100) }, PairDebt.Calculate(shares, []));
    }
}
