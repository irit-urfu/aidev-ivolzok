using TripSplit.Domain.Expenses;
using Xunit;

namespace TripSplit.Tests;

public sealed class ExpenseSplitterTests
{
    [Fact]
    public void Split_AssignsRemainderByAscendingUserId()
    {
        var shares = ExpenseSplitter.Split(10000, [8, 2, 5]);

        Assert.Equal(
            [new ExpenseShare(2, 3334), new ExpenseShare(5, 3333), new ExpenseShare(8, 3333)],
            shares);
    }

    [Fact]
    public void Split_AllowsZeroShares()
    {
        var shares = ExpenseSplitter.Split(2, [5, 4, 3, 2, 1]);

        Assert.Equal([1, 1, 0, 0, 0], shares.Select(share => share.AmountCents));
        Assert.Equal(2, shares.Sum(share => share.AmountCents));
    }

    [Fact]
    public void Split_ReturnsWholeAmountToSingleParticipant()
    {
        var share = Assert.Single(ExpenseSplitter.Split(1, [42]));
        Assert.Equal(new ExpenseShare(42, 1), share);
    }

    [Theory]
    [InlineData(new long[0])]
    [InlineData(new[] { 2L, 2L })]
    public void Split_RejectsEmptyOrDuplicateParticipants(long[] participantIds)
    {
        Assert.Throws<ArgumentException>(() => ExpenseSplitter.Split(100, participantIds));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Split_RejectsNonPositiveAmount(long amount)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ExpenseSplitter.Split(amount, [1]));
    }
}
