using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TripSplit.Domain.Trips;
using TripSplit.Infrastructure.Trips;
using Xunit;

namespace TripSplit.Tests;

public sealed class TripsTests
{
    [Fact]
    public async Task B01_ListTripsOrdersByJoinedAtAndExcludesOtherUsers()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(id: 1, ownerId: 1);
        await fixture.SeedTripAsync(id: 2, ownerId: 2);
        await fixture.SeedTripAsync(id: 3, ownerId: 3);
        await fixture.SeedTripAsync(id: 4, ownerId: 4);
        await fixture.SeedMemberAsync(2, 10, joinedAt: new DateTimeOffset(2026, 10, 15, 0, 0, 0, TimeSpan.Zero));
        await fixture.SeedMemberAsync(3, 10, joinedAt: new DateTimeOffset(2026, 10, 10, 0, 0, 0, TimeSpan.Zero));
        await fixture.SeedMemberAsync(1, 10, joinedAt: new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero));
        using var client = await fixture.CreateAuthorizedClientAsync(10);

        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Get, "/api/trips", client.Session));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await ReadJsonAsync(response)).GetProperty("items");
        Assert.Equal(new[] { 2, 3, 1 }, items.EnumerateArray().Select(item => item.GetProperty("id").GetInt32()).ToArray());
    }

    [Fact]
    public async Task B02_CreateTripTrimsTitleAndCreatesSingleActiveOwner()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedUserAsync(10);
        using var client = await fixture.CreateAuthorizedClientAsync(10);

        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Post, "/api/trips", client.Session, client.Csrf, new
        {
            title = "  Кавказ 2026  ",
            start_date = "2026-11-01",
            end_date = "2026-11-10",
            currency = "RUB"
        }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJsonAsync(response);
        Assert.Equal("Кавказ 2026", json.GetProperty("title").GetString());
        Assert.Equal("RUB", json.GetProperty("currency").GetString());
        var trip = await fixture.QueryTripsAsync(db => db.Trips.Include(item => item.Members).SingleAsync());
        Assert.Equal("Кавказ 2026", trip.Title);
        var owner = Assert.Single(trip.Members);
        Assert.Equal(10, owner.UserId);
        Assert.Equal(TripRole.OWNER, owner.Role);
        Assert.Equal(TripMemberStatus.ACTIVE, owner.Status);
    }

    [Theory]
    [InlineData("", "2026-11-01", "2026-11-10", "RUB")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", "2026-11-01", "2026-11-10", "RUB")]
    [InlineData("Кавказ", "2026-11-10", "2026-11-01", "RUB")]
    [InlineData("Кавказ", "2026-11-01", "2026-11-10", "GBP")]
    [InlineData("Кавказ", "01.11.2026", "2026-11-10", "RUB")]
    public async Task B03_CreateTripRejectsInvalidFieldsWithoutRecords(string title, string start, string end, string currency)
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedUserAsync(10);
        using var client = await fixture.CreateAuthorizedClientAsync(10);

        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Post, "/api/trips", client.Session, client.Csrf, new
        {
            title,
            start_date = start,
            end_date = end,
            currency
        }));

        await AssertErrorAsync(response, HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.Equal(0, await fixture.QueryTripsAsync(db => db.Trips.CountAsync()));
        Assert.Equal(0, await fixture.QueryTripsAsync(db => db.TripMembers.CountAsync()));
    }

    [Fact]
    public async Task B04_OwnerCanExpandTripAroundExistingOperations()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        fixture.Operations.Dates = new(new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 5));
        using var client = await fixture.CreateAuthorizedClientAsync();

        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Put, "/api/trips/1", client.Session, client.Csrf, new
        {
            title = "Большой Кавказ",
            start_date = "2026-11-03",
            end_date = "2026-11-15"
        }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var trip = await fixture.QueryTripsAsync(db => db.Trips.SingleAsync());
        Assert.Equal("Большой Кавказ", trip.Title);
        Assert.Equal(new DateOnly(2026, 11, 3), trip.StartDate);
        Assert.Equal(new DateOnly(2026, 11, 15), trip.EndDate);
        Assert.Equal("RUB", trip.Currency);
    }

    [Theory]
    [InlineData("2026-11-06", "2026-11-15")]
    [InlineData("2026-11-01", "2026-11-04")]
    public async Task B05_UpdateRejectsIntervalExcludingExistingOperations(string start, string end)
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        fixture.Operations.Dates = new(new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 5));
        using var client = await fixture.CreateAuthorizedClientAsync();

        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Put, "/api/trips/1", client.Session, client.Csrf, new
        {
            title = "Кавказ 2026",
            start_date = start,
            end_date = end
        }));

        await AssertErrorAsync(response, HttpStatusCode.UnprocessableEntity, "validation_failed");
        var trip = await fixture.QueryTripsAsync(db => db.Trips.SingleAsync());
        Assert.Equal(new DateOnly(2026, 11, 1), trip.StartDate);
        Assert.Equal(new DateOnly(2026, 11, 10), trip.EndDate);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(99)]
    public async Task B06_MemberAndOutsiderCannotUpdateTrip(long userId)
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        if (userId == 2)
        {
            await fixture.SeedMemberAsync(1, userId);
        }
        else
        {
            await fixture.SeedUserAsync(userId);
        }

        using var client = await fixture.CreateAuthorizedClientAsync(userId);
        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Put, "/api/trips/1", client.Session, client.Csrf, new
        {
            title = "Изменено",
            start_date = "2026-11-01",
            end_date = "2026-11-10"
        }));

        await AssertErrorAsync(response, HttpStatusCode.Forbidden, "forbidden");
        Assert.Equal("Кавказ 2026", (await fixture.QueryTripsAsync(db => db.Trips.SingleAsync())).Title);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task B07_UpdateAlwaysRejectsCurrency(bool hasOperations)
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        if (hasOperations)
        {
            fixture.Operations.Dates = new(new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 5));
        }

        using var client = await fixture.CreateAuthorizedClientAsync();
        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Put, "/api/trips/1", client.Session, client.Csrf, new
        {
            title = "Кавказ 2026",
            start_date = "2026-11-01",
            end_date = "2026-11-10",
            currency = "USD"
        }));

        await AssertErrorAsync(response, HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.Equal("RUB", (await fixture.QueryTripsAsync(db => db.Trips.SingleAsync())).Currency);
    }

    [Fact]
    public async Task B08_InviteRotationRevokesOldTokenAndStoresOnlyHashes()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        using var client = await fixture.CreateAuthorizedClientAsync();

        var first = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Post, "/api/trips/1/invites", client.Session, client.Csrf));
        var second = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Post, "/api/trips/1/invites", client.Session, client.Csrf));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var firstJson = await ReadJsonAsync(first);
        var secondJson = await ReadJsonAsync(second);
        var firstUrl = firstJson.GetProperty("invite_url").GetString()!;
        var secondUrl = secondJson.GetProperty("invite_url").GetString()!;
        Assert.NotEqual(firstUrl, secondUrl);
        Assert.Equal(AuthTestFixture.Now.AddDays(30), firstJson.GetProperty("expires_at").GetDateTimeOffset());
        Assert.Equal(AuthTestFixture.Now.AddDays(30), secondJson.GetProperty("expires_at").GetDateTimeOffset());
        var invites = await fixture.QueryTripsAsync(db => db.TripInvites.OrderBy(invite => invite.Id).ToListAsync());
        Assert.Equal(2, invites.Count);
        Assert.Equal(TripInviteStatus.REVOKED, invites[0].Status);
        Assert.Equal(TripInviteStatus.ACTIVE, invites[1].Status);
        Assert.DoesNotContain(invites, invite => invite.TokenHash.Contains("test-invite"));
        Assert.Equal(AuthTestFixture.HashToken("test-invite-one"), invites[0].TokenHash);
        Assert.Equal(AuthTestFixture.HashToken("test-invite-two"), invites[1].TokenHash);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(99)]
    public async Task B09_OnlyOwnerCanIssueInvite(long userId)
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        if (userId == 2)
        {
            await fixture.SeedMemberAsync(1, userId);
        }
        else
        {
            await fixture.SeedUserAsync(userId);
        }

        using var client = await fixture.CreateAuthorizedClientAsync(userId);
        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Post, "/api/trips/1/invites", client.Session, client.Csrf));

        await AssertErrorAsync(response, HttpStatusCode.Forbidden, "forbidden");
        Assert.Equal(0, await fixture.QueryTripsAsync(db => db.TripInvites.CountAsync()));
    }

    [Fact]
    public async Task B10_ValidInviteAddsActiveMember()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        await fixture.SeedInviteAsync("valid-token");
        await fixture.SeedUserAsync(15);
        using var client = await fixture.CreateAuthorizedClientAsync(15);

        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Post, "/api/invites/valid-token/join", client.Session, client.Csrf));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJsonAsync(response);
        Assert.Equal(1, json.GetProperty("trip_id").GetInt64());
        Assert.False(json.GetProperty("already_member").GetBoolean());
        var member = await fixture.QueryTripsAsync(db => db.TripMembers.SingleAsync(item => item.TripId == 1 && item.UserId == 15));
        Assert.Equal(TripRole.MEMBER, member.Role);
        Assert.Equal(TripMemberStatus.ACTIVE, member.Status);
    }

    [Fact]
    public async Task B11_RepeatedJoinIsIdempotentAndFiftyFirstMemberGets409()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        await fixture.SeedInviteAsync("valid-token");
        await fixture.SeedUserAsync(15);
        using var client = await fixture.CreateAuthorizedClientAsync(15);
        var first = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Post, "/api/invites/valid-token/join", client.Session, client.Csrf));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var second = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Post, "/api/invites/valid-token/join", client.Session, client.Csrf));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.True((await ReadJsonAsync(second)).GetProperty("already_member").GetBoolean());
        Assert.Equal(1, await fixture.QueryTripsAsync(db => db.TripMembers.CountAsync(item => item.UserId == 15)));

        using var fullFixture = new TripsTestFixture();
        await fullFixture.SeedTripAsync();
        for (var userId = 2; userId <= 50; userId++)
        {
            await fullFixture.SeedMemberAsync(1, userId);
        }

        await fullFixture.SeedInviteAsync("full-token");
        await fullFixture.SeedUserAsync(51);
        using var fullClient = await fullFixture.CreateAuthorizedClientAsync(51);
        var fullResponse = await fullClient.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Post, "/api/invites/full-token/join", fullClient.Session, fullClient.Csrf));
        await AssertErrorAsync(fullResponse, HttpStatusCode.Conflict, "conflict");
        Assert.Equal(0, await fullFixture.QueryTripsAsync(db => db.TripMembers.CountAsync(item => item.UserId == 51)));
    }

    [Fact]
    public async Task B12_GuestGetsInviteCookieAndJoinsAfterVerifyCode()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        await fixture.SeedInviteAsync("valid-token");
        using var client = fixture.CreateApiClient();

        var open = await client.GetAsync("/join/valid-token");

        Assert.Equal(HttpStatusCode.Found, open.StatusCode);
        Assert.Equal("/login", open.Headers.Location?.OriginalString);
        var inviteCookie = Assert.Single(open.Headers.GetValues("Set-Cookie"), value => value.StartsWith("tripsplit_invite="));
        Assert.Contains("HttpOnly", inviteCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Secure", inviteCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SameSite=Lax", inviteCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expires=Tue, 10 Nov 2026 12:15:00 GMT", inviteCookie, StringComparison.OrdinalIgnoreCase);

        var requestCode = await client.PostAsJsonAsync("/api/auth/request-code", new { email = "new@example.com" });
        Assert.Equal(HttpStatusCode.OK, requestCode.StatusCode);
        var code = Assert.Single(fixture.Email.Codes).Code;
        using var verify = TripsTestFixture.Request(HttpMethod.Post, "/api/auth/verify-code", body: new { email = "new@example.com", code });
        verify.Headers.Add("Cookie", "tripsplit_invite=valid-token");
        var verified = await client.SendAsync(verify);

        Assert.Equal(HttpStatusCode.OK, verified.StatusCode);
        Assert.Equal(1, (await ReadJsonAsync(verified)).GetProperty("pending_trip_id").GetInt64());
        var member = await fixture.QueryTripsAsync(db => db.TripMembers.SingleAsync(item => item.User.Email == "new@example.com"));
        Assert.Equal(TripMemberStatus.ACTIVE, member.Status);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("expired")]
    [InlineData("revoked")]
    public async Task B13_InvalidInvitesHaveSameNeutral404(string token)
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        await fixture.SeedInviteAsync("expired", expiresAt: AuthTestFixture.Now.AddSeconds(-1));
        await fixture.SeedInviteAsync("revoked", status: TripInviteStatus.REVOKED);
        using var client = await fixture.CreateAuthorizedClientAsync();

        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Post, $"/api/invites/{token}/join", client.Session, client.Csrf));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var json = await ReadJsonAsync(response);
        Assert.Equal("invite_invalid", json.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal("Ссылка приглашения недействительна", json.GetProperty("error").GetProperty("message").GetString());
        Assert.DoesNotContain("Кавказ", await response.Content.ReadAsStringAsync());
        Assert.Equal(1, await fixture.QueryTripsAsync(db => db.TripMembers.CountAsync()));
    }

    [Fact]
    public async Task B14_OutsiderGets403ForTripRoutesAndAnonymousGets401()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        await fixture.SeedUserAsync(99);
        using var outsider = await fixture.CreateAuthorizedClientAsync(99);
        var paths = new[] { "/api/trips/1", "/api/trips/1/invites", "/api/trips/1/leave", "/api/trips/1/close" };

        foreach (var path in paths)
        {
            var method = path == "/api/trips/1" ? HttpMethod.Get : HttpMethod.Post;
            var response = await outsider.Client.SendAsync(TripsTestFixture.Request(method, path, outsider.Session, outsider.Csrf));
            await AssertErrorAsync(response, HttpStatusCode.Forbidden, "forbidden");
        }

        using var anonymous = fixture.CreateApiClient();
        await AssertErrorAsync(await anonymous.GetAsync("/api/trips"), HttpStatusCode.Unauthorized, "unauthorized");
        await AssertErrorAsync(await anonymous.GetAsync("/api/trips/1"), HttpStatusCode.Unauthorized, "unauthorized");
    }

    [Fact]
    public async Task B15_SettledMemberLeavesAndMembershipIsPreservedAsLeft()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        await fixture.SeedMemberAsync(1, 2);
        using var client = await fixture.CreateAuthorizedClientAsync(2);

        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Post, "/api/trips/1/leave", client.Session, client.Csrf, new { }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("LEFT", (await ReadJsonAsync(response)).GetProperty("status").GetString());
        var member = await fixture.QueryTripsAsync(db => db.TripMembers.Include(item => item.User).SingleAsync(item => item.UserId == 2));
        Assert.Equal(TripMemberStatus.LEFT, member.Status);
        Assert.Equal("Участник 2", member.User!.DisplayName);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task B16_DebtOrPendingTransferBlocksLeaving(bool hasDebt, bool hasPending)
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        await fixture.SeedMemberAsync(1, 2);
        fixture.Settlement.Result = new TripSettlement(hasDebt, hasPending);
        using var client = await fixture.CreateAuthorizedClientAsync(2);

        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Post, "/api/trips/1/leave", client.Session, client.Csrf, new { }));

        await AssertErrorAsync(response, HttpStatusCode.Conflict, "conflict");
        Assert.Equal(TripMemberStatus.ACTIVE, (await fixture.QueryTripsAsync(db => db.TripMembers.SingleAsync(item => item.UserId == 2))).Status);
    }

    [Fact]
    public async Task B17_OwnerLeavingTransfersRoleAndLeavesExactlyOneActiveOwner()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        await fixture.SeedMemberAsync(1, 2);
        using var client = await fixture.CreateAuthorizedClientAsync();

        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Post, "/api/trips/1/leave", client.Session, client.Csrf, new { new_owner_id = 2 }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJsonAsync(response);
        Assert.Equal("LEFT", json.GetProperty("status").GetString());
        Assert.Equal(2, json.GetProperty("new_owner_id").GetInt64());
        var members = await fixture.QueryTripsAsync(db => db.TripMembers.OrderBy(item => item.UserId).ToListAsync());
        Assert.Equal(TripMemberStatus.LEFT, members[0].Status);
        Assert.Equal(TripRole.OWNER, members[1].Role);
        Assert.Equal(TripMemberStatus.ACTIVE, members[1].Status);
        Assert.Single(members, item => item.Role == TripRole.OWNER && item.Status == TripMemberStatus.ACTIVE);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("left")]
    [InlineData("outsider")]
    [InlineData("single")]
    public async Task B18_OwnerLeavingRequiresValidActiveSuccessorOrClose(string scenario)
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        long? successor = null;
        if (scenario != "single")
        {
            await fixture.SeedMemberAsync(1, 2, status: scenario == "left" ? TripMemberStatus.LEFT : TripMemberStatus.ACTIVE);
            successor = scenario == "missing" ? null : scenario == "outsider" ? 99 : 2;
        }

        using var client = await fixture.CreateAuthorizedClientAsync();
        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Post, "/api/trips/1/leave", client.Session, client.Csrf, new { new_owner_id = successor }));

        await AssertErrorAsync(response, HttpStatusCode.UnprocessableEntity, "validation_failed");
        var owner = await fixture.QueryTripsAsync(db => db.TripMembers.SingleAsync(item => item.UserId == 1));
        Assert.Equal(TripRole.OWNER, owner.Role);
        Assert.Equal(TripMemberStatus.ACTIVE, owner.Status);
        if (scenario is "left" or "outsider" or "missing")
        {
            Assert.Equal(TripRole.MEMBER, (await fixture.QueryTripsAsync(db => db.TripMembers.SingleAsync(item => item.UserId == 2))).Role);
        }
    }

    [Fact]
    public async Task B19_OwnerCanCloseSettledTrip()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        using var client = await fixture.CreateAuthorizedClientAsync();

        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Post, "/api/trips/1/close", client.Session, client.Csrf));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("CLOSED", (await ReadJsonAsync(response)).GetProperty("status").GetString());
        Assert.Equal(TripStatus.CLOSED, (await fixture.QueryTripsAsync(db => db.Trips.SingleAsync())).Status);
    }

    [Theory]
    [InlineData("member", false, false, TripStatus.ACTIVE, HttpStatusCode.Forbidden)]
    [InlineData("owner", true, false, TripStatus.ACTIVE, HttpStatusCode.Conflict)]
    [InlineData("owner", false, true, TripStatus.ACTIVE, HttpStatusCode.Conflict)]
    [InlineData("owner", false, false, TripStatus.CLOSED, HttpStatusCode.Conflict)]
    public async Task B19_CloseRejectsMemberDebtPendingAndRepeatedClose(
        string actor,
        bool hasDebt,
        bool hasPending,
        TripStatus initialStatus,
        HttpStatusCode expected)
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync(status: initialStatus);
        await fixture.SeedMemberAsync(1, 2);
        fixture.Settlement.Result = new TripSettlement(hasDebt, hasPending);
        using var client = await fixture.CreateAuthorizedClientAsync(actor == "member" ? 2 : 1);

        var response = await client.Client.SendAsync(TripsTestFixture.Request(HttpMethod.Post, "/api/trips/1/close", client.Session, client.Csrf));

        await AssertErrorAsync(response, expected, expected == HttpStatusCode.Forbidden ? "forbidden" : "conflict");
        Assert.Equal(initialStatus, (await fixture.QueryTripsAsync(db => db.Trips.SingleAsync())).Status);
    }

    [Theory]
    [InlineData("/api/trips", "POST")]
    [InlineData("/api/trips/1", "PUT")]
    [InlineData("/api/trips/1/invites", "POST")]
    [InlineData("/api/trips/1/leave", "POST")]
    [InlineData("/api/trips/1/close", "POST")]
    [InlineData("/api/invites/test-invite/join", "POST")]
    public async Task B25_AllTripMutationsWithoutCsrfReturn403(string path, string method)
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        using var client = await fixture.CreateAuthorizedClientAsync();

        var response = await client.Client.SendAsync(TripsTestFixture.Request(new HttpMethod(method), path, client.Session, body: new { }));

        await AssertErrorAsync(response, HttpStatusCode.Forbidden, "forbidden");
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var stream = await response.Content.ReadAsStreamAsync();
        return (await JsonDocument.ParseAsync(stream)).RootElement.Clone();
    }

    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await ReadJsonAsync(response)).GetProperty("error").GetProperty("code").GetString());
    }
}
