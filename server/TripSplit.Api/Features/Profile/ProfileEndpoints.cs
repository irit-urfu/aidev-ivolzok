using System.Text.Json.Serialization;
using TripSplit.Api.Features.Auth;
using TripSplit.Domain.Auth;
using TripSplit.Infrastructure.Auth;

namespace TripSplit.Api.Features.Profile;

public sealed record UpdateProfileInput([property: JsonPropertyName("display_name")] string? DisplayName);

public static class ProfileEndpoints
{
    public static void MapProfileEndpoints(this WebApplication app)
    {
        app.MapGet("/api/profile", (HttpContext context) =>
        {
            var session = AuthContext.Current(context);
            return session is null
                ? ApiErrors.Create(StatusCodes.Status401Unauthorized, "unauthorized", "Требуется вход")
                : Results.Ok(AuthEndpoints.UserResponse(session.User));
        });

        app.MapPut("/api/profile", async (HttpRequest request, AuthDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        {
            var input = await request.ReadFromJsonAsync<UpdateProfileInput>(cancellationToken);
            if (!AuthRules.TryNormalizeDisplayName(input?.DisplayName, out var displayName))
            {
                return ApiErrors.Create(StatusCodes.Status422UnprocessableEntity, "validation_failed", "Введите имя от 1 до 50 символов", "display_name");
            }

            var session = AuthContext.Current(request.HttpContext)!;
            var user = await db.Users.FindAsync([session.User.Id], cancellationToken);
            user!.DisplayName = displayName;
            user.UpdatedAt = timeProvider.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(AuthEndpoints.UserResponse(user));
        });
    }
}
