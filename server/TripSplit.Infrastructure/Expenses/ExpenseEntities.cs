namespace TripSplit.Infrastructure.Expenses;

public sealed class ExpenseEntity
{
    public long Id { get; set; }
    public long TripId { get; set; }
    public long PayerId { get; set; }
    public long AuthorId { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    public long AmountCents { get; set; }
    public int Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public List<ExpenseSplitEntity> Splits { get; set; } = [];
}

public sealed class ExpenseSplitEntity
{
    public long ExpenseId { get; set; }
    public long UserId { get; set; }
    public long ShareAmountCents { get; set; }
}

public sealed class ExpenseIdempotencyEntity
{
    public Guid Id { get; set; }
    public long TripId { get; set; }
    public long ActorId { get; set; }
    public Guid Key { get; set; }
    public string RequestHash { get; set; } = string.Empty;
    public int ResponseStatus { get; set; }
    public string? ResponseBody { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}
