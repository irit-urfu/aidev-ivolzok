using Microsoft.EntityFrameworkCore;
using TripSplit.Api;
using TripSplit.Api.Features.Auth;
using TripSplit.Api.Features.Invites;
using TripSplit.Api.Features.Expenses;
using TripSplit.Api.Features.Profile;
using TripSplit.Api.Features.Trips;
using TripSplit.Domain.Auth;
using TripSplit.Domain.Expenses;
using TripSplit.Domain.Trips;
using TripSplit.Infrastructure.Auth;
using TripSplit.Infrastructure.Expenses;
using TripSplit.Infrastructure.Trips;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<AuthDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("TripSplit")
        ?? throw new InvalidOperationException("ConnectionStrings:TripSplit is not configured")));
builder.Services.AddDbContext<TripsDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("TripSplit")
        ?? throw new InvalidOperationException("ConnectionStrings:TripSplit is not configured")));
builder.Services.AddDbContext<ExpensesDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("TripSplit")
        ?? throw new InvalidOperationException("ConnectionStrings:TripSplit is not configured")));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<SmtpGateway>();
builder.Services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<SmtpGateway>());
if (builder.Configuration["Mail:Host"] is not null)
    builder.Services.AddHostedService<OutboxDelivery>();
builder.Services.AddScoped<IJoinService, TripJoinService>();
builder.Services.AddSingleton<IInviteTokenGenerator, CryptographicInviteTokenGenerator>();
builder.Services.AddScoped<ITripOperations, TripLedger>();
builder.Services.AddScoped<ITripSettlement, TripLedger>();
builder.Services.AddScoped<TripService>();
builder.Services.AddScoped<ITripMutationAccess>(provider => provider.GetRequiredService<TripService>());
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<ExpenseService>();
builder.Services.AddScoped<TripLedger>();
builder.Services.AddScoped<IExpenseEventSink, ExpenseEventSink>();
builder.Services.AddScoped<ITransferFeedReader, TripLedger>();
builder.Services.AddScoped(provider => new FeedService(
    provider.GetRequiredService<ExpensesDbContext>(),
    provider.GetRequiredService<ITripMutationAccess>(),
    provider.GetRequiredService<ITransferFeedReader>(),
    builder.Configuration["Auth:HashKey"] ?? throw new InvalidOperationException("Auth:HashKey is not configured")));

var app = builder.Build();
app.UseMiddleware<SessionMiddleware>();
app.UseMiddleware<CsrfMiddleware>();
app.MapAuthEndpoints();
app.MapProfileEndpoints();
app.MapTripEndpoints();
app.MapInviteEndpoints();
app.MapExpenseEndpoints();
app.MapTransferEndpoints();
app.MapGet("/healthz", async (AuthDbContext db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct)
        ? Results.Ok(new { status = "ok" })
        : Results.StatusCode(StatusCodes.Status503ServiceUnavailable));
app.Run();

public partial class Program;

