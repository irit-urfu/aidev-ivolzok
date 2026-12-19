using System.Net;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using TripSplit.Domain.Trips;
using TripSplit.Infrastructure.Expenses;
using Xunit;

namespace TripSplit.Tests;

public sealed class PairwiseLeaveTests
{
    [Fact]
    public async Task MemberWithOffsettingDebtsCannotLeave()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        await fixture.SeedMemberAsync(1, 2);
        await fixture.SeedMemberAsync(1, 3);
        await fixture.QueryExpensesAsync(async db =>
        {
            foreach (var (payer, debtor) in new[] { (1, 2), (2, 3) })
            {
                db.Expenses.Add(new ExpenseEntity
                {
                    TripId = 1, AuthorId = payer, PayerId = payer, AmountCents = 10000,
                    Date = new DateOnly(2026, 11, 2), Title = "Билет",
                    Splits = [new ExpenseSplitEntity { UserId = debtor, ShareAmountCents = 10000 }]
                });
            }
            return await db.SaveChangesAsync();
        });
        using var member = await fixture.CreateAuthorizedClientAsync(2);
        using var host = fixture.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<ITripSettlement, TripLedger>()));
        using var api = host.CreateClient();
        using var response = await api.SendAsync(TripsTestFixture.Request(HttpMethod.Post,
            "/api/trips/1/leave", member.Session, member.Csrf, new {}));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }
}
