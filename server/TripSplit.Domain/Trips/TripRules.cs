using System.Globalization;

namespace TripSplit.Domain.Trips;

public static class TripRules
{
    private static readonly HashSet<string> Currencies = ["RUB", "USD", "EUR", "KZT", "GEL", "AMD", "BYN", "TRY"];

    public static bool TryValidate(
        string? title,
        string? startDate,
        string? endDate,
        string? currency,
        out string normalizedTitle,
        out DateOnly start,
        out DateOnly end,
        out string? errorField)
    {
        normalizedTitle = title?.Trim() ?? string.Empty;
        errorField = null;
        start = default;
        end = default;
        if (normalizedTitle.Length is < 1 or > 100)
        {
            errorField = "title";
            return false;
        }

        if (!TryParseDate(startDate, out start))
        {
            errorField = "start_date";
            return false;
        }

        if (!TryParseDate(endDate, out end))
        {
            errorField = "end_date";
            return false;
        }

        if (end < start)
        {
            errorField = "end_date";
            return false;
        }

        if (currency is not null && !Currencies.Contains(currency))
        {
            errorField = "currency";
            return false;
        }

        return true;
    }

    public static bool Covers(DateOnly start, DateOnly end, TripOperationDates operations) =>
        (operations.FirstDate is null || operations.FirstDate >= start)
        && (operations.LastDate is null || operations.LastDate <= end);

    private static bool TryParseDate(string? value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}
