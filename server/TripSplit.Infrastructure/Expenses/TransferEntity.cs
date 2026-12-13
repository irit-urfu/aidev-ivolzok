using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace TripSplit.Infrastructure.Expenses;

[Table("transfers")]
public sealed class TransferEntity
{
    [Column("id")] public long Id { get; set; }
    [Column("trip_id")] public long TripId { get; set; }
    [Column("sender_id")] public long SenderId { get; set; }
    [Column("receiver_id")] public long ReceiverId { get; set; }
    [Column("date")] public DateOnly Date { get; set; }
    [Column("amount_cents")] public long AmountCents { get; set; }
    [Column("status")] public string Status { get; set; } = "PENDING";
    [ConcurrencyCheck, Column("version")] public int Version { get; set; } = 1;
    [Column("created_at")] public DateTimeOffset CreatedAt { get; set; }
    [Column("updated_at")] public DateTimeOffset UpdatedAt { get; set; }
    [Column("deleted_at")] public DateTimeOffset? DeletedAt { get; set; }
}
