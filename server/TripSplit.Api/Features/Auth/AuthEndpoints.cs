using TripSplit.Domain.Auth;
using TripSplit.Infrastructure.Auth;

namespace TripSplit.Api.Features.Auth;

public sealed record RequestCodeInput(string? Email);
public sealed record VerifyCodeInput(string? Email, string? Code);

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this WebApplication app)
    {
        app.MapPost("/api/auth/request-code", async (HttpRequest request, AuthService service, CancellationToken cancellationToken) =>
        {
            var input = await request.ReadFromJsonAsync<RequestCodeInput>(cancellationToken);
            var result = await service.RequestCodeAsync(input?.Email, request.HttpContext.Connection.RemoteIpAddress?.ToString(), cancellationToken);
            return result.Failure switch
            {
                AuthFailure.BadRequest => ApiErrors.Create(StatusCodes.Status400BadRequest, "bad_request", "Проверьте адрес электронной почты"),
                AuthFailure.RateLimited => ApiErrors.Create(StatusCodes.Status429TooManyRequests, "rate_limited", "Слишком много попыток"),
                _ => Results.Ok(new { message = "Если адрес допустим, код отправлен" })
            };
        });

        app.MapPost("/api/auth/verify-code", async (HttpRequest request, AuthService service, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        {
            var input = await request.ReadFromJsonAsync<VerifyCodeInput>(cancellationToken);
            var inviteToken = request.Cookies[AuthContext.InviteCookie];
            var result = await service.VerifyCodeAsync(input?.Email, input?.Code, inviteToken, cancellationToken);
            if (result.Failure is not null)
            {
                return result.Failure switch
                {
                    AuthFailure.BadRequest => ApiErrors.Create(StatusCodes.Status400BadRequest, "bad_request", "Проверьте email и код"),
                    AuthFailure.RateLimited => ApiErrors.Create(StatusCodes.Status429TooManyRequests, "rate_limited", "Слишком много попыток"),
                    _ => ApiErrors.Create(StatusCodes.Status422UnprocessableEntity, "validation_failed", "Неверный или истёкший код", "code")
                };
            }

            var expires = timeProvider.GetUtcNow().AddDays(30);
            request.HttpContext.Response.Cookies.Append(AuthContext.SessionCookie, result.SessionToken!, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Lax,
                Expires = expires
            });
            request.HttpContext.Response.Cookies.Append(AuthContext.CsrfCookie, result.CsrfToken!, new CookieOptions
            {
                HttpOnly = false,
                Secure = true,
                SameSite = SameSiteMode.Lax,
                Expires = expires
            });
            if (!string.IsNullOrEmpty(inviteToken))
            {
                request.HttpContext.Response.Cookies.Delete(AuthContext.InviteCookie);
            }

            return Results.Ok(new { user = UserResponse(result.User!), pending_trip_id = result.PendingTripId });
        });

        app.MapPost("/api/auth/logout", async (HttpContext context, AuthService service, CancellationToken cancellationToken) =>
        {
            var session = AuthContext.Current(context)!;
            await service.LogoutAsync(session.Id, cancellationToken);
            context.Response.Cookies.Delete(AuthContext.SessionCookie, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Lax,
                MaxAge = TimeSpan.Zero
            });
            context.Response.Cookies.Delete(AuthContext.CsrfCookie, new CookieOptions { Secure = true, SameSite = SameSiteMode.Lax });
            return Results.NoContent();
        });
    }

    public static object UserResponse(UserEntity user) => new { id = user.Id, email = user.Email, display_name = user.DisplayName };
}
