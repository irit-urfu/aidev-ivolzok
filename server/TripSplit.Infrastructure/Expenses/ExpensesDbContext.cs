using Microsoft.EntityFrameworkCore;

namespace TripSplit.Infrastructure.Expenses;

public sealed class ExpensesDbContext(DbContextOptions<ExpensesDbContext> options) : DbContext(options)
{
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<TransferEntity> Transfers => Set<TransferEntity>();
    public DbSet<ExpenseEntity> Expenses => Set<ExpenseEntity>();
    public DbSet<ExpenseSplitEntity> ExpenseSplits => Set<ExpenseSplitEntity>();
    public DbSet<ExpenseIdempotencyEntity> ExpenseIdempotencyRecords => Set<ExpenseIdempotencyEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ExpenseEntity>(entity =>
        {
            entity.ToTable("expenses");
            entity.Property(item => item.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            entity.Property(item => item.TripId).HasColumnName("trip_id");
            entity.Property(item => item.PayerId).HasColumnName("payer_id");
            entity.Property(item => item.AuthorId).HasColumnName("author_id");
            entity.Property(item => item.Title).HasColumnName("title").HasMaxLength(100);
            entity.Property(item => item.Date).HasColumnName("date");
            entity.Property(item => item.AmountCents).HasColumnName("amount_cents");
            entity.Property(item => item.Version).HasColumnName("version").IsConcurrencyToken();
            entity.Property(item => item.CreatedAt).HasColumnName("created_at");
            entity.Property(item => item.UpdatedAt).HasColumnName("updated_at");
            entity.Property(item => item.DeletedAt).HasColumnName("deleted_at");
            entity.HasMany(item => item.Splits).WithOne().HasForeignKey(split => split.ExpenseId);
        });
        modelBuilder.Entity<ExpenseSplitEntity>(entity =>
        {
            entity.ToTable("expense_splits");
            entity.HasKey(item => new { item.ExpenseId, item.UserId });
            entity.Property(item => item.ExpenseId).HasColumnName("expense_id");
            entity.Property(item => item.UserId).HasColumnName("user_id");
            entity.Property(item => item.ShareAmountCents).HasColumnName("share_amount_cents");
        });
        modelBuilder.Entity<ExpenseIdempotencyEntity>(entity =>
        {
            entity.ToTable("idempotency_records");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.TripId).HasColumnName("trip_id");
            entity.Property(item => item.ActorId).HasColumnName("actor_id");
            entity.Property(item => item.Key).HasColumnName("key");
            entity.Property(item => item.RequestHash).HasColumnName("request_hash");
            entity.Property(item => item.ResponseStatus).HasColumnName("response_status");
            entity.Property(item => item.ResponseBody).HasColumnName("response_body").HasColumnType("jsonb");
            entity.Property(item => item.CreatedAt).HasColumnName("created_at");
            entity.Property(item => item.ExpiresAt).HasColumnName("expires_at");
            entity.HasIndex(item => new { item.ActorId, item.Key }).IsUnique();
        });
    }
}

