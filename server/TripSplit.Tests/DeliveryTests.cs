using TripSplit.Api;
using TripSplit.Infrastructure.Expenses;
using Xunit;

namespace TripSplit.Tests;

public sealed class DeliveryTests
{
    [Theory]
    [InlineData(true,"SENT")]
    [InlineData(false,"FAILED")]
    public async Task GatewayOutcomeDeterminesPersistedState(bool available,string status)
    {
        var now = AuthTestFixture.Now;
        var item = OutboxEvent.Create(7,"TRANSFER_CREATED",5,2,now);
        int calls=0;
        await OutboxDelivery.DispatchAsync(item,now,() => {
            calls++;
            return available ? Task.CompletedTask : Task.FromException(new System.Net.Mail.SmtpException());
        });
        Assert.Equal(1,calls);
        Assert.Equal(status,item.Status);
        Assert.Equal(available ? 0 : 1,item.RetryCount);
    }
}
