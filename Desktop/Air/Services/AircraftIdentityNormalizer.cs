namespace Win_AirMap.Services;

public static class AircraftIdentityNormalizer
{
    public static string NormalizeRegistration(string? value)
    {
        return NormalizeAlphaNumeric(value);
    }

    internal static string NormalizeAircraftType(string? value) => NormalizeAlphaNumeric(value);

    public static string NormalizeIcaoHex(string? value)
    {
        var normalized = NormalizeAlphaNumeric(value);
        if (normalized.Length != 6)
        {
            return "";
        }

        return normalized.All(IsUpperHex) ? normalized : "";
    }

    private static string NormalizeAlphaNumeric(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        return new string(value
            .Trim()
            .ToUpperInvariant()
            .Where(char.IsAsciiLetterOrDigit)
            .ToArray());
    }

    private static bool IsUpperHex(char value)
    {
        return value is >= '0' and <= '9' or >= 'A' and <= 'F';
    }
}
