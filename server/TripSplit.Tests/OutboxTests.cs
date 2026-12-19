using Microsoft.EntityFrameworkCore;
using TripSplit.Infrastructure.Expenses;
using Xunit;

namespace TripSplit.Tests;

public sealed class OutboxTests
{
    [Fact]
    public async Task ExpenseRecipientsExcludeActorAndDeliveryRetriesAtScheduledTimes()
    {
        using var fixture = new TripsTestFixture();
        await fixture.SeedTripAsync();
        await fixture.SeedMemberAsync(1,2);
        using var sender = await fixture.CreateAuthorizedClientAsync();
        var request = TripsTestFixture.Request(HttpMethod.Post,"/api/trips/1/expenses",sender.Session,sender.Csrf,
            new { title="Билет", payer_id=2, participant_ids=new[]{1,2}, amount_cents=100, date="2026-11-02" });
        request.Headers.Add("Idempotency-Key",Guid.NewGuid().ToString());
        (await sender.Client.SendAsync(request)).EnsureSuccessStatusCode();
        await fixture.QueryExpensesAsync(async db => {
            var evt = await db.OutboxEvents.SingleAsync();
            Assert.Equal(2,evt.RecipientId);
            Assert.Equal("EXPENSE_CREATED",evt.EventType);
            var due = evt.NextRetryAt;
            foreach(var delay in new[]{10,60,300})
            {
                evt.RecordFailure(due);
                Assert.Equal(due.AddSeconds(delay),evt.NextRetryAt);
                Assert.Equal("FAILED",evt.Status);
                due=evt.NextRetryAt;
            }
            evt.RecordFailure(due);
            Assert.Equal("DLQ",evt.Status);
            return true;
        });
    }
}
