using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TripSplit.Infrastructure.Trips.Migrations;

[DbContext(typeof(TripsDbContext))]
partial class TripsDbContextModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasAnnotation("ProductVersion", "8.0.11");
        modelBuilder.HasAnnotation("Relational:MaxIdentifierLength", 63);
        NpgsqlModelBuilderExtensions.UseIdentityByDefaultColumns(modelBuilder);

        modelBuilder.Entity("TripSplit.Infrastructure.Trips.TripEntity", entity =>
        {
            entity.Property<long>("Id").ValueGeneratedOnAdd().HasColumnType("bigint").HasColumnName("id");
            NpgsqlPropertyBuilderExtensions.UseIdentityByDefaultColumn(entity.Property<long>("Id"));
            entity.Property<DateTimeOffset>("CreatedAt").HasColumnType("timestamp with time zone").HasColumnName("created_at");
            entity.Property<string>("Currency").IsRequired().HasMaxLength(3).HasColumnType("character varying(3)").HasColumnName("currency");
            entity.Property<DateOnly>("EndDate").HasColumnType("date").HasColumnName("end_date");
            entity.Property<DateOnly>("StartDate").HasColumnType("date").HasColumnName("start_date");
            entity.Property<string>("Status").IsRequired().HasMaxLength(10).HasColumnType("character varying(10)").HasColumnName("status");
            entity.Property<string>("Title").IsRequired().HasMaxLength(100).HasColumnType("character varying(100)").HasColumnName("title");
            entity.Property<DateTimeOffset>("UpdatedAt").HasColumnType("timestamp with time zone").HasColumnName("updated_at");
            entity.HasKey("Id");
            entity.ToTable("trips");
        });

        modelBuilder.Entity("TripSplit.Infrastructure.Trips.TripInviteEntity", entity =>
        {
            entity.Property<long>("Id").ValueGeneratedOnAdd().HasColumnType("bigint").HasColumnName("id");
            NpgsqlPropertyBuilderExtensions.UseIdentityByDefaultColumn(entity.Property<long>("Id"));
            entity.Property<DateTimeOffset>("CreatedAt").HasColumnType("timestamp with time zone").HasColumnName("created_at");
            entity.Property<DateTimeOffset>("ExpiresAt").HasColumnType("timestamp with time zone").HasColumnName("expires_at");
            entity.Property<string>("Status").IsRequired().HasMaxLength(10).HasColumnType("character varying(10)").HasColumnName("status");
            entity.Property<string>("TokenHash").IsRequired().HasMaxLength(255).HasColumnType("character varying(255)").HasColumnName("token_hash");
            entity.Property<long>("TripId").HasColumnType("bigint").HasColumnName("trip_id");
            entity.HasKey("Id");
            entity.HasIndex("TokenHash").IsUnique();
            entity.HasIndex("TripId", "Status");
            entity.ToTable("trip_invites");
        });

        modelBuilder.Entity("TripSplit.Infrastructure.Trips.TripMemberEntity", entity =>
        {
            entity.Property<long>("TripId").HasColumnType("bigint").HasColumnName("trip_id");
            entity.Property<long>("UserId").HasColumnType("bigint").HasColumnName("user_id");
            entity.Property<DateTimeOffset>("JoinedAt").HasColumnType("timestamp with time zone").HasColumnName("joined_at");
            entity.Property<string>("Role").IsRequired().HasMaxLength(10).HasColumnType("character varying(10)").HasColumnName("role");
            entity.Property<string>("Status").IsRequired().HasMaxLength(10).HasColumnType("character varying(10)").HasColumnName("status");
            entity.HasKey("TripId", "UserId");
            entity.HasIndex("UserId");
            entity.ToTable("trip_members");
        });

        modelBuilder.Entity("TripSplit.Infrastructure.Trips.TripInviteEntity", entity =>
        {
            entity.HasOne("TripSplit.Infrastructure.Trips.TripEntity", "Trip").WithMany().HasForeignKey("TripId").OnDelete(DeleteBehavior.Cascade).IsRequired();
            entity.Navigation("Trip");
        });

        modelBuilder.Entity("TripSplit.Infrastructure.Trips.TripMemberEntity", entity =>
        {
            entity.HasOne("TripSplit.Infrastructure.Trips.TripEntity", "Trip").WithMany("Members").HasForeignKey("TripId").OnDelete(DeleteBehavior.Cascade).IsRequired();
            entity.HasOne("TripSplit.Infrastructure.Auth.UserEntity", "User").WithMany().HasForeignKey("UserId").OnDelete(DeleteBehavior.Cascade).IsRequired();
            entity.Navigation("Trip");
            entity.Navigation("User");
        });

        modelBuilder.Entity("TripSplit.Infrastructure.Trips.TripEntity", entity => entity.Navigation("Members"));
    }
}
