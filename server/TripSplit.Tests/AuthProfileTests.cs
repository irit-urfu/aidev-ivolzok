using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace TripSplit.Tests;

public sealed class AuthProfileTests
{
    [Fact]
    public async Task A01_RequestCode_RevokesOldCodeStoresHashAndSendsSixDigits()
    {
        using var fixture = new AuthTestFixture();
        await fixture.SeedCodeAsync("user@example.com", "111222", expiresAt: AuthTestFixture.Now.AddMinutes(5));
        using var client = fixture.CreateApiClient();

        var response = await client.PostAsJsonAsync("/api/auth/request-code", new { email = "user@example.com" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Если адрес допустим, код отправлен", (await ReadJsonAsync(response)).GetProperty("message").GetString());
        var sent = Assert.Single(fixture.Email.Codes);
        Assert.Equal("user@example.com", sent.Email);
        Assert.Matches("^[0-9]{6}$", sent.Code);
        var codes = await fixture.QueryAsync(db => db.AuthCodes.OrderBy(code => code.Id).ToListAsync());
        Assert.Equal(2, codes.Count);
        Assert.True(codes[0].IsRevoked);
        var active = Assert.Single(codes, code => !code.IsRevoked);
        Assert.Equal(AuthTestFixture.HashCode(sent.Email, sent.Code), active.CodeHash);
        Assert.NotEqual(sent.Code, active.CodeHash);
        Assert.Equal(AuthTestFixture.Now.AddMinutes(10), active.ExpiresAt);
    }

    [Fact]
    public async Task A02_RequestCodeWithinSixtySecondsReturns429WithoutSideEffects()
    {
        using var fixture = new AuthTestFixture();
        await fixture.SeedRateLimitAsync("email:user@example.com", 1, AuthTestFixture.Now.AddSeconds(-30), AuthTestFixture.Now.AddSeconds(-30));
        using var client = fixture.CreateApiClient();

        var response = await client.PostAsJsonAsync("/api/auth/request-code", new { email = "user@example.com" });

        await AssertErrorAsync(response, HttpStatusCode.TooManyRequests, "rate_limited");
        Assert.Equal(0, await fixture.QueryAsync(db => db.AuthCodes.CountAsync()));
        Assert.Empty(fixture.Email.Codes);
    }

    [Fact]
    public async Task A03_SixthRequestFromIpWithinFifteenMinutesReturns429()
    {
        using var fixture = new AuthTestFixture();
        await fixture.SeedRateLimitAsync("ip:198.51.100.5", 5, AuthTestFixture.Now.AddMinutes(-10), AuthTestFixture.Now.AddMinutes(-1));
        using var client = fixture.CreateApiClient();
        using var request = JsonRequest(HttpMethod.Post, "/api/auth/request-code", new { email = "other@example.com" });
        request.Headers.Add("X-Test-Remote-IP", "198.51.100.5");

        var response = await client.SendAsync(request);

        await AssertErrorAsync(response, HttpStatusCode.TooManyRequests, "rate_limited");
        Assert.Empty(fixture.Email.Codes);
    }

    [Fact]
    public async Task A04_RequestCodeForUnknownEmailReturnsNeutralSuccess()
    {
        using var fixture = new AuthTestFixture();
        using var client = fixture.CreateApiClient();

        var response = await client.PostAsJsonAsync("/api/auth/request-code", new { email = "nonexistent@domain.com" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Если адрес допустим, код отправлен", (await ReadJsonAsync(response)).GetProperty("message").GetString());
        Assert.DoesNotContain("nonexistent", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A05_ValidCodeRegistersUserAndCreatesThirtyDaySession()
    {
        using var fixture = new AuthTestFixture();
        await fixture.SeedCodeAsync("user@example.com", "654321", attempts: 2);
        using var client = fixture.CreateApiClient();

        var response = await client.PostAsJsonAsync("/api/auth/verify-code", new { email = "user@example.com", code = "654321" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJsonAsync(response);
        var userId = json.GetProperty("user").GetProperty("id").GetInt64();
        Assert.Equal("user@example.com", json.GetProperty("user").GetProperty("email").GetString());
        Assert.Equal($"Участник {userId}", json.GetProperty("user").GetProperty("display_name").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("pending_trip_id").ValueKind);
        var user = await fixture.QueryAsync(db => db.Users.SingleAsync());
        Assert.Equal($"Участник {user.Id}", user.DisplayName);
        var session = await fixture.QueryAsync(db => db.Sessions.SingleAsync());
        Assert.Equal(AuthTestFixture.Now.AddDays(30), session.ExpiresAt);
        var code = await fixture.QueryAsync(db => db.AuthCodes.SingleAsync());
        Assert.Equal(0, code.AttemptsCount);
        Assert.True(code.IsRevoked);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith("tripsplit_session="));
        Assert.Contains("HttpOnly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SameSite=Lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expires=Thu, 10 Dec 2026 12:00:00 GMT", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A06_FifthWrongAttemptRevokesCodeAndBlocksForFifteenMinutes()
    {
        using var fixture = new AuthTestFixture();
        await fixture.SeedCodeAsync("user@example.com", "123456", attempts: 4);
        using var client = fixture.CreateApiClient();

        var response = await client.PostAsJsonAsync("/api/auth/verify-code", new { email = "user@example.com", code = "000000" });

        await AssertErrorAsync(response, HttpStatusCode.TooManyRequests, "rate_limited");
        var code = await fixture.QueryAsync(db => db.AuthCodes.SingleAsync());
        Assert.True(code.IsRevoked);
        Assert.Equal(AuthTestFixture.Now.AddMinutes(15), code.BlockedUntil);
        Assert.Equal(0, await fixture.QueryAsync(db => db.Sessions.CountAsync()));
    }

    [Fact]
    public async Task A07_RequestCodeDuringBlockReturns429WithoutNewCodeOrEmail()
    {
        using var fixture = new AuthTestFixture();
        await fixture.SeedCodeAsync("user@example.com", "123456", revoked: true, blockedUntil: AuthTestFixture.Now.AddMinutes(15));
        using var client = fixture.CreateApiClient();

        var response = await client.PostAsJsonAsync("/api/auth/request-code", new { email = "user@example.com" });

        await AssertErrorAsync(response, HttpStatusCode.TooManyRequests, "rate_limited");
        Assert.Equal(0, await fixture.QueryAsync(db => db.AuthCodes.CountAsync(code => !code.IsRevoked)));
        Assert.Empty(fixture.Email.Codes);
    }

    [Fact]
    public async Task A08_LogoutDeletesSessionAndClearsCookie()
    {
        using var fixture = new AuthTestFixture();
        await fixture.SeedUserAsync();
        var (session, csrf) = await fixture.SeedSessionAsync();
        using var client = fixture.CreateApiClient();

        var response = await client.SendAsync(AuthorizedRequest(HttpMethod.Post, "/api/auth/logout", session, csrf));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(0, await fixture.QueryAsync(db => db.Sessions.CountAsync()));
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith("tripsplit_session="));
        Assert.Contains("Max-Age=0", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A09_LogoutWithoutCsrfReturns403AndKeepsSession()
    {
        using var fixture = new AuthTestFixture();
        await fixture.SeedUserAsync();
        var (session, _) = await fixture.SeedSessionAsync();
        using var client = fixture.CreateApiClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        request.Headers.Add("Cookie", $"tripsplit_session={session}");

        var response = await client.SendAsync(request);

        await AssertErrorAsync(response, HttpStatusCode.Forbidden, "forbidden");
        Assert.Equal(1, await fixture.QueryAsync(db => db.Sessions.CountAsync()));
    }

    [Fact]
    public async Task A10_GetProfileReturnsOnlyCurrentUserContract()
    {
        using var fixture = new AuthTestFixture();
        await fixture.SeedUserAsync();
        var (session, _) = await fixture.SeedSessionAsync();
        using var client = fixture.CreateApiClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/profile");
        request.Headers.Add("Cookie", $"tripsplit_session={session}");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJsonAsync(response);
        Assert.Equal(42, json.GetProperty("id").GetInt64());
        Assert.Equal("ivan@trip.ru", json.GetProperty("email").GetString());
        Assert.Equal("Участник 42", json.GetProperty("display_name").GetString());
        Assert.Equal(3, json.EnumerateObject().Count());
    }

    [Fact]
    public async Task A11_UpdateProfileEscapesHtmlAndPreservesEmail()
    {
        using var fixture = new AuthTestFixture();
        await fixture.SeedUserAsync();
        var (session, csrf) = await fixture.SeedSessionAsync();
        using var client = fixture.CreateApiClient();
        const string name = "Иван Тур <script>alert(1)</script>";

        var response = await client.SendAsync(AuthorizedRequest(HttpMethod.Put, "/api/profile", session, csrf, new { display_name = name }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        const string escaped = "Иван Тур &lt;script&gt;alert(1)&lt;/script&gt;";
        var user = await fixture.QueryAsync(db => db.Users.SingleAsync());
        Assert.Equal(escaped, user.DisplayName);
        Assert.Equal("ivan@trip.ru", user.Email);
        using var get = new HttpRequestMessage(HttpMethod.Get, "/api/profile");
        get.Headers.Add("Cookie", $"tripsplit_session={session}");
        var getResponse = await client.SendAsync(get);
        Assert.Equal(escaped, (await ReadJsonAsync(getResponse)).GetProperty("display_name").GetString());
    }

    [Fact]
    public async Task A12_WhitespaceProfileNameReturns422AndKeepsOldValue()
    {
        using var fixture = new AuthTestFixture();
        await fixture.SeedUserAsync();
        var (session, csrf) = await fixture.SeedSessionAsync();
        using var client = fixture.CreateApiClient();

        var response = await client.SendAsync(AuthorizedRequest(HttpMethod.Put, "/api/profile", session, csrf, new { display_name = "   " }));

        await AssertFieldErrorAsync(response, "display_name");
        Assert.Equal("Участник 42", (await fixture.QueryAsync(db => db.Users.SingleAsync())).DisplayName);
    }

    [Fact]
    public async Task A13_FiftyOneCharacterProfileNameReturns422AndKeepsOldValue()
    {
        using var fixture = new AuthTestFixture();
        await fixture.SeedUserAsync();
        var (session, csrf) = await fixture.SeedSessionAsync();
        using var client = fixture.CreateApiClient();

        var response = await client.SendAsync(AuthorizedRequest(HttpMethod.Put, "/api/profile", session, csrf, new { display_name = new string('а', 51) }));

        await AssertFieldErrorAsync(response, "display_name");
        Assert.Equal("Участник 42", (await fixture.QueryAsync(db => db.Users.SingleAsync())).DisplayName);
    }

    [Fact]
    public async Task A14_ProfileWithoutSessionReturns401ForGetAndPut()
    {
        using var fixture = new AuthTestFixture();
        await fixture.SeedUserAsync();
        using var client = fixture.CreateApiClient();

        var getResponse = await client.GetAsync("/api/profile");
        var putResponse = await client.PutAsJsonAsync("/api/profile", new { display_name = "Новое имя" });

        await AssertErrorAsync(getResponse, HttpStatusCode.Unauthorized, "unauthorized");
        await AssertErrorAsync(putResponse, HttpStatusCode.Unauthorized, "unauthorized");
        Assert.Equal("Участник 42", (await fixture.QueryAsync(db => db.Users.SingleAsync())).DisplayName);
    }

    [Fact]
    public async Task A15_ValidCodeCallsJoinContractOnceAndReturnsPendingTrip()
    {
        using var fixture = new AuthTestFixture();
        await fixture.SeedCodeAsync("new@example.com", "654321");
        using var client = fixture.CreateApiClient();
        using var request = JsonRequest(HttpMethod.Post, "/api/auth/verify-code", new { email = "new@example.com", code = "654321" });
        request.Headers.Add("Cookie", "tripsplit_invite=invite-for-trip-7");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJsonAsync(response);
        var userId = json.GetProperty("user").GetProperty("id").GetInt64();
        Assert.Equal(7, json.GetProperty("pending_trip_id").GetInt64());
        var call = Assert.Single(fixture.Join.Calls);
        Assert.Equal(userId, call.UserId);
        Assert.Equal("invite-for-trip-7", call.InviteToken);
        var entityNames = await fixture.QueryAsync(db => Task.FromResult(db.Model.GetEntityTypes().Select(entity => entity.ClrType.Name).ToArray()));
        Assert.Equal(4, entityNames.Length);
        Assert.DoesNotContain("TripMemberEntity", entityNames);
    }

    [Fact]
    public async Task A16_ReusedCodeReturns422AndDoesNotCreateSecondSession()
    {
        using var fixture = new AuthTestFixture();
        await fixture.SeedCodeAsync("user@example.com", "654321");
        using var client = fixture.CreateApiClient();
        var input = new { email = "user@example.com", code = "654321" };
        var first = await client.PostAsJsonAsync("/api/auth/verify-code", input);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var second = await client.PostAsJsonAsync("/api/auth/verify-code", input);

        await AssertErrorAsync(second, HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.Equal(1, await fixture.QueryAsync(db => db.AuthCodes.CountAsync(code => code.IsRevoked)));
        Assert.Equal(1, await fixture.QueryAsync(db => db.Sessions.CountAsync()));
    }

    [Fact]
    public async Task A17_RequestCodeTrimsAndNormalizesEmail()
    {
        using var fixture = new AuthTestFixture();
        using var client = fixture.CreateApiClient();

        var response = await client.PostAsJsonAsync("/api/auth/request-code", new { email = " user@example.com " });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sent = Assert.Single(fixture.Email.Codes);
        Assert.Equal("user@example.com", sent.Email);
        Assert.Equal(1, await fixture.QueryAsync(db => db.AuthCodes.CountAsync(code => code.Email == "user@example.com")));
    }

    [Fact]
    public async Task A18_FiftyEscapableCharactersAreStoredWithoutTruncation()
    {
        using var fixture = new AuthTestFixture();
        await fixture.SeedUserAsync();
        var (session, csrf) = await fixture.SeedSessionAsync();
        using var client = fixture.CreateApiClient();

        var response = await client.SendAsync(AuthorizedRequest(HttpMethod.Put, "/api/profile", session, csrf, new { display_name = new string('&', 50) }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var user = await fixture.QueryAsync(db => db.Users.SingleAsync());
        Assert.Equal(string.Concat(Enumerable.Repeat("&amp;", 50)), user.DisplayName);
        Assert.Equal("ivan@trip.ru", user.Email);
    }

    private static HttpRequestMessage JsonRequest(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    private static HttpRequestMessage AuthorizedRequest(HttpMethod method, string path, string session, string csrf, object? body = null)
    {
        var request = JsonRequest(method, path, body);
        request.Headers.Add("Cookie", $"tripsplit_session={session}; tripsplit_csrf={csrf}");
        request.Headers.Add("X-CSRF-Token", csrf);
        return request;
    }

    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await ReadJsonAsync(response)).GetProperty("error").GetProperty("code").GetString());
    }

    private static async Task AssertFieldErrorAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var json = await ReadJsonAsync(response);
        Assert.Equal("validation_failed", json.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(field, json.GetProperty("error").GetProperty("fields")[0].GetProperty("field").GetString());
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var stream = await response.Content.ReadAsStreamAsync();
        return (await JsonDocument.ParseAsync(stream)).RootElement.Clone();
    }
}
