using Microsoft.EntityFrameworkCore;

namespace TripSplit.Infrastructure.Auth;

public sealed class AuthDbContext(DbContextOptions<AuthDbContext> options) : DbContext(options)
{
    public DbSet<UserEntity> Users => Set<UserEntity>();
    public DbSet<SessionEntity> Sessions => Set<SessionEntity>();
    public DbSet<AuthCodeEntity> AuthCodes => Set<AuthCodeEntity>();
    public DbSet<AuthRateLimitEntity> AuthRateLimits => Set<AuthRateLimitEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureUsers(modelBuilder);

        modelBuilder.Entity<SessionEntity>(entity =>
        {
            entity.ToTable("sessions");
            entity.Property(session => session.Id).HasColumnName("id");
            entity.Property(session => session.UserId).HasColumnName("user_id");
            entity.Property(session => session.TokenHash).HasColumnName("token_hash").HasMaxLength(255).IsRequired();
            entity.Property(session => session.ExpiresAt).HasColumnName("expires_at");
            entity.Property(session => session.CreatedAt).HasColumnName("created_at");
            entity.HasIndex(session => session.TokenHash).IsUnique();
            entity.HasIndex(session => new { session.UserId, session.ExpiresAt });
            entity.HasOne(session => session.User).WithMany().HasForeignKey(session => session.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AuthCodeEntity>(entity =>
        {
            entity.ToTable("auth_codes", table => table.HasCheckConstraint("ck_auth_codes_attempts", "attempts_count BETWEEN 0 AND 5"));
            entity.Property(code => code.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            entity.Property(code => code.Email).HasColumnName("email").HasMaxLength(320).IsRequired();
            entity.Property(code => code.CodeHash).HasColumnName("code_hash").HasMaxLength(255).IsRequired();
            entity.Property(code => code.AttemptsCount).HasColumnName("attempts_count").HasDefaultValue(0);
            entity.Property(code => code.ExpiresAt).HasColumnName("expires_at");
            entity.Property(code => code.CreatedAt).HasColumnName("created_at");
            entity.Property(code => code.IsRevoked).HasColumnName("is_revoked").HasDefaultValue(false);
            entity.Property(code => code.BlockedUntil).HasColumnName("blocked_until");
        });

        modelBuilder.Entity<AuthRateLimitEntity>(entity =>
        {
            entity.ToTable("auth_rate_limits");
            entity.HasKey(limit => limit.KeyHash);
            entity.Property(limit => limit.KeyHash).HasColumnName("key_hash").HasMaxLength(255);
            entity.Property(limit => limit.WindowStartedAt).HasColumnName("window_started_at");
            entity.Property(limit => limit.RequestCount).HasColumnName("request_count");
            entity.Property(limit => limit.LastRequestAt).HasColumnName("last_request_at");
        });
    }
    internal static void ConfigureUsers(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UserEntity>(entity =>
        {
            entity.ToTable("users");
            entity.Property(user => user.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            entity.Property(user => user.Email).HasColumnName("email").HasMaxLength(320).IsRequired();
            entity.Property(user => user.DisplayName).HasColumnName("display_name").HasMaxLength(250).IsRequired();
            entity.Property(user => user.CreatedAt).HasColumnName("created_at");
            entity.Property(user => user.UpdatedAt).HasColumnName("updated_at");
        });
    }
}
