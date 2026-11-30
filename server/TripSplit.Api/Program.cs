using Microsoft.EntityFrameworkCore;
using TripSplit.Api.Features.Auth;
using TripSplit.Api.Features.Invites;
using TripSplit.Api.Features.Profile;
using TripSplit.Api.Features.Trips;
using TripSplit.Domain.Auth;
using TripSplit.Domain.Trips;
using TripSplit.Infrastructure.Auth;
using TripSplit.Infrastructure.Trips;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<AuthDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("TripSplit")
        ?? throw new InvalidOperationException("ConnectionStrings:TripSplit is not configured")));
builder.Services.AddDbContext<TripsDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("TripSplit")
        ?? throw new InvalidOperationException("ConnectionStrings:TripSplit is not configured")));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IEmailSender, UnavailableEmailSender>();
builder.Services.AddSingleton<IJoinService, UnavailableJoinService>();
builder.Services.AddSingleton<IInviteTokenGenerator, UnavailableInviteTokenGenerator>();
builder.Services.AddSingleton<ITripOperations, EmptyTripOperations>();
builder.Services.AddSingleton<ITripSettlement, SettledTripSettlement>();
builder.Services.AddSingleton<ITripMutationAccess, PendingTripMutationAccess>();
builder.Services.AddScoped<AuthService>();

var app = builder.Build();
app.UseMiddleware<SessionMiddleware>();
app.UseMiddleware<CsrfMiddleware>();
app.MapAuthEndpoints();
app.MapProfileEndpoints();
app.MapTripEndpoints();
app.MapInviteEndpoints();
app.Run();

public partial class Program;
