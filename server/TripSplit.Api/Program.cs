using Microsoft.EntityFrameworkCore;
using TripSplit.Api.Features.Auth;
using TripSplit.Api.Features.Profile;
using TripSplit.Domain.Auth;
using TripSplit.Infrastructure.Auth;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<AuthDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("TripSplit")
        ?? throw new InvalidOperationException("ConnectionStrings:TripSplit is not configured")));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IEmailSender, UnavailableEmailSender>();
builder.Services.AddSingleton<IJoinService, UnavailableJoinService>();
builder.Services.AddScoped<AuthService>();

var app = builder.Build();
app.UseMiddleware<SessionMiddleware>();
app.UseMiddleware<CsrfMiddleware>();
app.MapAuthEndpoints();
app.MapProfileEndpoints();
app.Run();

public partial class Program;
