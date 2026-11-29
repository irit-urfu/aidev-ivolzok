using System.Security.Cryptography;
using System.Text;

namespace TripSplit.Infrastructure.Auth;

public static class TokenHasher
{
    public static string HashCode(string email, string code, string key)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(key));
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{email}:{code}")));
    }

    public static string HashToken(string token) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
