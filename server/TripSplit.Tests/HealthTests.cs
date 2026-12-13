using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace TripSplit.Tests;

public sealed class HealthTests
{
    [Fact]
    public async Task ReachableDatabaseReturnsPublicHealthStatus()
    {
        using var fixture = new TripsTestFixture();
        using var client = fixture.CreateApiClient();
        var result = await client.GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.Equal("ok", (await result.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
    }
}
