namespace TripSplit.Api.Features.Trips;

public static class TripEndpoints
{
    public static void MapTripEndpoints(this WebApplication app)
    {
        app.MapGet("/api/trips", NotImplemented);
        app.MapPost("/api/trips", NotImplemented);
        app.MapGet("/api/trips/{id:long}", NotImplemented);
        app.MapPut("/api/trips/{id:long}", NotImplemented);
        app.MapPost("/api/trips/{id:long}/invites", NotImplemented);
        app.MapPost("/api/trips/{id:long}/leave", NotImplemented);
        app.MapPost("/api/trips/{id:long}/close", NotImplemented);
    }

    private static IResult NotImplemented() => Results.StatusCode(StatusCodes.Status501NotImplemented);
}
