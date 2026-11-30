namespace TripSplit.Api.Features.Invites;

public static class InviteEndpoints
{
    public static void MapInviteEndpoints(this WebApplication app)
    {
        app.MapGet("/join/{token}", NotImplemented);
        app.MapPost("/api/invites/{token}/join", NotImplemented);
    }

    private static IResult NotImplemented() => Results.StatusCode(StatusCodes.Status501NotImplemented);
}
