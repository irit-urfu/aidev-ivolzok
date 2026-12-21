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

    [Fact]
    public async Task Feed_FiltersByKindExpenseAndTransfer()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(ownerId: 2);
        await fixture.SeedMemberAsync(1, 5);
        await fixture.QueryExpensesAsync(async db =>
        {
            db.Expenses.AddRange(
                Expense(1, 2),
                new ExpenseEntity
                {
                    TripId = 1, AuthorId = 2, PayerId = 2, Title = "Удалённая", Date = new DateOnly(2026, 11, 3),
                    AmountCents = 200, Version = 1, CreatedAt = AuthTestFixture.Now, UpdatedAt = AuthTestFixture.Now,
                    DeletedAt = AuthTestFixture.Now, Splits = [new ExpenseSplitEntity { UserId = 2, ShareAmountCents = 200 }]
                });
            await db.SaveChangesAsync();
            return true;
        });
        fixture.Transfers.Items.Add(new TransferFeedItem(10, 1, 5, 2, new DateOnly(2026, 11, 4), 100, "PENDING", 1, AuthTestFixture.Now, AuthTestFixture.Now));

        using var client = await fixture.CreateAuthorizedClientAsync(2);

        var expensesResponse = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed?kind=EXPENSE", client.Session));
        Assert.Equal(HttpStatusCode.OK, expensesResponse.StatusCode);
        using var expensesJson = JsonDocument.Parse(await expensesResponse.Content.ReadAsStringAsync());
        var expenseItems = expensesJson.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Single(expenseItems);
        Assert.Equal("EXPENSE", expenseItems[0].GetProperty("kind").GetString());
        Assert.Equal(1, expenseItems[0].GetProperty("id").GetInt64());

        var transfersResponse = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed?kind=TRANSFER", client.Session));
        Assert.Equal(HttpStatusCode.OK, transfersResponse.StatusCode);
        using var transfersJson = JsonDocument.Parse(await transfersResponse.Content.ReadAsStringAsync());
        var transferItems = transfersJson.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Single(transferItems);
        Assert.Equal("TRANSFER", transferItems[0].GetProperty("kind").GetString());
        Assert.Equal(10, transferItems[0].GetProperty("id").GetInt64());
        Assert.Equal(1, fixture.Transfers.Calls);
    }

    [Fact]
    public async Task Feed_KindExpenseSkipsTransferReaderAndClosedTripKeepsReadOnlyPermissions()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(ownerId: 2, status: TripStatus.CLOSED);
        await fixture.SeedMemberAsync(1, 5);
        await fixture.QueryExpensesAsync(async db =>
        {
            db.Expenses.AddRange(Expense(1, 2), Expense(2, 5));
            await db.SaveChangesAsync();
            return true;
        });
        fixture.Transfers.Items.Add(new TransferFeedItem(10, 1, 5, 2, new DateOnly(2026, 11, 4), 100, "CONFIRMED", 1, AuthTestFixture.Now, AuthTestFixture.Now));

        using var client = await fixture.CreateAuthorizedClientAsync(2);
        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed?kind=EXPENSE", client.Session));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, fixture.Transfers.Calls);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var items = json.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, items.Length);
        Assert.All(items, item =>
        {
            Assert.False(item.GetProperty("permissions").GetProperty("can_edit").GetBoolean());
            Assert.False(item.GetProperty("permissions").GetProperty("can_delete").GetBoolean());
        });
    }

    [Fact]
    public async Task Feed_PaginatesFilteredKindWithSameDatesAndExactPageMultiple()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(ownerId: 2);
        await fixture.SeedMemberAsync(1, 5);
        await fixture.QueryExpensesAsync(async db =>
        {
            for (var id = 1; id <= 4; id++)
            {
                db.Expenses.Add(Expense(id, 2));
            }
            await db.SaveChangesAsync();
            return true;
        });
        for (var id = 1; id <= 4; id++)
        {
            fixture.Transfers.Items.Add(new TransferFeedItem(id, 1, 5, 2, new DateOnly(2026, 11, 2), 50 * id, "CONFIRMED", 1, AuthTestFixture.Now, AuthTestFixture.Now));
        }

        using var client = await fixture.CreateAuthorizedClientAsync(2);

        var exp1 = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed?limit=2&kind=EXPENSE", client.Session));
        using var exp1Json = JsonDocument.Parse(await exp1.Content.ReadAsStringAsync());
        var exp1Items = exp1Json.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal([4L, 3L], exp1Items.Select(x => x.GetProperty("id").GetInt64()).ToArray());
        var expCursor = exp1Json.RootElement.GetProperty("next_cursor").GetString();
        Assert.NotNull(expCursor);

        var exp2 = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, $"/api/trips/1/feed?limit=2&kind=EXPENSE&cursor={Uri.EscapeDataString(expCursor)}", client.Session));
        using var exp2Json = JsonDocument.Parse(await exp2.Content.ReadAsStringAsync());
        var exp2Items = exp2Json.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal([2L, 1L], exp2Items.Select(x => x.GetProperty("id").GetInt64()).ToArray());
        Assert.Equal(JsonValueKind.Null, exp2Json.RootElement.GetProperty("next_cursor").ValueKind);

        var tr1 = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed?limit=2&kind=TRANSFER", client.Session));
        using var tr1Json = JsonDocument.Parse(await tr1.Content.ReadAsStringAsync());
        var tr1Items = tr1Json.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal([4L, 3L], tr1Items.Select(x => x.GetProperty("id").GetInt64()).ToArray());
        var trCursor = tr1Json.RootElement.GetProperty("next_cursor").GetString();
        Assert.NotNull(trCursor);

        var tr2 = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, $"/api/trips/1/feed?limit=2&kind=TRANSFER&cursor={Uri.EscapeDataString(trCursor)}", client.Session));
        using var tr2Json = JsonDocument.Parse(await tr2.Content.ReadAsStringAsync());
        var tr2Items = tr2Json.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal([2L, 1L], tr2Items.Select(x => x.GetProperty("id").GetInt64()).ToArray());
        Assert.Equal(JsonValueKind.Null, tr2Json.RootElement.GetProperty("next_cursor").ValueKind);
    }

    [Fact]
    public async Task Feed_PaginatesFilteredKindAcrossMixedOperationsWithoutDuplicatesOrGaps()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(ownerId: 2);
        await fixture.SeedMemberAsync(1, 5);
        await fixture.QueryExpensesAsync(async db =>
        {
            for (var id = 1; id <= 5; id++)
            {
                db.Expenses.Add(new ExpenseEntity
                {
                    TripId = 1, AuthorId = 2, PayerId = 2, Title = $"Трата {id}",
                    Date = new DateOnly(2026, 11, id), AmountCents = 100 * id, Version = 1,
                    CreatedAt = AuthTestFixture.Now, UpdatedAt = AuthTestFixture.Now,
                    Splits = [new ExpenseSplitEntity { UserId = 2, ShareAmountCents = 100 * id }]
                });
            }
            await db.SaveChangesAsync();
            return true;
        });
        for (var id = 1; id <= 3; id++)
        {
            fixture.Transfers.Items.Add(new TransferFeedItem(id, 1, 5, 2, new DateOnly(2026, 11, id + 1), 50 * id, "CONFIRMED", 1, AuthTestFixture.Now, AuthTestFixture.Now));
        }

        using var client = await fixture.CreateAuthorizedClientAsync(2);

        var expenseIds = new List<long>();
        string? cursor = null;
        do
        {
            var url = cursor is null
                ? "/api/trips/1/feed?limit=2&kind=EXPENSE"
                : $"/api/trips/1/feed?limit=2&kind=EXPENSE&cursor={Uri.EscapeDataString(cursor)}";
            var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, url, client.Session));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var pageItems = json.RootElement.GetProperty("items").EnumerateArray().ToArray();
            Assert.All(pageItems, item => Assert.Equal("EXPENSE", item.GetProperty("kind").GetString()));
            expenseIds.AddRange(pageItems.Select(item => item.GetProperty("id").GetInt64()));
            cursor = json.RootElement.GetProperty("next_cursor").GetString();
        } while (cursor is not null);
        Assert.Equal([5, 4, 3, 2, 1], expenseIds);

        var transferIds = new List<long>();
        cursor = null;
        do
        {
            var url = cursor is null
                ? "/api/trips/1/feed?limit=2&kind=TRANSFER"
                : $"/api/trips/1/feed?limit=2&kind=TRANSFER&cursor={Uri.EscapeDataString(cursor)}";
            var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, url, client.Session));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var pageItems = json.RootElement.GetProperty("items").EnumerateArray().ToArray();
            Assert.All(pageItems, item => Assert.Equal("TRANSFER", item.GetProperty("kind").GetString()));
            transferIds.AddRange(pageItems.Select(item => item.GetProperty("id").GetInt64()));
            cursor = json.RootElement.GetProperty("next_cursor").GetString();
        } while (cursor is not null);
        Assert.Equal([3, 2, 1], transferIds);
    }

    [Fact]
    public async Task Feed_EmptyFilteredKindReturnsEmptyItemsAndNullCursor()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(ownerId: 2);
        await fixture.QueryExpensesAsync(async db =>
        {
            db.Expenses.Add(Expense(1, 2));
            await db.SaveChangesAsync();
            return true;
        });
        using var client = await fixture.CreateAuthorizedClientAsync(2);
        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed?kind=TRANSFER", client.Session));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(0, json.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("next_cursor").ValueKind);
    }

    [Theory]
    [InlineData("?kind=OTHER")]
    [InlineData("?kind=expense")]
    [InlineData("?kind=ALL")]
    [InlineData("?kind=%20EXPENSE")]
    [InlineData("?kind=")]
    public async Task Feed_InvalidKindReturns400(string query)
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(ownerId: 2);
        using var client = await fixture.CreateAuthorizedClientAsync(2);
        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed" + query, client.Session));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("bad_request", json.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Feed_CursorFromAnotherKindReturns400()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(ownerId: 2);
        await fixture.SeedMemberAsync(1, 5);
        await fixture.QueryExpensesAsync(async db =>
        {
            db.Expenses.AddRange(Expense(1, 2), Expense(2, 2));
            await db.SaveChangesAsync();
            return true;
        });
        for (var id = 1; id <= 2; id++)
        {
            fixture.Transfers.Items.Add(new TransferFeedItem(id, 1, 5, 2, new DateOnly(2026, 11, 2), 50 * id, "CONFIRMED", 1, AuthTestFixture.Now, AuthTestFixture.Now));
        }

        using var client = await fixture.CreateAuthorizedClientAsync(2);

        var expFirst = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed?limit=1&kind=EXPENSE", client.Session));
        using var expJson = JsonDocument.Parse(await expFirst.Content.ReadAsStringAsync());
        var expCursor = expJson.RootElement.GetProperty("next_cursor").GetString();
        Assert.NotNull(expCursor);

        var mismatchedTransfer = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, $"/api/trips/1/feed?kind=TRANSFER&cursor={Uri.EscapeDataString(expCursor)}", client.Session));
        Assert.Equal(HttpStatusCode.BadRequest, mismatchedTransfer.StatusCode);

        var mismatchedAll = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, $"/api/trips/1/feed?cursor={Uri.EscapeDataString(expCursor)}", client.Session));
        Assert.Equal(HttpStatusCode.BadRequest, mismatchedAll.StatusCode);

        var trFirst = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed?limit=1&kind=TRANSFER", client.Session));
        using var trJson = JsonDocument.Parse(await trFirst.Content.ReadAsStringAsync());
        var trCursor = trJson.RootElement.GetProperty("next_cursor").GetString();
        Assert.NotNull(trCursor);

        var trToExp = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, $"/api/trips/1/feed?kind=EXPENSE&cursor={Uri.EscapeDataString(trCursor)}", client.Session));
        Assert.Equal(HttpStatusCode.BadRequest, trToExp.StatusCode);

        var trToAll = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, $"/api/trips/1/feed?cursor={Uri.EscapeDataString(trCursor)}", client.Session));
        Assert.Equal(HttpStatusCode.BadRequest, trToAll.StatusCode);

        var allFirst = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed?limit=1", client.Session));
        using var allJson = JsonDocument.Parse(await allFirst.Content.ReadAsStringAsync());
        var allCursor = allJson.RootElement.GetProperty("next_cursor").GetString();
        Assert.NotNull(allCursor);

        var allToExp = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, $"/api/trips/1/feed?kind=EXPENSE&cursor={Uri.EscapeDataString(allCursor)}", client.Session));
        Assert.Equal(HttpStatusCode.BadRequest, allToExp.StatusCode);

        var allToTr = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, $"/api/trips/1/feed?kind=TRANSFER&cursor={Uri.EscapeDataString(allCursor)}", client.Session));
        Assert.Equal(HttpStatusCode.BadRequest, allToTr.StatusCode);
    }

    [Fact]
    public async Task Feed_FilteredNonMemberAndAnonymousKeepAccessChecks()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(ownerId: 2);
        await fixture.SeedUserAsync(20);

        using var anonymous = fixture.CreateApiClient();
        var unauthExp = await anonymous.GetAsync("/api/trips/1/feed?kind=EXPENSE");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthExp.StatusCode);
        var unauthTr = await anonymous.GetAsync("/api/trips/1/feed?kind=TRANSFER");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthTr.StatusCode);

        using var nonMember = await fixture.CreateAuthorizedClientAsync(20);
        var forbiddenExp = await nonMember.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed?kind=EXPENSE", nonMember.Session));
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenExp.StatusCode);
        var forbiddenTr = await nonMember.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed?kind=TRANSFER", nonMember.Session));
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenTr.StatusCode);

        using var owner = await fixture.CreateAuthorizedClientAsync(2);
        var missingTrip = await owner.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips/999/feed?kind=TRANSFER", owner.Session));
        Assert.Equal(HttpStatusCode.NotFound, missingTrip.StatusCode);
    }

    private static ExpenseEntity Expense(long id, long authorId) => new()
    {
        TripId = 1, AuthorId = authorId, PayerId = 2, Title = $"Трата {id}", Date = new DateOnly(2026, 11, 2),
        AmountCents = 100, Version = 1, CreatedAt = AuthTestFixture.Now, UpdatedAt = AuthTestFixture.Now,
        Splits = [new ExpenseSplitEntity { UserId = 2, ShareAmountCents = 100 }]
    };
}
