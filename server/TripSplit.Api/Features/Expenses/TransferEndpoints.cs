using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TripSplit.Api.Features.Auth;
using TripSplit.Api.Features.Trips;
using TripSplit.Domain.Trips;
using TripSplit.Infrastructure.Auth;
using TripSplit.Infrastructure.Expenses;
using TripSplit.Infrastructure.Trips;

namespace TripSplit.Api.Features.Expenses;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TransferInput(long receiver_id, DateOnly date, long amount_cents, int? version);
public sealed record DecisionInput(string decision, int version);

public static class TransferEndpoints
{
    public static void MapTransferEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/trips/{id:long}").AddEndpointFilter(async (args, next) =>
        {
            var ctx = args.HttpContext;
            if (TripEndpoints.CurrentUserId(ctx) is not long actor)
                return ApiErrors.Create(401, "unauthorized", "Требуется вход");
            var access = ctx.RequestServices.GetRequiredService<ITripMutationAccess>();
            var result = await access.CheckAsync(long.Parse(ctx.Request.RouteValues["id"]!.ToString()!), actor, ctx.RequestAborted);
            return result switch
            {
                TripMutationAccess.NotFound => Missing(),
                TripMutationAccess.Forbidden => Forbidden(),
                TripMutationAccess.Closed when !HttpMethods.IsGet(ctx.Request.Method) => Conflict(),
                _ => await next(args)
            };
        });
        group.MapPost("/transfers", Save);
        group.MapPut("/transfers/{transferId:long}", Save);
        group.MapPost("/transfers/{transferId:long}/decision", Decide);
        group.MapDelete("/transfers/{transferId:long}", Delete);
        group.MapGet("/debts", Debts);
    }

    private static IResult Missing() => ApiErrors.Create(404, "not_found", "Запись не найдена");
    private static IResult Forbidden() => ApiErrors.Create(403, "forbidden", "Недостаточно прав");
    private static IResult Conflict() => ApiErrors.Create(409, "conflict", "Состояние изменилось");
    private static IResult Invalid(string field) => ApiErrors.Create(422, "validation_failed", "Проверьте значение", field);
    private static long Actor(HttpContext ctx) => TripEndpoints.CurrentUserId(ctx)!.Value;
    private static object View(TransferEntity t) => new { id=t.Id, trip_id=t.TripId, sender_id=t.SenderId,
        receiver_id=t.ReceiverId, date=t.Date, amount_cents=t.AmountCents, status=t.Status, version=t.Version,
        created_at=t.CreatedAt, updated_at=t.UpdatedAt };
    private static Task<TransferEntity?> Find(ExpensesDbContext db, long id, long transferId, CancellationToken ct) =>
        db.Transfers.SingleOrDefaultAsync(t => t.TripId == id && t.Id == transferId, ct);

    private static async Task<IResult> Save(long id, long? transferId, HttpContext ctx, ExpensesDbContext db,
        TripsDbContext trips, TimeProvider clock, CancellationToken ct)
    {
        if (!Guid.TryParseExact(ctx.Request.Headers["Idempotency-Key"], "D", out var key)) return Invalid("Idempotency-Key");
        TransferInput? input;
        try { input = await ctx.Request.ReadFromJsonAsync<TransferInput>(ct); }
        catch (JsonException) { return Invalid("transfer"); }
        if (input is null) return Invalid("transfer");
        var actor = Actor(ctx);
        var now = clock.GetUtcNow();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"transfer:{id}:{transferId}:{JsonSerializer.Serialize(input)}")));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (db.Database.IsNpgsql())
        {
            // Serialize requests for the same actor and key before checking for a replay.
            var lockName = $"{actor}:{key:D}";
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({lockName}, 0))", ct);
        }
        var record = await db.ExpenseIdempotencyRecords.SingleOrDefaultAsync(r => r.ActorId == actor && r.Key == key, ct);
        if (record != null && record.ExpiresAt > now)
            return record.RequestHash == hash ? Results.Text(record.ResponseBody,"application/json",statusCode:record.ResponseStatus)
                : ApiErrors.Create(422,"idempotency_payload_mismatch","Ключ относится к другому запросу");
        var transfer = transferId.HasValue ? await Find(db,id,transferId.Value,ct) :
            new TransferEntity { TripId=id, SenderId=actor, CreatedAt=now };
        if (transfer == null || transfer.DeletedAt.HasValue) return Missing();
        if (transfer.SenderId != actor) return Forbidden();
        if (transferId.HasValue && (transfer.Version != input.version || transfer.Status != "PENDING")) return Conflict();
        var trip = await trips.Trips.SingleAsync(t => t.Id == id,ct);
        if (input.date < trip.StartDate || input.date > trip.EndDate) return Invalid("date");
        if (input.amount_cents is < 1 or > 1000000000) return Invalid("amount_cents");
        if (input.receiver_id == actor || !await trips.TripMembers.AnyAsync(m => m.TripId == id &&
            m.UserId == input.receiver_id && m.Status == TripMemberStatus.ACTIVE,ct)) return Invalid("receiver_id");
        transfer.Date=input.date;
        transfer.AmountCents=input.amount_cents;
        transfer.ReceiverId=input.receiver_id;
        transfer.UpdatedAt=now;
        if (transferId.HasValue) transfer.Version++;
        else db.Transfers.Add(transfer);

        try
        {
            await db.SaveChangesAsync(ct);
            if (!transferId.HasValue)
                db.OutboxEvents.Add(OutboxEvent.Create(id,"TRANSFER_CREATED",transfer.Id,transfer.ReceiverId,now));
            var body = JsonSerializer.Serialize(View(transfer));
            var status = transferId.HasValue ? 200 : 201;
            if (record == null)
            {
                record = new ExpenseIdempotencyEntity { Id=Guid.NewGuid(), ActorId=actor, Key=key };
                db.ExpenseIdempotencyRecords.Add(record);
            }
            record.TripId=id;
            record.RequestHash=hash;
            record.ResponseStatus=status;
            record.ResponseBody=body;
            record.CreatedAt=now;
            record.ExpiresAt=now.AddHours(24);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Text(body,"application/json",statusCode:status);
        }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
    }

    private static async Task<IResult> Decide(long id,long transferId,DecisionInput input,HttpContext ctx,
        ExpensesDbContext db,TimeProvider clock,CancellationToken ct)
    {
        var transfer = await Find(db,id,transferId,ct);
        if (transfer == null || transfer.DeletedAt.HasValue) return Missing();
        if (transfer.ReceiverId != Actor(ctx)) return Forbidden();
        if (transfer.Status != "PENDING" || transfer.Version != input.version) return Conflict();
        if (input.decision is not ("CONFIRMED" or "REJECTED")) return Invalid("decision");
        db.OutboxEvents.Add(OutboxEvent.Create(id,"TRANSFER_"+input.decision,transfer.Id,transfer.SenderId,clock.GetUtcNow()));
        transfer.Status=input.decision;
        transfer.UpdatedAt=clock.GetUtcNow();
        transfer.Version++;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
        return Results.Ok(View(transfer));
    }

    private static async Task<IResult> Delete(long id,long transferId,HttpContext ctx,ExpensesDbContext db,
        TimeProvider clock,CancellationToken ct)
    {
        var transfer = await Find(db,id,transferId,ct);
        if (transfer == null) return Missing();
        if (transfer.SenderId != Actor(ctx)) return Forbidden();
        if (transfer.DeletedAt.HasValue) return Results.NoContent();
        db.OutboxEvents.Add(OutboxEvent.Create(id,"TRANSFER_DELETED",transfer.Id,transfer.ReceiverId,clock.GetUtcNow()));
        transfer.DeletedAt=transfer.UpdatedAt=clock.GetUtcNow();
        transfer.Version++;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
        return Results.NoContent();
    }

    private static async Task<IResult> Debts(long id,string? filter,HttpContext ctx,TripLedger ledger,
        AuthDbContext auth,CancellationToken ct)
    {
        if (filter is not (null or "all" or "my")) return ApiErrors.Create(400,"bad_request","Неизвестный фильтр");
        var actor = Actor(ctx);
        var debts = await ledger.DebtsAsync(id,ct);
        var mine = debts.Where(d => d.CreditorId == actor || d.DebtorId == actor);
        var visible = filter == "my" ? mine : debts;
        var ids = visible.SelectMany(d => new[] { d.CreditorId, d.DebtorId }).Distinct().ToArray();
        var names = await auth.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id,u => u.DisplayName,ct);
        return Results.Ok(new { personal_balance_cents=mine.Sum(d => d.CreditorId == actor ? d.AmountCents : -d.AmountCents),
            items=visible.Select(d => new { debtor_id=d.DebtorId, debtor_name=names[d.DebtorId],
                creditor_id=d.CreditorId, creditor_name=names[d.CreditorId], amount_cents=d.AmountCents }) });
    }
}
