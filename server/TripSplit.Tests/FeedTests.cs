using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TripSplit.Infrastructure.Expenses;
using TripSplit.Domain.Expenses;
using TripSplit.Infrastructure.Trips;
using Xunit;

namespace TripSplit.Tests;

public sealed class FeedTests
{
    [Fact]
    public async Task Feed_PaginatesMixedOperationsWithoutDuplicates()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(ownerId: 2);
        await fixture.SeedMemberAsync(1, 5);
        await fixture.QueryExpensesAsync(async db =>
        {
            for (var id = 1; id <= 60; id++)
            {
                db.Expenses.Add(new ExpenseEntity
                {
                    TripId = 1, AuthorId = id % 2 == 0 ? 2 : 5, PayerId = 2, Title = $"Трата {id}",
                    Date = new DateOnly(2026, 11, 1).AddDays(id % 10), AmountCents = 100, Version = 1,
                    CreatedAt = AuthTestFixture.Now, UpdatedAt = AuthTestFixture.Now,
                    DeletedAt = id == 60 ? AuthTestFixture.Now : null,
                    Splits = [new ExpenseSplitEntity { UserId = 2, ShareAmountCents = 100 }]
                });
            }
            await db.SaveChangesAsync();
            return true;
        });
        using var client = await fixture.CreateAuthorizedClientAsync(2);
        var first = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed?limit=50", client.Session));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var firstJson = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        var items = firstJson.RootElement.GetProperty("items");
        Assert.Equal(50, items.GetArrayLength());
        Assert.False(items.EnumerateArray().Any(item => item.GetProperty("id").GetInt64() == 60));
        var cursor = firstJson.RootElement.GetProperty("next_cursor").GetString();
        Assert.NotNull(cursor);
        var second = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, $"/api/trips/1/feed?cursor={Uri.EscapeDataString(cursor)}", client.Session));
        using var secondJson = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal(9, secondJson.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, secondJson.RootElement.GetProperty("next_cursor").ValueKind);
    }

    [Fact]
    public async Task Feed_PaginatesOperationsWithSameDateAndIdWithoutSkippingTransfer()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(ownerId: 2);
        await fixture.QueryExpensesAsync(async db =>
        {
            db.Expenses.Add(Expense(1, 2));
            await db.SaveChangesAsync();
            return true;
        });
        fixture.Transfers.Items.Add(new TransferFeedItem(1, 1, 2, 5, new DateOnly(2026, 11, 2), 100, "PENDING", 1, AuthTestFixture.Now, AuthTestFixture.Now));
        using var client = await fixture.CreateAuthorizedClientAsync(2);
        var first = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed?limit=1", client.Session));
        using var firstJson = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        var cursor = firstJson.RootElement.GetProperty("next_cursor").GetString();
        Assert.NotNull(cursor);
        var second = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, $"/api/trips/1/feed?cursor={Uri.EscapeDataString(cursor)}", client.Session));
        using var secondJson = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        var kinds = firstJson.RootElement.GetProperty("items").EnumerateArray()
            .Concat(secondJson.RootElement.GetProperty("items").EnumerateArray())
            .Select(item => item.GetProperty("kind").GetString()).ToArray();
        Assert.Equal(2, kinds.Distinct().Count());
    }

    [Fact]
    public async Task Feed_ReturnsAuthorPermissionsOnlyForOwnExpenses()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(ownerId: 2);
        await fixture.SeedMemberAsync(1, 5);
        await fixture.QueryExpensesAsync(async db =>
        {
            db.Expenses.AddRange(Expense(1, 2), Expense(2, 5));
            await db.SaveChangesAsync();
            return true;
        });
        using var client = await fixture.CreateAuthorizedClientAsync(2);
        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed", client.Session));
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var items = json.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.True(items.Single(item => item.GetProperty("id").GetInt64() == 1).GetProperty("permissions").GetProperty("can_edit").GetBoolean());
        Assert.False(items.Single(item => item.GetProperty("id").GetInt64() == 2).GetProperty("permissions").GetProperty("can_edit").GetBoolean());
    }

    [Theory]
    [InlineData("?cursor=broken")]
    [InlineData("?limit=0")]
    [InlineData("?limit=51")]
    public async Task Feed_InvalidCursorOrLimitReturns400(string query)
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(ownerId: 2);
        using var client = await fixture.CreateAuthorizedClientAsync(2);
        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed" + query, client.Session));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Feed_NonMemberGets403()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(ownerId: 2);
        await fixture.SeedUserAsync(20);
        using var client = await fixture.CreateAuthorizedClientAsync(20);
        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed", client.Session));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static ExpenseEntity Expense(long id, long authorId) => new()
    {
        TripId = 1, AuthorId = authorId, PayerId = 2, Title = $"Трата {id}", Date = new DateOnly(2026, 11, 2),
        AmountCents = 100, Version = 1, CreatedAt = AuthTestFixture.Now, UpdatedAt = AuthTestFixture.Now,
        Splits = [new ExpenseSplitEntity { UserId = 2, ShareAmountCents = 100 }]
    };
}
