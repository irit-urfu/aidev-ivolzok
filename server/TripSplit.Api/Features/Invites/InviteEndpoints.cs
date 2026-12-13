using TripSplit.Api.Features.Auth;
using TripSplit.Api.Features.Trips;
using TripSplit.Infrastructure.Trips;

namespace TripSplit.Api.Features.Invites;

public static class InviteEndpoints
{
    public static void MapInviteEndpoints(this WebApplication app)
    {
        app.MapGet("/join/{token}", async (string token, HttpContext context, TripService service, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        {
            if (!await service.IsInviteValidAsync(token, cancellationToken))
            {
                return ApiErrors.Create(StatusCodes.Status404NotFound, "invite_invalid", "Ссылка приглашения недействительна");
            }

            context.Response.Cookies.Append(AuthContext.InviteCookie, token, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Lax,
                Expires = timeProvider.GetUtcNow().AddMinutes(15)
            });
            return Results.Redirect("/login", permanent: false);
        });

        app.MapPost("/api/invites/{token}/join", async (string token, HttpContext context, TripService service, CancellationToken cancellationToken) =>
        {
            var userId = TripEndpoints.CurrentUserId(context);
            if (userId is null)
            {
                return ApiErrors.Create(StatusCodes.Status401Unauthorized, "unauthorized", "Требуется вход");
            }

            var result = await service.JoinAsync(userId.Value, token, cancellationToken);
            if (result.Failure == TripFailure.InviteInvalid)
            {
                return ApiErrors.Create(StatusCodes.Status404NotFound, "invite_invalid", "Ссылка приглашения недействительна");
            }

            if (result.Failure == TripFailure.Conflict)
            {
                return ApiErrors.Create(StatusCodes.Status409Conflict, "conflict", "Не удалось присоединиться к поездке");
            }

            return Results.Ok(new { trip_id = result.TripId, already_member = result.AlreadyMember });
        });
    }
}
