using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace TripSplit.Tests;

public sealed class TransferJourneyTests
{
    private const string Path = "/api/trips/1/transfers";

    private static Task<HttpResponseMessage> Send(AuthorizedApiClient user, HttpMethod method, string path, object? body = null, Guid? key = null)
    {
        var request = TripsTestFixture.Request(method, path, user.Session, user.Csrf, body);
        request.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString());
        return user.Client.SendAsync(request);
    }

    [Theory]
    [InlineData("CONFIRMED", 101)]
    [InlineData("REJECTED", 0)]
    public async Task ReceiverDecisionControlsBalance(string decision, int expected)
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        await fixture.SeedMemberAsync(1, 2);
        using var sender = await fixture.CreateAuthorizedClientAsync();
        using var receiver = await fixture.CreateAuthorizedClientAsync(2);
        var body = new { receiver_id = 2, amount_cents = 1, date = "2026-11-01" };
        var key = Guid.NewGuid();
        var created = await Send(sender, HttpMethod.Post, Path, body, key);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var transfer = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("PENDING", transfer.GetProperty("status").GetString());
        var url = Path + "/" + transfer.GetProperty("id").GetInt64();
        var replay = await Send(sender, HttpMethod.Post, Path, body, key);
        Assert.Equal(await created.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        var update = new { receiver_id = 2, amount_cents = 101, date = "2026-11-10", version = 1 };
        Assert.Equal(HttpStatusCode.OK, (await Send(sender, HttpMethod.Put, url, update)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(sender, HttpMethod.Put, url, update)).StatusCode);
        var choice = new { decision, version = 2 };
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(sender, HttpMethod.Post, url + "/decision", choice)).StatusCode);
        var decided = await Send(receiver, HttpMethod.Post, url + "/decision", choice);
        Assert.Equal(HttpStatusCode.OK, decided.StatusCode);
        var current = await decided.Content.ReadFromJsonAsync<JsonElement>();
        var debts = await Send(sender, HttpMethod.Get, "/api/trips/1/debts?filter=my");
        debts.EnsureSuccessStatusCode();
        Assert.Equal(expected, (await debts.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("personal_balance_cents").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await Send(sender, HttpMethod.Put, url, new { receiver_id = 2, amount_cents = 999, date = "2026-11-10", version = current.GetProperty("version").GetInt32() })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(sender, HttpMethod.Delete, url)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(sender, HttpMethod.Delete, url)).StatusCode);
    }

    [Theory]
    [InlineData(1, 1, "2026-11-01")]
    [InlineData(2, 0, "2026-11-01")]
    [InlineData(2, 1, "2026-11-11")]
    public async Task RejectsInvalidTransfer(int receiver, int cents, string date)
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        await fixture.SeedMemberAsync(1, 2);
        using var sender = await fixture.CreateAuthorizedClientAsync();
        var result = await Send(sender, HttpMethod.Post, Path, new { receiver_id = receiver, amount_cents = cents, date });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, result.StatusCode);
    }
}
