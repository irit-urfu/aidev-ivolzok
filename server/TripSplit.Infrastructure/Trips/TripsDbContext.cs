using Microsoft.EntityFrameworkCore;
using TripSplit.Infrastructure.Auth;

namespace TripSplit.Infrastructure.Trips;

public sealed class TripsDbContext(DbContextOptions<TripsDbContext> options) : DbContext(options)
{
    public DbSet<TripEntity> Trips => Set<TripEntity>();
    public DbSet<TripMemberEntity> TripMembers => Set<TripMemberEntity>();
    public DbSet<TripInviteEntity> TripInvites => Set<TripInviteEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        AuthDbContext.ConfigureUsers(modelBuilder);
        modelBuilder.Entity<UserEntity>().ToTable("users", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<TripEntity>(entity =>
        {
            entity.ToTable("trips");
            entity.Property(trip => trip.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            entity.Property(trip => trip.Title).HasColumnName("title").HasMaxLength(100).IsRequired();
            entity.Property(trip => trip.StartDate).HasColumnName("start_date");
            entity.Property(trip => trip.EndDate).HasColumnName("end_date");
            entity.Property(trip => trip.Currency).HasColumnName("currency").HasMaxLength(3).IsRequired();
            entity.Property(trip => trip.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(10);
            entity.Property(trip => trip.CreatedAt).HasColumnName("created_at");
            entity.Property(trip => trip.UpdatedAt).HasColumnName("updated_at");
        });

        modelBuilder.Entity<TripMemberEntity>(entity =>
        {
            entity.ToTable("trip_members");
            entity.HasKey(member => new { member.TripId, member.UserId });
            entity.Property(member => member.TripId).HasColumnName("trip_id");
            entity.Property(member => member.UserId).HasColumnName("user_id");
            entity.Property(member => member.Role).HasColumnName("role").HasConversion<string>().HasMaxLength(10);
            entity.Property(member => member.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(10);
            entity.Property(member => member.JoinedAt).HasColumnName("joined_at");
            entity.HasOne(member => member.Trip).WithMany(trip => trip.Members).HasForeignKey(member => member.TripId);
            entity.HasOne(member => member.User).WithMany().HasForeignKey(member => member.UserId);
        });

        modelBuilder.Entity<TripInviteEntity>(entity =>
        {
            entity.ToTable("trip_invites");
            entity.Property(invite => invite.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            entity.Property(invite => invite.TripId).HasColumnName("trip_id");
            entity.Property(invite => invite.TokenHash).HasColumnName("token_hash").HasMaxLength(255).IsRequired();
            entity.Property(invite => invite.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(10);
            entity.Property(invite => invite.ExpiresAt).HasColumnName("expires_at");
            entity.Property(invite => invite.CreatedAt).HasColumnName("created_at");
            entity.HasIndex(invite => invite.TokenHash).IsUnique();
            entity.HasIndex(invite => new { invite.TripId, invite.Status });
            entity.HasOne(invite => invite.Trip).WithMany().HasForeignKey(invite => invite.TripId);
        });
    }
}
