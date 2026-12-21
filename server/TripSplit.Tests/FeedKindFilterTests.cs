using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TripSplit.Domain.Expenses;
using TripSplit.Domain.Trips;
using TripSplit.Infrastructure.Expenses;
using TripSplit.Infrastructure.Trips;
using Xunit;

namespace TripSplit.Tests;

public sealed class FeedKindFilterTests
{
    [Fact]
    public async Task P1_KindFilterSeparatesExpensesAndTransfersAndExcludesDeleted()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(id: 1, ownerId: 2);
        await fixture.SeedMemberAsync(1, 5);

        long active1Id = 0;
        long active2Id = 0;
        long deletedId = 0;
        await fixture.QueryExpensesAsync(async db =>
        {
            var e1 = CreateExpense(1, 2, "Активная 1", new DateOnly(2026, 11, 2));
            var e2 = CreateExpense(1, 2, "Активная 2", new DateOnly(2026, 11, 3));
            var deleted = CreateExpense(1, 2, "Удалённая", new DateOnly(2026, 11, 4), AuthTestFixture.Now);
            db.Expenses.AddRange(e1, e2, deleted);
            await db.SaveChangesAsync();
            active1Id = e1.Id;
            active2Id = e2.Id;
            deletedId = deleted.Id;
            return true;
        });

        fixture.Transfers.Items.AddRange([
            new TransferFeedItem(101, 1, 2, 5, new DateOnly(2026, 11, 2), 500, "PENDING", 1, AuthTestFixture.Now, AuthTestFixture.Now),
            new TransferFeedItem(102, 1, 5, 2, new DateOnly(2026, 11, 5), 700, "CONFIRMED", 1, AuthTestFixture.Now, AuthTestFixture.Now)
        ]);

        using var client = await fixture.CreateAuthorizedClientAsync(2);

        using var expenseDoc = await GetFeedJsonAsync(client, "/api/trips/1/feed?kind=EXPENSE");
        var expenseItems = expenseDoc.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, expenseItems.Length);
        Assert.All(expenseItems, item => Assert.Equal("EXPENSE", item.GetProperty("kind").GetString()));
        var expenseIds = expenseItems.Select(item => item.GetProperty("id").GetInt64()).ToHashSet();
        Assert.Equal([active1Id, active2Id], expenseIds);
        Assert.DoesNotContain(deletedId, expenseIds);

        using var transferDoc = await GetFeedJsonAsync(client, "/api/trips/1/feed?kind=TRANSFER");
        var transferItems = transferDoc.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, transferItems.Length);
        Assert.All(transferItems, item => Assert.Equal("TRANSFER", item.GetProperty("kind").GetString()));
        var transferIds = transferItems.Select(item => item.GetProperty("id").GetInt64()).ToHashSet();
        Assert.Equal([101L, 102L], transferIds);

        using var allDoc = await GetFeedJsonAsync(client, "/api/trips/1/feed");
        var allItems = allDoc.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(4, allItems.Length);
        Assert.Equal(2, allItems.Count(item => item.GetProperty("kind").GetString() == "EXPENSE"));
        Assert.Equal(2, allItems.Count(item => item.GetProperty("kind").GetString() == "TRANSFER"));
        Assert.DoesNotContain(allItems, item =>
            item.GetProperty("kind").GetString() == "EXPENSE" && item.GetProperty("id").GetInt64() == deletedId);
    }

    [Fact]
    public async Task P1_KindExpenseDoesNotQueryTransferReader()
    {
        var reader = new CountingTransferFeedReader([
            new TransferFeedItem(101, 1, 2, 5, new DateOnly(2026, 11, 2), 500, "PENDING", 1, AuthTestFixture.Now, AuthTestFixture.Now)
        ]);
        using var baseFixture = new TripsTestFixture();
        using var factory = baseFixture.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<ITransferFeedReader>();
            services.AddSingleton<ITransferFeedReader>(reader);
        }));

        await baseFixture.SeedTripAsync(id: 1, ownerId: 2);
        await baseFixture.SeedMemberAsync(1, 5);
        await baseFixture.QueryExpensesAsync(async db =>
        {
            db.Expenses.Add(CreateExpense(1, 2, "Только трата", new DateOnly(2026, 11, 2)));
            await db.SaveChangesAsync();
            return true;
        });

        var (session, csrf) = await baseFixture.SeedSessionAsync(2);
        using var rawClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false,
            BaseAddress = new Uri("https://localhost")
        });
        using var client = new AuthorizedApiClient(rawClient, session, csrf);

        using var expenseDoc = await GetFeedJsonAsync(client, "/api/trips/1/feed?kind=EXPENSE");
        var items = expenseDoc.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Single(items);
        Assert.Equal("EXPENSE", items[0].GetProperty("kind").GetString());
        Assert.Equal(0, reader.Calls);
    }

    [Fact]
    public async Task P2_PaginatesFilteredFeedWithLimit2AcrossMixedOperations()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(id: 1, ownerId: 2);
        await fixture.SeedMemberAsync(1, 5);

        var expectedExpenseIds = new List<long>();
        await fixture.QueryExpensesAsync(async db =>
        {
            var e1 = CreateExpense(1, 2, "Т1", new DateOnly(2026, 11, 4));
            var e2 = CreateExpense(1, 2, "Т2", new DateOnly(2026, 11, 5));
            var e3 = CreateExpense(1, 2, "Т3", new DateOnly(2026, 11, 5));
            var e4 = CreateExpense(1, 2, "Т4", new DateOnly(2026, 11, 5));
            var e5 = CreateExpense(1, 2, "Т5", new DateOnly(2026, 11, 6));
            var deleted = CreateExpense(1, 2, "Т6", new DateOnly(2026, 11, 6), AuthTestFixture.Now);
            db.Expenses.AddRange(e1, e2, e3, e4, e5, deleted);
            await db.SaveChangesAsync();
            expectedExpenseIds.AddRange([e1.Id, e2.Id, e3.Id, e4.Id, e5.Id]);
            return true;
        });

        fixture.Transfers.Items.AddRange([
            new TransferFeedItem(10, 1, 2, 5, new DateOnly(2026, 11, 4), 100, "PENDING", 1, AuthTestFixture.Now, AuthTestFixture.Now),
            new TransferFeedItem(20, 1, 2, 5, new DateOnly(2026, 11, 5), 200, "PENDING", 1, AuthTestFixture.Now, AuthTestFixture.Now),
            new TransferFeedItem(30, 1, 5, 2, new DateOnly(2026, 11, 5), 300, "CONFIRMED", 1, AuthTestFixture.Now, AuthTestFixture.Now),
            new TransferFeedItem(40, 1, 5, 2, new DateOnly(2026, 11, 5), 400, "REJECTED", 1, AuthTestFixture.Now, AuthTestFixture.Now),
            new TransferFeedItem(50, 1, 2, 5, new DateOnly(2026, 11, 6), 500, "PENDING", 1, AuthTestFixture.Now, AuthTestFixture.Now)
        ]);

        using var client = await fixture.CreateAuthorizedClientAsync(2);

        var expensePages = await CollectAllPagesAsync(client, "/api/trips/1/feed", "EXPENSE", 2);
        Assert.Equal([2, 2, 1], expensePages.PageSizes);
        Assert.All(expensePages.Items, item => Assert.Equal("EXPENSE", item.Kind));
        Assert.Equal(expectedExpenseIds.OrderBy(x => x), expensePages.Items.Select(x => x.Id).OrderBy(x => x));
        AssertDescendingOrder(expensePages.Items);

        var transferPages = await CollectAllPagesAsync(client, "/api/trips/1/feed", "TRANSFER", 2);
        Assert.Equal([2, 2, 1], transferPages.PageSizes);
        Assert.All(transferPages.Items, item => Assert.Equal("TRANSFER", item.Kind));
        Assert.Equal([10L, 20L, 30L, 40L, 50L], transferPages.Items.Select(x => x.Id).OrderBy(x => x));
        AssertDescendingOrder(transferPages.Items);

        var allPages = await CollectAllPagesAsync(client, "/api/trips/1/feed", null, 2);
        Assert.Equal([2, 2, 2, 2, 2], allPages.PageSizes);
        Assert.Equal(10, allPages.Items.Select(x => (x.Kind, x.Id)).Distinct().Count());
        AssertDescendingOrder(allPages.Items);
    }

    [Fact]
    public async Task P2_SameDateTieBreaksByIdDescendingWhenFiltered()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(id: 1, ownerId: 2);
        await fixture.SeedMemberAsync(1, 5);

        long id1 = 0;
        long id2 = 0;
        long id3 = 0;
        await fixture.QueryExpensesAsync(async db =>
        {
            var e1 = CreateExpense(1, 2, "А", new DateOnly(2026, 11, 5));
            var e2 = CreateExpense(1, 2, "Б", new DateOnly(2026, 11, 5));
            var e3 = CreateExpense(1, 2, "В", new DateOnly(2026, 11, 5));
            db.Expenses.AddRange(e1, e2, e3);
            await db.SaveChangesAsync();
            var ids = new[] { e1.Id, e2.Id, e3.Id }.OrderBy(x => x).ToArray();
            id1 = ids[0];
            id2 = ids[1];
            id3 = ids[2];
            return true;
        });

        fixture.Transfers.Items.AddRange([
            new TransferFeedItem(101, 1, 2, 5, new DateOnly(2026, 11, 5), 100, "PENDING", 1, AuthTestFixture.Now, AuthTestFixture.Now),
            new TransferFeedItem(102, 1, 2, 5, new DateOnly(2026, 11, 5), 200, "PENDING", 1, AuthTestFixture.Now, AuthTestFixture.Now),
            new TransferFeedItem(103, 1, 5, 2, new DateOnly(2026, 11, 5), 300, "CONFIRMED", 1, AuthTestFixture.Now, AuthTestFixture.Now)
        ]);

        using var client = await fixture.CreateAuthorizedClientAsync(2);

        var expenseResult = await CollectAllPagesAsync(client, "/api/trips/1/feed", "EXPENSE", 2);
        Assert.Equal([id3, id2, id1], expenseResult.Items.Select(x => x.Id));

        var transferResult = await CollectAllPagesAsync(client, "/api/trips/1/feed", "TRANSFER", 2);
        Assert.Equal([103L, 102L, 101L], transferResult.Items.Select(x => x.Id));
    }

    [Fact]
    public async Task P2_ExactCountMatchingLimitReturnsNullNextCursor()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(id: 1, ownerId: 2);
        await fixture.SeedMemberAsync(1, 5);

        await fixture.QueryExpensesAsync(async db =>
        {
            db.Expenses.AddRange(
                CreateExpense(1, 2, "Т1", new DateOnly(2026, 11, 2)),
                CreateExpense(1, 2, "Т2", new DateOnly(2026, 11, 3)));
            await db.SaveChangesAsync();
            return true;
        });

        fixture.Transfers.Items.AddRange([
            new TransferFeedItem(11, 1, 2, 5, new DateOnly(2026, 11, 2), 100, "PENDING", 1, AuthTestFixture.Now, AuthTestFixture.Now),
            new TransferFeedItem(12, 1, 5, 2, new DateOnly(2026, 11, 3), 200, "PENDING", 1, AuthTestFixture.Now, AuthTestFixture.Now)
        ]);

        using var client = await fixture.CreateAuthorizedClientAsync(2);

        using var expDoc = await GetFeedJsonAsync(client, "/api/trips/1/feed?kind=EXPENSE&limit=2");
        Assert.Equal(2, expDoc.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, expDoc.RootElement.GetProperty("next_cursor").ValueKind);

        using var trDoc = await GetFeedJsonAsync(client, "/api/trips/1/feed?kind=TRANSFER&limit=2");
        Assert.Equal(2, trDoc.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, trDoc.RootElement.GetProperty("next_cursor").ValueKind);

        using var allDoc = await GetFeedJsonAsync(client, "/api/trips/1/feed?limit=4");
        Assert.Equal(4, allDoc.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, allDoc.RootElement.GetProperty("next_cursor").ValueKind);
    }

    [Fact]
    public async Task P3_EmptySelectedKindReturnsEmptyListWhenOtherKindExists()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(id: 1, ownerId: 2);
        await fixture.SeedMemberAsync(1, 5);
        await fixture.SeedTripAsync(id: 2, ownerId: 2);
        await fixture.SeedMemberAsync(2, 5);
        await fixture.SeedTripAsync(id: 3, ownerId: 2);
        await fixture.SeedMemberAsync(3, 5);

        fixture.Transfers.Items.Add(
            new TransferFeedItem(1, 1, 2, 5, new DateOnly(2026, 11, 2), 500, "PENDING", 1, AuthTestFixture.Now, AuthTestFixture.Now));

        await fixture.QueryExpensesAsync(async db =>
        {
            db.Expenses.Add(CreateExpense(2, 2, "Только трата", new DateOnly(2026, 11, 2)));
            db.Expenses.Add(CreateExpense(3, 2, "Удалённая трата", new DateOnly(2026, 11, 2), AuthTestFixture.Now));
            await db.SaveChangesAsync();
            return true;
        });

        fixture.Transfers.Items.Add(
            new TransferFeedItem(2, 3, 2, 5, new DateOnly(2026, 11, 2), 500, "PENDING", 1, AuthTestFixture.Now, AuthTestFixture.Now));

        using var client = await fixture.CreateAuthorizedClientAsync(2);

        using var trip1Expenses = await GetFeedJsonAsync(client, "/api/trips/1/feed?kind=EXPENSE");
        Assert.Equal(0, trip1Expenses.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, trip1Expenses.RootElement.GetProperty("next_cursor").ValueKind);

        using var trip2Transfers = await GetFeedJsonAsync(client, "/api/trips/2/feed?kind=TRANSFER");
        Assert.Equal(0, trip2Transfers.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, trip2Transfers.RootElement.GetProperty("next_cursor").ValueKind);

        using var trip3Expenses = await GetFeedJsonAsync(client, "/api/trips/3/feed?kind=EXPENSE");
        Assert.Equal(0, trip3Expenses.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, trip3Expenses.RootElement.GetProperty("next_cursor").ValueKind);
    }

    [Theory]
    [InlineData("?kind=OTHER")]
    [InlineData("?kind=expense")]
    [InlineData("?kind=ALL")]
    [InlineData("?kind=%20EXPENSE")]
    [InlineData("?kind=")]
    public async Task P4_InvalidKindReturns400BadRequest(string query)
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(id: 1, ownerId: 2);
        using var client = await fixture.CreateAuthorizedClientAsync(2);

        var response = await client.Client.SendAsync(
            TripsTestFixture.Request(HttpMethod.Get, "/api/trips/1/feed" + query, client.Session));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("bad_request", json.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task P4_CrossKindCursorsReturn400BadRequest()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(id: 1, ownerId: 2);
        await fixture.SeedMemberAsync(1, 5);

        await fixture.QueryExpensesAsync(async db =>
        {
            db.Expenses.AddRange(
                CreateExpense(1, 2, "Т1", new DateOnly(2026, 11, 2)),
                CreateExpense(1, 2, "Т2", new DateOnly(2026, 11, 3)));
            await db.SaveChangesAsync();
            return true;
        });

        fixture.Transfers.Items.AddRange([
            new TransferFeedItem(10, 1, 2, 5, new DateOnly(2026, 11, 2), 100, "PENDING", 1, AuthTestFixture.Now, AuthTestFixture.Now),
            new TransferFeedItem(11, 1, 5, 2, new DateOnly(2026, 11, 3), 200, "PENDING", 1, AuthTestFixture.Now, AuthTestFixture.Now)
        ]);

        using var client = await fixture.CreateAuthorizedClientAsync(2);

        var expenseCursor = await GetNextCursorAsync(client, "/api/trips/1/feed?kind=EXPENSE&limit=1");
        var transferCursor = await GetNextCursorAsync(client, "/api/trips/1/feed?kind=TRANSFER&limit=1");
        var allCursor = await GetNextCursorAsync(client, "/api/trips/1/feed?limit=1");

        var pairs = new[]
        {
            $"/api/trips/1/feed?kind=TRANSFER&cursor={Uri.EscapeDataString(expenseCursor)}",
            $"/api/trips/1/feed?cursor={Uri.EscapeDataString(expenseCursor)}",
            $"/api/trips/1/feed?kind=EXPENSE&cursor={Uri.EscapeDataString(transferCursor)}",
            $"/api/trips/1/feed?cursor={Uri.EscapeDataString(transferCursor)}",
            $"/api/trips/1/feed?kind=EXPENSE&cursor={Uri.EscapeDataString(allCursor)}",
            $"/api/trips/1/feed?kind=TRANSFER&cursor={Uri.EscapeDataString(allCursor)}"
        };

        foreach (var path in pairs)
        {
            var response = await client.Client.SendAsync(
                TripsTestFixture.Request(HttpMethod.Get, path, client.Session));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("bad_request", json.RootElement.GetProperty("error").GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task P5_AccessControlAndClosedTripPermissionsForFilteredFeed()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(id: 1, ownerId: 2, status: TripStatus.ACTIVE);
        await fixture.SeedMemberAsync(1, 5);
        await fixture.SeedTripAsync(id: 2, ownerId: 2, status: TripStatus.CLOSED);
        await fixture.SeedMemberAsync(2, 5);
        await fixture.SeedUserAsync(20);

        await fixture.QueryExpensesAsync(async db =>
        {
            db.Expenses.AddRange(
                CreateExpense(1, 2, "Активная", new DateOnly(2026, 11, 2)),
                CreateExpense(2, 2, "Закрытая", new DateOnly(2026, 11, 2)));
            await db.SaveChangesAsync();
            return true;
        });

        fixture.Transfers.Items.AddRange([
            new TransferFeedItem(1, 1, 2, 5, new DateOnly(2026, 11, 2), 100, "PENDING", 1, AuthTestFixture.Now, AuthTestFixture.Now),
            new TransferFeedItem(2, 2, 2, 5, new DateOnly(2026, 11, 2), 100, "CONFIRMED", 1, AuthTestFixture.Now, AuthTestFixture.Now)
        ]);

        using var anonymous = fixture.CreateApiClient();
        using var nonMember = await fixture.CreateAuthorizedClientAsync(20);
        using var member = await fixture.CreateAuthorizedClientAsync(2);
        using var otherMember = await fixture.CreateAuthorizedClientAsync(5);

        foreach (var kind in new[] { "EXPENSE", "TRANSFER" })
        {
            var unauth = await anonymous.SendAsync(
                TripsTestFixture.Request(HttpMethod.Get, $"/api/trips/1/feed?kind={kind}"));
            Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

            var forbidden = await nonMember.Client.SendAsync(
                TripsTestFixture.Request(HttpMethod.Get, $"/api/trips/1/feed?kind={kind}", nonMember.Session));
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

            var notFound = await member.Client.SendAsync(
                TripsTestFixture.Request(HttpMethod.Get, $"/api/trips/999/feed?kind={kind}", member.Session));
            Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);

            using var activeAuthorDoc = await GetFeedJsonAsync(member, $"/api/trips/1/feed?kind={kind}");
            var activeAuthorItems = activeAuthorDoc.RootElement.GetProperty("items").EnumerateArray().ToArray();
            Assert.Single(activeAuthorItems);
            var activeAuthorPerms = activeAuthorItems[0].GetProperty("permissions");
            Assert.True(activeAuthorPerms.GetProperty("can_edit").GetBoolean());
            Assert.True(activeAuthorPerms.GetProperty("can_delete").GetBoolean());

            using var activeOtherDoc = await GetFeedJsonAsync(otherMember, $"/api/trips/1/feed?kind={kind}");
            var activeOtherItems = activeOtherDoc.RootElement.GetProperty("items").EnumerateArray().ToArray();
            Assert.Single(activeOtherItems);
            var activeOtherPerms = activeOtherItems[0].GetProperty("permissions");
            Assert.False(activeOtherPerms.GetProperty("can_edit").GetBoolean());
            Assert.False(activeOtherPerms.GetProperty("can_delete").GetBoolean());

            using var closedDoc = await GetFeedJsonAsync(member, $"/api/trips/2/feed?kind={kind}");
            var items = closedDoc.RootElement.GetProperty("items").EnumerateArray().ToArray();
            Assert.Single(items);
            var permissions = items[0].GetProperty("permissions");
            Assert.False(permissions.GetProperty("can_edit").GetBoolean());
            Assert.False(permissions.GetProperty("can_delete").GetBoolean());
        }
    }

    private static ExpenseEntity CreateExpense(
        long tripId,
        long authorId,
        string title,
        DateOnly date,
        DateTimeOffset? deletedAt = null) => new()
    {
        TripId = tripId,
        AuthorId = authorId,
        PayerId = authorId,
        Title = title,
        Date = date,
        AmountCents = 100,
        Version = 1,
        CreatedAt = AuthTestFixture.Now,
        UpdatedAt = AuthTestFixture.Now,
        DeletedAt = deletedAt,
        Splits = [new ExpenseSplitEntity { UserId = authorId, ShareAmountCents = 100 }]
    };

    private static async Task<JsonDocument> GetFeedJsonAsync(AuthorizedApiClient client, string path)
    {
        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, path, client.Session));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static async Task<string> GetNextCursorAsync(AuthorizedApiClient client, string path)
    {
        using var doc = await GetFeedJsonAsync(client, path);
        var cursor = doc.RootElement.GetProperty("next_cursor").GetString();
        Assert.NotNull(cursor);
        return cursor!;
    }

    private static async Task<(List<FeedItemRecord> Items, List<int> PageSizes)> CollectAllPagesAsync(
        AuthorizedApiClient client,
        string basePath,
        string? kind,
        int limit)
    {
        var allItems = new List<FeedItemRecord>();
        var pageSizes = new List<int>();
        string? cursor = null;

        do
        {
            var query = new List<string> { $"limit={limit}" };
            if (kind is not null)
            {
                query.Add($"kind={kind}");
            }
            if (cursor is not null)
            {
                query.Add($"cursor={Uri.EscapeDataString(cursor)}");
            }

            using var doc = await GetFeedJsonAsync(client, $"{basePath}?{string.Join("&", query)}");
            var items = doc.RootElement.GetProperty("items").EnumerateArray().ToArray();
            pageSizes.Add(items.Length);
            foreach (var item in items)
            {
                allItems.Add(new FeedItemRecord(
                    item.GetProperty("kind").GetString()!,
                    item.GetProperty("id").GetInt64(),
                    DateOnly.Parse(item.GetProperty("date").GetString()!)));
            }

            var nextCursorElement = doc.RootElement.GetProperty("next_cursor");
            cursor = nextCursorElement.ValueKind == JsonValueKind.Null ? null : nextCursorElement.GetString();
        }
        while (cursor is not null);

        return (allItems, pageSizes);
    }

    private static void AssertDescendingOrder(IReadOnlyList<FeedItemRecord> items)
    {
        for (var i = 1; i < items.Count; i++)
        {
            var prev = items[i - 1];
            var curr = items[i];
            Assert.True(
                prev.Date > curr.Date || (prev.Date == curr.Date && prev.Id > curr.Id),
                $"Expected descending order at index {i}: ({prev.Date}, {prev.Id}) before ({curr.Date}, {curr.Id})");
        }
    }

    private sealed record FeedItemRecord(string Kind, long Id, DateOnly Date);

    private sealed class CountingTransferFeedReader(IReadOnlyList<TransferFeedItem> items) : ITransferFeedReader
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<TransferFeedItem>> ListAsync(long tripId, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<TransferFeedItem>>(items.Where(item => item.TripId == tripId).ToArray());
        }

        public Task<IReadOnlyList<TransferFeedItem>> ListPageAsync(
            long tripId,
            DateOnly? beforeDate,
            long? beforeId,
            bool inclusiveBoundary,
            int limit,
            CancellationToken ct)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<TransferFeedItem>>(
                items.Where(item => item.TripId == tripId).Take(limit).ToArray());
        }
    }
}
