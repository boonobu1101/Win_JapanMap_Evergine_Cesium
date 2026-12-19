using System.Globalization;
using System.Text.Json;

namespace Win_AirMap.Services;

public static class JsonValue
{
    public static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    public static string ToText(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => (element.GetString() ?? "").Trim(),
            JsonValueKind.Number => element.GetRawText().Trim(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => ""
        };
    }

    public static string GetText(JsonElement element, string name)
        => TryGetProperty(element, name, out var value) ? ToText(value) : "";

    public static double? ToNullableDouble(JsonElement element)
    {
        try
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Number:
                    if (element.TryGetDouble(out var d)) return d;
                    break;
                case JsonValueKind.String:
                    var s = (element.GetString() ?? "").Trim();
                    if (s.Length == 0
                        || s.Equals("null", StringComparison.OrdinalIgnoreCase)
                        || s.Equals("ground", StringComparison.OrdinalIgnoreCase)
                        || s.Equals("NaN", StringComparison.OrdinalIgnoreCase))
                    {
                        return null;
                    }

                    if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                    {
                        return parsed;
                    }

                    break;
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    public static double? GetNullableDouble(JsonElement element, string name)
        => TryGetProperty(element, name, out var value) ? ToNullableDouble(value) : null;

    public static bool? ToNullableBool(JsonElement element)
    {
        try
        {
            return element.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number when element.TryGetInt32(out var i) => i != 0,
                JsonValueKind.String => ParseBool(element.GetString()),
                _ => null
            };
        }
        catch
        {
            return null;
        }
    }

    public static bool? GetNullableBool(JsonElement element, string name)
        => TryGetProperty(element, name, out var value) ? ToNullableBool(value) : null;

    private static bool? ParseBool(string? text)
    {
        var s = (text ?? "").Trim().ToLowerInvariant();
        return s switch
        {
            "true" or "1" or "yes" or "y" => true,
            "false" or "0" or "no" or "n" => false,
            _ => null
        };
    }
}
