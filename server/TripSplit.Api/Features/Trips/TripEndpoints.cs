using System.Text.Json;
using System.Text.Json.Serialization;
using TripSplit.Api.Features.Auth;
using TripSplit.Infrastructure.Trips;

namespace TripSplit.Api.Features.Trips;

public sealed record CreateTripInput(
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("start_date")] string? StartDate,
    [property: JsonPropertyName("end_date")] string? EndDate,
    [property: JsonPropertyName("currency")] string? Currency);

public sealed class UpdateTripInput
{
    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("start_date")]
    public string? StartDate { get; set; }

    [JsonPropertyName("end_date")]
    public string? EndDate { get; set; }

    [JsonExtensionData]
    public IDictionary<string, JsonElement>? AdditionalFields { get; set; }
}

public sealed record LeaveTripInput([property: JsonPropertyName("new_owner_id")] long? NewOwnerId);

public static class TripEndpoints
{
    public static void MapTripEndpoints(this WebApplication app)
    {
        app.MapGet("/api/trips", async (HttpContext context, TripService service, CancellationToken cancellationToken) =>
        {
            var userId = CurrentUserId(context);
            if (userId is null)
            {
                return Unauthorized();
            }

            var trips = await service.ListAsync(userId.Value, cancellationToken);
            return Results.Ok(new { items = trips.Select(trip => Summary(trip.Trip!, trip.Membership!)) });
        });

        app.MapPost("/api/trips", async (HttpRequest request, TripService service, CancellationToken cancellationToken) =>
        {
            var userId = CurrentUserId(request.HttpContext);
            if (userId is null)
            {
                return Unauthorized();
            }

            var input = await request.ReadFromJsonAsync<CreateTripInput>(cancellationToken);
            var result = await service.CreateAsync(userId.Value, input?.Title, input?.StartDate, input?.EndDate, input?.Currency, cancellationToken);
            return result.Failure is null
                ? Results.Created($"/api/trips/{result.Trip!.Id}", Details(result.Trip, result.Membership!))
                : Error(result.Failure.Value, result.Field);
        });

        app.MapGet("/api/trips/{id:long}", async (long id, HttpContext context, TripService service, CancellationToken cancellationToken) =>
        {
            var userId = CurrentUserId(context);
            if (userId is null)
            {
                return Unauthorized();
            }

            var result = await service.GetAsync(id, userId.Value, cancellationToken);
            return result.Failure is null
                ? Results.Ok(Details(result.Trip!, result.Membership!))
                : Error(result.Failure.Value);
        });

        app.MapPut("/api/trips/{id:long}", async (long id, HttpRequest request, TripService service, CancellationToken cancellationToken) =>
        {
            var userId = CurrentUserId(request.HttpContext);
            if (userId is null)
            {
                return Unauthorized();
            }

            var input = await request.ReadFromJsonAsync<UpdateTripInput>(cancellationToken);
            if (input?.AdditionalFields?.ContainsKey("currency") == true)
            {
                return ApiErrors.Create(StatusCodes.Status422UnprocessableEntity, "validation_failed", "Валюту поездки нельзя изменить", "currency");
            }

            var result = await service.UpdateAsync(id, userId.Value, input?.Title, input?.StartDate, input?.EndDate, cancellationToken);
            return result.Failure is null
                ? Results.Ok(Details(result.Trip!, result.Membership!))
                : Error(result.Failure.Value, result.Field);
        });

        app.MapPost("/api/trips/{id:long}/invites", async (long id, HttpRequest request, TripService service, CancellationToken cancellationToken) =>
        {
            var userId = CurrentUserId(request.HttpContext);
            if (userId is null)
            {
                return Unauthorized();
            }

            var result = await service.RotateInviteAsync(id, userId.Value, cancellationToken);
            if (result.Failure is not null)
            {
                return Error(result.Failure.Value);
            }

            var url = $"{request.Scheme}://{request.Host}{result.Url}";
            return Results.Created(url, new { invite_url = url, expires_at = result.ExpiresAt });
        });

        app.MapPost("/api/trips/{id:long}/leave", async (long id, HttpRequest request, TripService service, CancellationToken cancellationToken) =>
        {
            var userId = CurrentUserId(request.HttpContext);
            if (userId is null)
            {
                return Unauthorized();
            }

            var input = request.ContentLength > 0
                ? await request.ReadFromJsonAsync<LeaveTripInput>(cancellationToken)
                : null;
            var result = await service.LeaveAsync(id, userId.Value, input?.NewOwnerId, cancellationToken);
            return result.Failure is null
                ? Results.Ok(new { status = "LEFT", new_owner_id = result.NewOwnerId })
                : Error(result.Failure.Value, result.Field);
        });

        app.MapPost("/api/trips/{id:long}/close", async (long id, HttpContext context, TripService service, CancellationToken cancellationToken) =>
        {
            var userId = CurrentUserId(context);
            if (userId is null)
            {
                return Unauthorized();
            }

            var result = await service.CloseAsync(id, userId.Value, cancellationToken);
            return result.Failure is null
                ? Results.Ok(Details(result.Trip!, result.Membership!))
                : Error(result.Failure.Value);
        });
    }

    internal static long? CurrentUserId(HttpContext context) => AuthContext.Current(context)?.User.Id;

    private static IResult Unauthorized() => ApiErrors.Create(StatusCodes.Status401Unauthorized, "unauthorized", "Требуется вход");

    private static IResult Error(TripFailure failure, string? field = null) => failure switch
    {
        TripFailure.NotFound => ApiErrors.Create(StatusCodes.Status404NotFound, "not_found", "Поездка не найдена"),
        TripFailure.Forbidden => ApiErrors.Create(StatusCodes.Status403Forbidden, "forbidden", "Недостаточно прав"),
        TripFailure.ValidationFailed => ApiErrors.Create(StatusCodes.Status422UnprocessableEntity, "validation_failed", "Проверьте поля запроса", field),
        TripFailure.Conflict => ApiErrors.Create(StatusCodes.Status409Conflict, "conflict", "Действие невозможно в текущем состоянии поездки"),
        TripFailure.InviteInvalid => ApiErrors.Create(StatusCodes.Status404NotFound, "invite_invalid", "Ссылка приглашения недействительна"),
        _ => ApiErrors.Create(StatusCodes.Status500InternalServerError, "internal_error", "Внутренняя ошибка")
    };

    private static object Summary(TripEntity trip, TripMemberEntity membership) => new
    {
        id = trip.Id,
        title = trip.Title,
        start_date = trip.StartDate.ToString("yyyy-MM-dd"),
        end_date = trip.EndDate.ToString("yyyy-MM-dd"),
        currency = trip.Currency,
        status = trip.Status.ToString(),
        role = membership.Role.ToString(),
        joined_at = membership.JoinedAt
    };

    private static object Details(TripEntity trip, TripMemberEntity membership) => new
    {
        id = trip.Id,
        title = trip.Title,
        start_date = trip.StartDate.ToString("yyyy-MM-dd"),
        end_date = trip.EndDate.ToString("yyyy-MM-dd"),
        currency = trip.Currency,
        status = trip.Status.ToString(),
        role = membership.Role.ToString(),
        members = trip.Members.OrderBy(member => member.UserId).Select(member => new
        {
            user_id = member.UserId,
            display_name = member.User?.DisplayName ?? string.Empty,
            role = member.Role.ToString(),
            status = member.Status.ToString()
        }),
        can_edit = trip.Status == TripStatus.ACTIVE && membership.Role == TripRole.OWNER && membership.Status == TripMemberStatus.ACTIVE,
        can_close = trip.Status == TripStatus.ACTIVE && membership.Role == TripRole.OWNER && membership.Status == TripMemberStatus.ACTIVE
    };
}
