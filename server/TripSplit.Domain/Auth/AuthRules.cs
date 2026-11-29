using System.Net;
using System.Net.Mail;

namespace TripSplit.Domain.Auth;

public static class AuthRules
{
    public static string NormalizeEmail(string? email) => email?.Trim().ToLowerInvariant() ?? string.Empty;

    public static bool IsValidEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > 320)
        {
            return false;
        }

        return MailAddress.TryCreate(email, out var address) && address.Address == email;
    }

    public static bool IsValidCode(string? code) => code is not null && code.Length == 6 && code.All(char.IsAsciiDigit);

    public static bool IsBlocked(DateTimeOffset? blockedUntil, DateTimeOffset now) => blockedUntil > now;

    public static bool CanRequest(DateTimeOffset? lastRequest, DateTimeOffset now) =>
        !lastRequest.HasValue || now - lastRequest.Value >= TimeSpan.FromSeconds(60);

    public static bool IpLimitReached(int requestCount, DateTimeOffset windowStarted, DateTimeOffset now) =>
        now - windowStarted < TimeSpan.FromMinutes(15) && requestCount >= 5;

    public static bool IsExpired(DateTimeOffset expiresAt, DateTimeOffset now) => expiresAt <= now;

    public static DateTimeOffset BlockUntil(DateTimeOffset now) => now.AddMinutes(15);

    public static bool TryNormalizeDisplayName(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (value is null)
        {
            return false;
        }

        var trimmed = value.Trim();
        if (trimmed.Length is < 1 or > 50)
        {
            return false;
        }

        normalized = WebUtility.HtmlEncode(trimmed);
        return true;
    }
}
