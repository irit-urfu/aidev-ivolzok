using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TripSplit.Infrastructure.Trips.Migrations;

[DbContext(typeof(TripsDbContext))]
[Migration("20261129180000_InitialTrips")]
public partial class InitialTrips : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "trips",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                title = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                start_date = table.Column<DateOnly>(type: "date", nullable: false),
                end_date = table.Column<DateOnly>(type: "date", nullable: false),
                currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_trips", x => x.id);
                table.CheckConstraint("ck_trips_title", "length(btrim(title)) BETWEEN 1 AND 100");
                table.CheckConstraint("ck_trips_dates", "end_date >= start_date");
                table.CheckConstraint("ck_trips_currency", "currency IN ('RUB','USD','EUR','KZT','GEL','AMD','BYN','TRY')");
                table.CheckConstraint("ck_trips_status", "status IN ('ACTIVE','CLOSED')");
            });

        migrationBuilder.CreateTable(
            name: "trip_members",
            columns: table => new
            {
                trip_id = table.Column<long>(type: "bigint", nullable: false),
                user_id = table.Column<long>(type: "bigint", nullable: false),
                role = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                joined_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_trip_members", x => new { x.trip_id, x.user_id });
                table.CheckConstraint("ck_trip_members_role", "role IN ('OWNER','MEMBER')");
                table.CheckConstraint("ck_trip_members_status", "status IN ('ACTIVE','LEFT')");
                table.ForeignKey("FK_trip_members_trips_trip_id", x => x.trip_id, "trips", "id", onDelete: ReferentialAction.Cascade);
                table.ForeignKey("FK_trip_members_users_user_id", x => x.user_id, "users", "id", onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "trip_invites",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                trip_id = table.Column<long>(type: "bigint", nullable: false),
                token_hash = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_trip_invites", x => x.id);
                table.CheckConstraint("ck_trip_invites_status", "status IN ('ACTIVE','REVOKED','EXPIRED')");
                table.ForeignKey("FK_trip_invites_trips_trip_id", x => x.trip_id, "trips", "id", onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex("IX_trip_invites_token_hash", "trip_invites", "token_hash", unique: true);
        migrationBuilder.CreateIndex("IX_trip_invites_trip_id_status", "trip_invites", new[] { "trip_id", "status" });
        migrationBuilder.Sql("CREATE UNIQUE INDEX ix_trip_members_single_active_owner ON trip_members (trip_id) WHERE role = 'OWNER' AND status = 'ACTIVE'");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("trip_invites");
        migrationBuilder.DropTable("trip_members");
        migrationBuilder.DropTable("trips");
    }
}
