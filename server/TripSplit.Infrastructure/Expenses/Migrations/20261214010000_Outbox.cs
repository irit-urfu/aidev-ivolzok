using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TripSplit.Infrastructure.Expenses.Migrations;

[DbContext(typeof(ExpensesDbContext))]
[Migration("20261214010000_Outbox")]
public sealed class Outbox : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE outbox_events (id uuid PRIMARY KEY, trip_id bigint NOT NULL REFERENCES trips(id),
            event_type varchar(100) NOT NULL, payload jsonb NOT NULL,
            status varchar(10) NOT NULL CHECK(status IN ('PENDING','FAILED','SENT','DLQ')),
            retry_count integer NOT NULL CHECK(retry_count BETWEEN 0 AND 3),
            next_retry_at timestamptz NOT NULL, created_at timestamptz NOT NULL, updated_at timestamptz NOT NULL);
        CREATE INDEX ix_outbox_due ON outbox_events(status,next_retry_at);
        """);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("outbox_events");
}
