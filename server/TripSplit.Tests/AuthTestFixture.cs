using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TripSplit.Domain.Auth;
using TripSplit.Infrastructure.Auth;

namespace TripSplit.Tests;

public sealed class AuthTestFixture : WebApplicationFactory<Program>
{
    public const string TestHashKey = "trip-split-tests-only-not-a-production-secret";
    public static readonly DateTimeOffset Now = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
    private readonly string _databaseName = $"tripsplit-tests-{Guid.NewGuid():N}";

    public MockEmailSender Email { get; } = new();
    public MockJoinService Join { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Auth:HashKey", TestHashKey);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll(typeof(DbContextOptions<AuthDbContext>));
            services.RemoveAll(typeof(DbContextOptions));
            services.RemoveAll<AuthDbContext>();
            services.AddDbContext<AuthDbContext>(options => options
                .UseInMemoryDatabase(_databaseName)
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(new FixedTimeProvider(Now));
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Email);
            services.RemoveAll<IJoinService>();
            services.AddSingleton<IJoinService>(Join);
            services.AddSingleton<IStartupFilter>(new RemoteAddressStartupFilter());
        });
    }

    public HttpClient CreateApiClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        HandleCookies = false,
        BaseAddress = new Uri("https://localhost")
    });

    public async Task SeedUserAsync(long id = 42, string email = "ivan@trip.ru", string displayName = "Участник 42")
    {
        await UsingDbAsync(async db =>
        {
            db.Users.Add(new UserEntity
            {
                Id = id,
                Email = email,
                DisplayName = displayName,
                CreatedAt = Now,
                UpdatedAt = Now
            });
            await db.SaveChangesAsync();
        });
    }

    public async Task SeedCodeAsync(
        string email,
        string code,
        int attempts = 0,
        DateTimeOffset? expiresAt = null,
        bool revoked = false,
        DateTimeOffset? blockedUntil = null)
    {
        await UsingDbAsync(async db =>
        {
            db.AuthCodes.Add(new AuthCodeEntity
            {
                Email = email.ToLowerInvariant(),
                CodeHash = HashCode(email, code),
                AttemptsCount = attempts,
                ExpiresAt = expiresAt ?? Now.AddMinutes(10),
                CreatedAt = Now,
                IsRevoked = revoked,
                BlockedUntil = blockedUntil
            });
            await db.SaveChangesAsync();
        });
    }

    public async Task SeedRateLimitAsync(string key, int count, DateTimeOffset windowStarted, DateTimeOffset lastRequest)
    {
        await UsingDbAsync(async db =>
        {
            db.AuthRateLimits.Add(new AuthRateLimitEntity
            {
                KeyHash = HashToken(key),
                WindowStartedAt = windowStarted,
                RequestCount = count,
                LastRequestAt = lastRequest
            });
            await db.SaveChangesAsync();
        });
    }

    public async Task<(string Session, string Csrf)> SeedSessionAsync(long userId = 42)
    {
        var session = Guid.NewGuid().ToString("N");
        var csrf = Guid.NewGuid().ToString("N");
        await UsingDbAsync(async db =>
        {
            db.Sessions.Add(new SessionEntity
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                TokenHash = HashToken(session),
                ExpiresAt = Now.AddDays(30),
                CreatedAt = Now
            });
            await db.SaveChangesAsync();
        });
        return (session, csrf);
    }

    public Task<T> QueryAsync<T>(Func<AuthDbContext, Task<T>> query) => UsingDbAsync(query);

    public async Task UsingDbAsync(Func<AuthDbContext, Task> action)
    {
        await using var scope = Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<AuthDbContext>());
    }

    public static string HashCode(string email, string code)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestHashKey));
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{email.Trim().ToLowerInvariant()}:{code}")));
    }

    public static string HashToken(string token) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private async Task<T> UsingDbAsync<T>(Func<AuthDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AuthDbContext>());
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class RemoteAddressStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextRequest) =>
            {
                if (System.Net.IPAddress.TryParse(context.Request.Headers["X-Test-Remote-IP"], out var address))
                {
                    context.Connection.RemoteIpAddress = address;
                }

                await nextRequest();
            });
            next(app);
        };
    }
}

public sealed class MockEmailSender : IEmailSender
{
    public List<(string Email, string Code)> Codes { get; } = [];

    public Task SendCodeAsync(string email, string code, CancellationToken cancellationToken)
    {
        Codes.Add((email, code));
        return Task.CompletedTask;
    }
}

public sealed class MockJoinService : IJoinService
{
    public List<(long UserId, string InviteToken)> Calls { get; } = [];

    public Task<long> JoinAsync(long userId, string inviteToken, CancellationToken cancellationToken)
    {
        Calls.Add((userId, inviteToken));
        return Task.FromResult(7L);
    }
}
