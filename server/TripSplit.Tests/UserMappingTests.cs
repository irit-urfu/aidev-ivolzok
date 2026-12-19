using Microsoft.EntityFrameworkCore;
using TripSplit.Infrastructure.Auth;
using TripSplit.Infrastructure.Trips;
using Xunit;

namespace TripSplit.Tests;

public sealed class UserMappingTests
{
    [Fact]
    public void TripMembershipUsesExistingAuthTableAndColumns()
    {
        using var trips = new TripsDbContext(new DbContextOptionsBuilder<TripsDbContext>().UseNpgsql().Options);
        using var auth = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>().UseNpgsql().Options);
        var users = auth.Model.FindEntityType(typeof(UserEntity))!;
        var joined = trips.Model.FindEntityType(typeof(UserEntity))!;
        Assert.Equal(users.GetTableName(), joined.GetTableName());
        foreach (var column in users.GetProperties())
            Assert.Equal(column.GetColumnName(), joined.FindProperty(column.Name)!.GetColumnName());
    }
}
