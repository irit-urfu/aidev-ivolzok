namespace TripSplit.Api.Features.Auth;

public static class ApiErrors
{
    public static IResult Create(int statusCode, string code, string message, string? field = null) =>
        Results.Json(new
        {
            error = new
            {
                code,
                message,
                fields = field is null ? null : new[] { new { field, message } }
            }
        }, statusCode: statusCode);

    public static async Task WriteAsync(HttpContext context, int statusCode, string code, string message)
    {
        context.Response.StatusCode = statusCode;
        await context.Response.WriteAsJsonAsync(new { error = new { code, message } });
    }
}
