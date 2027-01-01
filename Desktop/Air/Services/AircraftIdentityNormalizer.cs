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

        var normalized = value.Trim().ToUpperInvariant();
        foreach (var c in normalized)
            if (!char.IsAsciiLetterOrDigit(c))
                return new string(normalized.Where(char.IsAsciiLetterOrDigit).ToArray());
        return normalized;
    }

    private static bool IsUpperHex(char value)
    {
        return value is >= '0' and <= '9' or >= 'A' and <= 'F';
    }
}
