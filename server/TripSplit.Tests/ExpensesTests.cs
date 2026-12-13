using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using TripSplit.Infrastructure.Expenses;
using TripSplit.Infrastructure.Trips;
using Xunit;

namespace TripSplit.Tests;

public sealed class ExpensesTests
{
    private static readonly Guid Key = Guid.Parse("d3b07384-d113-46d6-a0e2-f7091a1e948a");

    [Fact]
    public async Task Expenses_CreateCalculatesSharesAndReturnsExpense()
    {
        using var fixture = new TripsTestFixture();
        await SeedGroup(fixture);
        using var client = await fixture.CreateAuthorizedClientAsync(2);
        var response = await Send(fixture, client, HttpMethod.Post, "/api/trips/1/expenses", Input(), Key);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ExpenseResponse>();
        Assert.Equal(10000, body!.AmountCents);
        Assert.Equal(1, body.Version);
        Assert.Equal([3334, 3333, 3333], body.Splits.Select(split => split.ShareAmountCents));
        Assert.Equal(10000, await fixture.QueryExpensesAsync(db => db.ExpenseSplits.SumAsync(split => split.ShareAmountCents)));
    }

    [Theory]
    [InlineData("", 10000, "2026-11-02", new[] { 2L, 5L, 8L }, 2)]
    [InlineData("Ужин", 0, "2026-11-02", new[] { 2L, 5L, 8L }, 2)]
    [InlineData("Ужин", 1000000001, "2026-11-02", new[] { 2L, 5L, 8L }, 2)]
    [InlineData("Ужин", 10000, "2026-11-15", new[] { 2L, 5L, 8L }, 2)]
    [InlineData("Ужин", 10000, "2026-11-02", new long[0], 2)]
    [InlineData("Ужин", 10000, "2026-11-02", new[] { 2L, 2L }, 2)]
    [InlineData("Ужин", 10000, "2026-11-02", new[] { 2L, 9L }, 9)]
    public async Task Expenses_InvalidInputReturns422(string title, long amount, string date, long[] participants, long payer)
    {
        using var fixture = new TripsTestFixture();
        await SeedGroup(fixture);
        await fixture.SeedMemberAsync(1, 9, status: TripMemberStatus.LEFT);
        using var client = await fixture.CreateAuthorizedClientAsync(2);
        var response = await Send(fixture, client, HttpMethod.Post, "/api/trips/1/expenses",
            new { title, amount_cents = amount, date, participant_ids = participants, payer_id = payer }, Key);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(0, await fixture.QueryExpensesAsync(db => db.Expenses.CountAsync()));
    }

    [Fact]
    public async Task Expenses_IdempotentPostDoesNotDuplicateAndMismatchReturns422()
    {
        using var fixture = new TripsTestFixture();
        await SeedGroup(fixture);
        using var client = await fixture.CreateAuthorizedClientAsync(2);
        var first = await Send(fixture, client, HttpMethod.Post, "/api/trips/1/expenses", Input(), Key);
        var second = await Send(fixture, client, HttpMethod.Post, "/api/trips/1/expenses", Input(), Key);
        var mismatch = await Send(fixture, client, HttpMethod.Post, "/api/trips/1/expenses", Input(amount: 10001), Key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mismatch.StatusCode);
        Assert.Equal(1, await fixture.QueryExpensesAsync(db => db.Expenses.CountAsync()));
    }

    [Fact]
    public async Task Expenses_UpdateIncrementsVersionAndReplacesShares()
    {
        using var fixture = new TripsTestFixture();
        await SeedGroup(fixture);
        var id = await SeedExpense(fixture);
        using var client = await fixture.CreateAuthorizedClientAsync(2);
        var response = await Send(fixture, client, HttpMethod.Put, $"/api/trips/1/expenses/{id}",
            new { title = "Новый ужин", amount_cents = 500, date = "2026-11-03", payer_id = 5, participant_ids = new[] { 2L, 5L }, version = 1 }, Key);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ExpenseResponse>();
        Assert.Equal(2, body!.Version);
        Assert.Equal([250, 250], body.Splits.Select(split => split.ShareAmountCents));
    }

    [Fact]
    public async Task Expenses_StaleVersionAndClosedTripReturn409()
    {
        using var fixture = new TripsTestFixture();
        await SeedGroup(fixture);
        var id = await SeedExpense(fixture);
        using var client = await fixture.CreateAuthorizedClientAsync(2);
        var stale = await Send(fixture, client, HttpMethod.Put, $"/api/trips/1/expenses/{id}",
            new { title = "Ужин", amount_cents = 10000, date = "2026-11-02", payer_id = 2, participant_ids = new[] { 2L }, version = 2 }, Key);
        await fixture.UsingTripsDbAsync(async db =>
        {
            (await db.Trips.SingleAsync()).Status = TripStatus.CLOSED;
            await db.SaveChangesAsync();
        });
        var closed = await Send(fixture, client, HttpMethod.Delete, $"/api/trips/1/expenses/{id}");

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
        Assert.Null(await fixture.QueryExpensesAsync(async db => (await db.Expenses.SingleAsync()).DeletedAt));
    }

    [Fact]
    public async Task Expenses_NonAuthorGets403AndDeleteIsRepeatable()
    {
        using var fixture = new TripsTestFixture();
        await SeedGroup(fixture);
        var id = await SeedExpense(fixture);
        using var other = await fixture.CreateAuthorizedClientAsync(5);
        var forbidden = await Send(fixture, other, HttpMethod.Delete, $"/api/trips/1/expenses/{id}");
        using var author = await fixture.CreateAuthorizedClientAsync(2);
        var first = await Send(fixture, author, HttpMethod.Delete, $"/api/trips/1/expenses/{id}");
        var second = await Send(fixture, author, HttpMethod.Delete, $"/api/trips/1/expenses/{id}");

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        Assert.NotNull(await fixture.QueryExpensesAsync(async db => (await db.Expenses.SingleAsync()).DeletedAt));
    }

    [Fact]
    public async Task Expenses_NonMemberGets403AndAnonymousGets401()
    {
        using var fixture = new TripsTestFixture();
        await SeedGroup(fixture);
        await fixture.SeedUserAsync(20);
        using var outsider = await fixture.CreateAuthorizedClientAsync(20);
        var forbidden = await Send(fixture, outsider, HttpMethod.Post, "/api/trips/1/expenses", Input(), Key);
        using var anonymous = fixture.CreateApiClient();
        var unauthorized = await anonymous.SendAsync(TripsTestFixture.Request(HttpMethod.Post, "/api/trips/1/expenses", body: Input()));

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }

    private static object Input(long amount = 10000) => new
    {
        title = "Ужин", amount_cents = amount, date = "2026-11-02", payer_id = 2,
        participant_ids = new[] { 8L, 2L, 5L }
    };

    private static Task SeedGroup(TripsTestFixture fixture) => SeedGroupCore(fixture);

    private static async Task SeedGroupCore(TripsTestFixture fixture)
    {
        await fixture.SeedTripAsync(ownerId: 2);
        await fixture.SeedMemberAsync(1, 5);
        await fixture.SeedMemberAsync(1, 8);
    }

    private static async Task<long> SeedExpense(TripsTestFixture fixture)
    {
        var expense = new ExpenseEntity
        {
            TripId = 1, AuthorId = 2, PayerId = 2, Title = "Ужин", Date = new DateOnly(2026, 11, 2),
            AmountCents = 10000, Version = 1, CreatedAt = AuthTestFixture.Now, UpdatedAt = AuthTestFixture.Now,
            Splits = [new ExpenseSplitEntity { UserId = 2, ShareAmountCents = 10000 }]
        };
        return await fixture.QueryExpensesAsync(async db =>
        {
            db.Expenses.Add(expense);
            await db.SaveChangesAsync();
            return expense.Id;
        });
    }

    private static Task<HttpResponseMessage> Send(TripsTestFixture fixture, AuthorizedApiClient client, HttpMethod method, string path, object? body = null, Guid? key = null)
    {
        var request = TripsTestFixture.Request(method, path, client.Session, client.Csrf, body);
        if (key is not null) request.Headers.Add("Idempotency-Key", key.Value.ToString());
        return client.Client.SendAsync(request);
    }

    private sealed record ExpenseResponse(
        [property: System.Text.Json.Serialization.JsonPropertyName("amount_cents")] long AmountCents,
        [property: System.Text.Json.Serialization.JsonPropertyName("version")] int Version,
        [property: System.Text.Json.Serialization.JsonPropertyName("splits")] SplitResponse[] Splits);
    private sealed record SplitResponse(
        [property: System.Text.Json.Serialization.JsonPropertyName("user_id")] long UserId,
        [property: System.Text.Json.Serialization.JsonPropertyName("share_amount_cents")] long ShareAmountCents);
}
