using System.Text.Json.Serialization;
using TripSplit.Api.Features.Auth;
using TripSplit.Api.Features.Trips;
using TripSplit.Infrastructure.Expenses;

namespace TripSplit.Api.Features.Expenses;

public sealed record ExpenseInput(
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("date")] string? Date,
    [property: JsonPropertyName("amount_cents")] long AmountCents,
    [property: JsonPropertyName("payer_id")] long PayerId,
    [property: JsonPropertyName("participant_ids")] long[]? ParticipantIds,
    [property: JsonPropertyName("version")] int? Version);

public static class ExpenseEndpoints
{
    public static void MapExpenseEndpoints(this WebApplication app)
    {
        app.MapGet("/api/trips/{id:long}/feed", async (long id, HttpContext context, FeedService service, string? cursor, int? limit, string? kind, CancellationToken cancellationToken) =>
        {
            var userId = TripEndpoints.CurrentUserId(context);
            if (userId is null) return Unauthorized();
            if (limit is < 1 or > 50) return ApiErrors.Create(400, "bad_request", "Некорректный лимит");
            if (kind is not null && kind is not ("EXPENSE" or "TRANSFER"))
                return ApiErrors.Create(400, "bad_request", "Некорректный тип операции");
            var result = await service.GetAsync(id, userId.Value, cursor, limit ?? 50, cancellationToken, kind);
            if (result.BadCursor) return ApiErrors.Create(400, "bad_request", "Некорректный курсор");
            if (result.Failure is not null) return Error(result.Failure.Value, null);
            return Results.Ok(new { items = result.Page!.Items, next_cursor = result.Page.NextCursor });
        });
        app.MapPost("/api/trips/{id:long}/expenses", async (long id, HttpRequest request, ExpenseService service, CancellationToken cancellationToken) =>
        {
            var userId = TripEndpoints.CurrentUserId(request.HttpContext);
            if (userId is null) return Unauthorized();
            if (!Key(request, out var key)) return MissingKey();
            var input = await request.ReadFromJsonAsync<ExpenseInput>(cancellationToken);
            if (input is null) return Validation(null);
            var result = await service.CreateAsync(id, userId.Value, Command(input), key, cancellationToken);
            return Result(result, StatusCodes.Status201Created);
        });

        app.MapPut("/api/trips/{id:long}/expenses/{expenseId:long}", async (long id, long expenseId, HttpRequest request, ExpenseService service, CancellationToken cancellationToken) =>
        {
            var userId = TripEndpoints.CurrentUserId(request.HttpContext);
            if (userId is null) return Unauthorized();
            if (!Key(request, out var key)) return MissingKey();
            var input = await request.ReadFromJsonAsync<ExpenseInput>(cancellationToken);
            if (input is null) return Validation(null);
            var result = await service.UpdateAsync(id, expenseId, userId.Value, Command(input), key, cancellationToken);
            return Result(result, StatusCodes.Status200OK);
        });

        app.MapDelete("/api/trips/{id:long}/expenses/{expenseId:long}", async (long id, long expenseId, HttpContext context, ExpenseService service, CancellationToken cancellationToken) =>
        {
            var userId = TripEndpoints.CurrentUserId(context);
            if (userId is null) return Unauthorized();
            var result = await service.DeleteAsync(id, expenseId, userId.Value, cancellationToken);
            return result.Failure is null ? Results.NoContent() : Error(result.Failure.Value, null);
        });
    }

    private static ExpenseCommand Command(ExpenseInput input) => new(input.Title, input.Date, input.AmountCents, input.PayerId, input.ParticipantIds, input.Version);
    private static bool Key(HttpRequest request, out Guid key) => Guid.TryParseExact(request.Headers["Idempotency-Key"].ToString(), "D", out key);
    private static IResult Unauthorized() => ApiErrors.Create(401, "unauthorized", "Требуется вход");
    private static IResult MissingKey() => Validation("Idempotency-Key");
    private static IResult Validation(string? field) => ApiErrors.Create(422, "validation_failed", "Проверьте поля запроса", field);

    private static IResult Result(ExpenseResult result, int status)
    {
        if (result.ReplayBody is not null) return Results.Text(result.ReplayBody, "application/json", statusCode: result.ReplayStatus);
        if (result.Failure is not null) return Error(result.Failure.Value, result.Field);
        return Results.Json(ExpenseService.ToResponse(result.Expense!), statusCode: status);
    }

    private static IResult Error(ExpenseFailure failure, string? field) => failure switch
    {
        ExpenseFailure.NotFound => ApiErrors.Create(404, "not_found", "Трата не найдена"),
        ExpenseFailure.Forbidden => ApiErrors.Create(403, "forbidden", "Недостаточно прав"),
        ExpenseFailure.Conflict => ApiErrors.Create(409, "conflict", "Действие невозможно в текущем состоянии"),
        ExpenseFailure.IdempotencyMismatch => ApiErrors.Create(422, "idempotency_payload_mismatch", "Ключ уже использован с другим запросом"),
        _ => Validation(field)
    };
}
