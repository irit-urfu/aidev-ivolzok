using System.Net;
using System.Text.Json;
using TripSplit.Infrastructure.Expenses;
using TripSplit.Domain.Expenses;
using Xunit;

namespace TripSplit.Tests;

public sealed class ExpenseJourneyTests
{
    [Fact]
    public async Task FiftyConcurrentUpdatesAllowOnlyOneSuccess()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(ownerId: 2);
        var expense = new ExpenseEntity
        {
            TripId = 1, AuthorId = 2, PayerId = 2, Title = "Ужин", Date = new DateOnly(2026, 11, 2),
            AmountCents = 100, Version = 1, CreatedAt = AuthTestFixture.Now, UpdatedAt = AuthTestFixture.Now,
            Splits = [new ExpenseSplitEntity { UserId = 2, ShareAmountCents = 100 }]
        };
        await fixture.QueryExpensesAsync(async db => { db.Expenses.Add(expense); await db.SaveChangesAsync(); return true; });
        using var client = await fixture.CreateAuthorizedClientAsync(2);
        var requests = Enumerable.Range(0, 50).Select(async index =>
        {
            var request = TripsTestFixture.Request(HttpMethod.Put, $"/api/trips/1/expenses/{expense.Id}", client.Session, client.Csrf,
                new { title = $"Ужин {index}", amount_cents = 100 + index, date = "2026-11-02", payer_id = 2, participant_ids = new[] { 2 }, version = 1 });
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            return await client.Client.SendAsync(request);
        });
        var responses = await Task.WhenAll(requests);
        Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.OK));
        Assert.Equal(49, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(2, await fixture.QueryExpensesAsync(async db => (await db.Expenses.FindAsync(expense.Id))!.Version));
    }

    [Fact]
    public async Task ParticipantCreatesReadsUpdatesAndDeletesExpenseAlongsideTransfer()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(ownerId: 2);
        await fixture.SeedMemberAsync(1, 5);
        await fixture.SeedMemberAsync(1, 8);
        fixture.Transfers.Items.Add(new TransferFeedItem(50, 1, 5, 2, new DateOnly(2026, 11, 3), 5000, "CONFIRMED", 1, AuthTestFixture.Now, AuthTestFixture.Now));
        using var client = await fixture.CreateAuthorizedClientAsync(2);
        var key = Guid.NewGuid();
        var create = TripsTestFixture.Request(HttpMethod.Post, "/api/trips/1/expenses", client.Session, client.Csrf,
            new { title = "Ужин", amount_cents = 10000, date = "2026-11-02", payer_id = 2, participant_ids = new[] { 2, 5, 8 } });
        create.Headers.Add("Idempotency-Key", key.ToString());
        var created = await client.Client.SendAsync(create);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var createdJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var expenseId = createdJson.RootElement.GetProperty("id").GetInt64();

        var feed = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed", client.Session));
        using var feedJson = JsonDocument.Parse(await feed.Content.ReadAsStringAsync());
        var kinds = feedJson.RootElement.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("kind").GetString()).ToArray();
        Assert.Equal(["TRANSFER", "EXPENSE"], kinds);
        Assert.Equal("CONFIRMED", feedJson.RootElement.GetProperty("items")[0].GetProperty("transfer").GetProperty("status").GetString());

        var update = TripsTestFixture.Request(HttpMethod.Put, $"/api/trips/1/expenses/{expenseId}", client.Session, client.Csrf,
            new { title = "Ужин в кафе", amount_cents = 9000, date = "2026-11-02", payer_id = 2, participant_ids = new[] { 2, 5, 8 }, version = 1 });
        update.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var updated = await client.Client.SendAsync(update);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        var deleted = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Delete, $"/api/trips/1/expenses/{expenseId}", client.Session, client.Csrf));
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        var finalFeed = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed", client.Session));
        using var finalJson = JsonDocument.Parse(await finalFeed.Content.ReadAsStringAsync());
        var item = Assert.Single(finalJson.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal("TRANSFER", item.GetProperty("kind").GetString());
    }
}
