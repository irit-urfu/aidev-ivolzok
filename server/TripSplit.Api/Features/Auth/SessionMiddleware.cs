using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using TripSplit.Infrastructure.Auth;

namespace TripSplit.Api.Features.Auth;

public sealed record AuthenticatedSession(Guid Id, UserEntity User);

public static class AuthContext
{
    private static readonly object Key = new();
    public const string SessionCookie = "tripsplit_session";
    public const string CsrfCookie = "tripsplit_csrf";
    public const string InviteCookie = "tripsplit_invite";

    public static AuthenticatedSession? Current(HttpContext context) =>
        context.Items.TryGetValue(Key, out var session) ? session as AuthenticatedSession : null;

    public static void Set(HttpContext context, AuthenticatedSession session) => context.Items[Key] = session;
}

public sealed class SessionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, AuthDbContext db, TimeProvider timeProvider)
    {
        var token = context.Request.Cookies[AuthContext.SessionCookie];
        if (!string.IsNullOrEmpty(token))
        {
            var session = await db.Sessions.AsNoTracking()
                .Include(candidate => candidate.User)
                .SingleOrDefaultAsync(candidate => candidate.TokenHash == TokenHasher.HashToken(token));
            if (session?.User is not null && session.ExpiresAt > timeProvider.GetUtcNow())
            {
                AuthContext.Set(context, new AuthenticatedSession(session.Id, session.User));
            }
        }

        await next(context);
    }
}

public sealed class CsrfMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var isMutation = HttpMethods.IsPost(context.Request.Method)
            || HttpMethods.IsPut(context.Request.Method)
            || HttpMethods.IsDelete(context.Request.Method);
        var isPublicAuth = context.Request.Path == "/api/auth/request-code"
            || context.Request.Path == "/api/auth/verify-code";
        var protectedRequest = isMutation && context.Request.Path.StartsWithSegments("/api") && !isPublicAuth;
        if (!protectedRequest)
        {
            await next(context);
            return;
        }

        if (AuthContext.Current(context) is null)
        {
            await ApiErrors.WriteAsync(context, StatusCodes.Status401Unauthorized, "unauthorized", "Требуется вход");
            return;
        }

        var cookie = context.Request.Cookies[AuthContext.CsrfCookie];
        var header = context.Request.Headers["X-CSRF-Token"].ToString();
        if (string.IsNullOrEmpty(cookie) || string.IsNullOrEmpty(header)
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(cookie), Encoding.UTF8.GetBytes(header)))
        {
            await ApiErrors.WriteAsync(context, StatusCodes.Status403Forbidden, "forbidden", "Недействительный CSRF-токен");
            return;
        }

        await next(context);
    }
}
