using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace TripSplit.Infrastructure.Expenses;

[Table("outbox_events")]
public sealed class OutboxEvent
{
    [Column("id")] public Guid Id { get; set; } = Guid.NewGuid();
    [Column("trip_id")] public long TripId { get; set; }
    [Column("event_type")] public string EventType { get; set; } = "";
    [Column("payload", TypeName="jsonb")] public string Payload { get; set; } = "{}";
    [Column("status")] public string Status { get; set; } = "PENDING";
    [Column("retry_count")] public int RetryCount { get; set; }
    [Column("next_retry_at")] public DateTimeOffset NextRetryAt { get; set; }
    [Column("created_at")] public DateTimeOffset CreatedAt { get; set; }
    [Column("updated_at")] public DateTimeOffset UpdatedAt { get; set; }
    [NotMapped] public long RecipientId => JsonSerializer.Deserialize<JsonElement>(Payload).GetProperty("recipient_id").GetInt64();

    public static OutboxEvent Create(long trip, string kind, long operation, long recipient, DateTimeOffset now) =>
        new() { TripId=trip, EventType=kind, Payload=JsonSerializer.Serialize(new { operation_id=operation, recipient_id=recipient }),
            NextRetryAt=now, CreatedAt=now, UpdatedAt=now };

    public void RecordFailure(DateTimeOffset now)
    {
        UpdatedAt=now;
        if (RetryCount == 3) { Status="DLQ"; return; }
        NextRetryAt=now.AddSeconds(RetryCount switch { 0=>10, 1=>60, _=>300 });
        RetryCount++;
        Status="FAILED";
    }
}
