namespace TripSplit.Api.Features.Expenses;

public static class ExpenseEndpoints
{
    public static void MapExpenseEndpoints(this WebApplication app)
    {
        app.MapPost("/api/trips/{id:long}/expenses", () => Results.NotFound());
        app.MapPut("/api/trips/{id:long}/expenses/{expenseId:long}", () => Results.NotFound());
        app.MapDelete("/api/trips/{id:long}/expenses/{expenseId:long}", () => Results.NotFound());
    }
}
