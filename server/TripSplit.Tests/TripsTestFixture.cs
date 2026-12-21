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
using TripSplit.Domain.Expenses;
using TripSplit.Domain.Trips;
using TripSplit.Infrastructure.Auth;
using TripSplit.Infrastructure.Expenses;
using TripSplit.Infrastructure.Trips;
using Xunit;

namespace TripSplit.Tests;

public sealed class TripsTestFixture : WebApplicationFactory<Program>
{
    private readonly string _databaseName = $"tripsplit-trips-tests-{Guid.NewGuid():N}";

    public MockTripOperations Operations { get; } = new();
    public MockTripSettlement Settlement { get; } = new();
    public MockInviteTokenGenerator Tokens { get; } = new();
    public MockEmailSender Email { get; } = new();
    public MockTransferFeedReader Transfers { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Auth:HashKey", AuthTestFixture.TestHashKey);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll(typeof(DbContextOptions<AuthDbContext>));
            services.RemoveAll<AuthDbContext>();
            services.AddDbContext<AuthDbContext>(options => options
                .UseInMemoryDatabase(_databaseName)
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
            services.RemoveAll(typeof(DbContextOptions<TripsDbContext>));
            services.RemoveAll<TripsDbContext>();
            services.AddDbContext<TripsDbContext>(options => options
                .UseInMemoryDatabase(_databaseName)
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
            services.RemoveAll(typeof(DbContextOptions<ExpensesDbContext>));
            services.RemoveAll<ExpensesDbContext>();
            services.AddDbContext<ExpensesDbContext>(options => options
                .UseInMemoryDatabase(_databaseName)
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
            services.RemoveAll<ITransferFeedReader>();
            services.AddSingleton<ITransferFeedReader>(Transfers);
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(new FixedTimeProvider(AuthTestFixture.Now));
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Email);
            services.RemoveAll<ITripOperations>();
            services.AddSingleton<ITripOperations>(Operations);
            services.RemoveAll<ITripSettlement>();
            services.AddSingleton<ITripSettlement>(Settlement);
            services.RemoveAll<IInviteTokenGenerator>();
            services.AddSingleton<IInviteTokenGenerator>(Tokens);
        });
    }

    public HttpClient CreateApiClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        HandleCookies = false,
        BaseAddress = new Uri("https://localhost")
    });

    public async Task SeedUserAsync(long id, string? displayName = null)
    {
        await UsingAuthDbAsync(async db =>
        {
            if (await db.Users.AnyAsync(user => user.Id == id))
            {
                return;
            }

            db.Users.Add(new UserEntity
            {
                Id = id,
                Email = $"user{id}@example.com",
                DisplayName = displayName ?? $"Участник {id}",
                CreatedAt = AuthTestFixture.Now,
                UpdatedAt = AuthTestFixture.Now
            });
            await db.SaveChangesAsync();
        });
    }

    public async Task<long> SeedTripAsync(
        long id = 1,
        long ownerId = 1,
        TripStatus status = TripStatus.ACTIVE,
        DateOnly? startDate = null,
        DateOnly? endDate = null)
    {
        await SeedUserAsync(ownerId, ownerId == 1 ? "Иван Козлов" : null);
        await UsingTripsDbAsync(async db =>
        {
            db.Trips.Add(new TripEntity
            {
                Id = id,
                Title = "Кавказ 2026",
                StartDate = startDate ?? new DateOnly(2026, 11, 1),
                EndDate = endDate ?? new DateOnly(2026, 11, 10),
                Currency = "RUB",
                Status = status,
                CreatedAt = AuthTestFixture.Now,
                UpdatedAt = AuthTestFixture.Now
            });
            db.TripMembers.Add(new TripMemberEntity
            {
                TripId = id,
                UserId = ownerId,
                Role = TripRole.OWNER,
                Status = TripMemberStatus.ACTIVE,
                JoinedAt = AuthTestFixture.Now
            });
            await db.SaveChangesAsync();
        });
        return id;
    }

    public async Task SeedMemberAsync(
        long tripId,
        long userId,
        TripRole role = TripRole.MEMBER,
        TripMemberStatus status = TripMemberStatus.ACTIVE,
        DateTimeOffset? joinedAt = null)
    {
        await SeedUserAsync(userId);
        await UsingTripsDbAsync(async db =>
        {
            db.TripMembers.Add(new TripMemberEntity
            {
                TripId = tripId,
                UserId = userId,
                Role = role,
                Status = status,
                JoinedAt = joinedAt ?? AuthTestFixture.Now
            });
            await db.SaveChangesAsync();
        });
    }

    public async Task SeedInviteAsync(
        string token,
        long tripId = 1,
        TripInviteStatus status = TripInviteStatus.ACTIVE,
        DateTimeOffset? expiresAt = null)
    {
        await UsingTripsDbAsync(async db =>
        {
            db.TripInvites.Add(new TripInviteEntity
            {
                TripId = tripId,
                TokenHash = AuthTestFixture.HashToken(token),
                Status = status,
                ExpiresAt = expiresAt ?? AuthTestFixture.Now.AddDays(30),
                CreatedAt = AuthTestFixture.Now
            });
            await db.SaveChangesAsync();
        });
    }

    public async Task<(string Session, string Csrf)> SeedSessionAsync(long userId)
    {
        var session = Guid.NewGuid().ToString("N");
        var csrf = Guid.NewGuid().ToString("N");
        await UsingAuthDbAsync(async db =>
        {
            db.Sessions.Add(new SessionEntity
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                TokenHash = AuthTestFixture.HashToken(session),
                ExpiresAt = AuthTestFixture.Now.AddDays(30),
                CreatedAt = AuthTestFixture.Now
            });
            await db.SaveChangesAsync();
        });
        return (session, csrf);
    }

    public async Task<AuthorizedApiClient> CreateAuthorizedClientAsync(long userId = 1)
    {
        var (session, csrf) = await SeedSessionAsync(userId);
        return new AuthorizedApiClient(CreateApiClient(), session, csrf);
    }

    public static HttpRequestMessage Request(
        HttpMethod method,
        string path,
        string? session = null,
        string? csrf = null,
        object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = new StringContent(
                System.Text.Json.JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        }

        if (session is not null)
        {
            request.Headers.Add("Cookie", csrf is null
                ? $"tripsplit_session={session}"
                : $"tripsplit_session={session}; tripsplit_csrf={csrf}");
        }

        if (csrf is not null)
        {
            request.Headers.Add("X-CSRF-Token", csrf);
        }

        return request;
    }

    public Task<T> QueryTripsAsync<T>(Func<TripsDbContext, Task<T>> query) => UsingTripsDbAsync(query);
    public async Task<T> QueryExpensesAsync<T>(Func<ExpensesDbContext, Task<T>> query)
    {
        await using var scope = Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<ExpensesDbContext>());
    }

    public Task UsingTripsDbAsync(Func<TripsDbContext, Task> action) => UsingTripsDbAsync(async db =>
    {
        await action(db);
        return true;
    });

    public Task UsingAuthDbAsync(Func<AuthDbContext, Task> action) => UsingAuthDbAsync(async db =>
    {
        await action(db);
        return true;
    });

    private async Task<T> UsingTripsDbAsync<T>(Func<TripsDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TripsDbContext>());
    }

    private async Task<T> UsingAuthDbAsync<T>(Func<AuthDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AuthDbContext>());
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

public sealed class AuthorizedApiClient(HttpClient client, string session, string csrf) : IDisposable
{
    public HttpClient Client { get; } = client;
    public string Session { get; } = session;
    public string Csrf { get; } = csrf;
    public void Dispose() => Client.Dispose();
}

public sealed class MockTripOperations : ITripOperations
{
    public TripOperationDates Dates { get; set; } = new(null, null);

    public Task<TripOperationDates> GetOperationDatesAsync(long tripId, CancellationToken cancellationToken) =>
        Task.FromResult(Dates);
}

public sealed class MockTripSettlement : ITripSettlement
{
    public TripSettlement Result { get; set; } = TripSettlement.Settled;

    public Task<TripSettlement> GetSettlementAsync(long tripId, long? userId, CancellationToken cancellationToken) =>
        Task.FromResult(Result);
}

public sealed class MockInviteTokenGenerator : IInviteTokenGenerator
{
    private readonly Queue<string> _tokens = new(["test-invite-one", "test-invite-two"]);

    public string Generate() => _tokens.Dequeue();
}

public sealed class MockTransferFeedReader : ITransferFeedReader
{
    public List<TransferFeedItem> Items { get; } = [];
    public int Calls { get; private set; }

    public Task<IReadOnlyList<TransferFeedItem>> ListAsync(long tripId, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult<IReadOnlyList<TransferFeedItem>>(Items.Where(item => item.TripId == tripId).ToArray());
    }

    public Task<IReadOnlyList<TransferFeedItem>> ListPageAsync(
        long tripId,
        DateOnly? beforeDate,
        long? beforeId,
        bool inclusiveBoundary,
        int limit,
        CancellationToken cancellationToken)
    {
        Calls++;
        IEnumerable<TransferFeedItem> query = Items.Where(item => item.TripId == tripId);
        if (beforeDate is DateOnly d && beforeId is long id)
        {
            query = inclusiveBoundary
                ? query.Where(item => item.Date < d || item.Date == d && item.Id <= id)
                : query.Where(item => item.Date < d || item.Date == d && item.Id < id);
        }
        return Task.FromResult<IReadOnlyList<TransferFeedItem>>(query
            .OrderByDescending(item => item.Date)
            .ThenByDescending(item => item.Id)
            .Take(limit)
            .ToArray());
    }
}

public sealed class TripsContractTests
{
    [Fact]
    public async Task B20_ClosedTripRejectsExpenseAndTransferMutationsThroughSharedContract()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(status: TripStatus.CLOSED);
        using var scope = fixture.Services.CreateScope();
        var access = scope.ServiceProvider.GetRequiredService<ITripMutationAccess>();
        var adapter = new OperationsContractAdapter(access);

        Assert.Equal(TripMutationAccess.Closed, await adapter.CreateExpenseAsync(1, 1));
        Assert.Equal(TripMutationAccess.Closed, await adapter.EditExpenseAsync(1, 1));
        Assert.Equal(TripMutationAccess.Closed, await adapter.DeleteExpenseAsync(1, 1));
        Assert.Equal(TripMutationAccess.Closed, await adapter.CreateTransferAsync(1, 1));
        Assert.Equal(TripMutationAccess.Closed, await adapter.EditTransferAsync(1, 1));
        Assert.Equal(TripMutationAccess.Closed, await adapter.DeleteTransferAsync(1, 1));

        using var client = await fixture.CreateAuthorizedClientAsync();
        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1", client.Session));
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }
}

public sealed class OperationsContractAdapter(ITripMutationAccess access)
{
    public Task<TripMutationAccess> CreateExpenseAsync(long tripId, long userId) => access.CheckAsync(tripId, userId, default);
    public Task<TripMutationAccess> EditExpenseAsync(long tripId, long userId) => access.CheckAsync(tripId, userId, default);
    public Task<TripMutationAccess> DeleteExpenseAsync(long tripId, long userId) => access.CheckAsync(tripId, userId, default);
    public Task<TripMutationAccess> CreateTransferAsync(long tripId, long userId) => access.CheckAsync(tripId, userId, default);
    public Task<TripMutationAccess> EditTransferAsync(long tripId, long userId) => access.CheckAsync(tripId, userId, default);
    public Task<TripMutationAccess> DeleteTransferAsync(long tripId, long userId) => access.CheckAsync(tripId, userId, default);
    public Task<TripMutationAccess> ReadTripAsync(long tripId, long userId) => access.CheckAsync(tripId, userId, default);
}
