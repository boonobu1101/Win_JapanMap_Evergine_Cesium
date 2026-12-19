using System.Text;

namespace Win_AirMap.Services;

public static class FlightNumberNormalizer
{
    private static readonly Dictionary<string, string> IataToIcao = new(StringComparer.OrdinalIgnoreCase)
    {
        ["JL"] = "JAL",
        ["NH"] = "ANA",
        ["BC"] = "SKY",
        ["HD"] = "ADO",
        ["6J"] = "SNJ",
        ["7G"] = "SFJ",
        ["GK"] = "JJP",
        ["MM"] = "APJ",
        ["IJ"] = "SJO",
        ["QR"] = "QTR",
        ["EK"] = "UAE",
        ["SQ"] = "SIA",
        ["KE"] = "KAL",
        ["VN"] = "HVN",
        ["PR"] = "PAL",
        ["CI"] = "CAL",
        ["AC"] = "ACA",
        ["AA"] = "AAL",
        ["NZ"] = "ANZ",
        ["UA"] = "UAL",
        ["DL"] = "DAL",
        ["HA"] = "HAL",
        ["CX"] = "CPA",
        ["BR"] = "EVA",
        ["TG"] = "THA",
        ["MH"] = "MAS",
        ["GA"] = "GIA",
        ["OZ"] = "AAR",
        ["LH"] = "DLH",
        ["BA"] = "BAW",
        ["AF"] = "AFR",
        ["KL"] = "KLM",
        ["AY"] = "FIN",
        ["QF"] = "QFA",
        ["AI"] = "AIC",
        ["TK"] = "THY",
        ["LX"] = "SWR",
        ["OS"] = "AUA",
        ["IB"] = "IBE",
        ["CA"] = "CCA",
        ["MU"] = "CES",
        ["CZ"] = "CSN",
        ["FM"] = "CSH",
        ["MF"] = "CXA",
        ["ZH"] = "CSZ",
        ["HU"] = "CHH",
        ["HO"] = "DKH",
        ["UO"] = "HKE",
        ["HX"] = "CRK",
        ["TR"] = "TGW",
        ["TW"] = "TWB",
        ["7C"] = "JJA",
        ["LJ"] = "JNA",
        ["BX"] = "ABL",
        ["ZE"] = "ESR",
        ["VJ"] = "VJC",
        ["QH"] = "BAV",
        ["JX"] = "SJX",
        ["NQ"] = "AJX"
    };

    private static readonly Dictionary<string, string> IcaoToIata = IataToIcao.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyCollection<string> BuildMatchKeys(string? flightNumber)
    {
        var normalized = Normalize(flightNumber);
        if (normalized.Length == 0)
        {
            return [];
        }

        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { normalized };
        if (TrySplit(normalized, out var prefix, out var suffix))
        {
            if (IataToIcao.TryGetValue(prefix, out var icao))
            {
                keys.Add(icao + suffix);
            }

            if (IcaoToIata.TryGetValue(prefix, out var iata))
            {
                keys.Add(iata + suffix);
            }

            var strippedSuffix = suffix.TrimStart('0');
            if (strippedSuffix.Length > 0 && !string.Equals(strippedSuffix, suffix, StringComparison.Ordinal))
            {
                AddPrefixVariants(keys, prefix, strippedSuffix);
            }
        }

        return keys;
    }

    private static void AddPrefixVariants(HashSet<string> keys, string prefix, string suffix)
    {
        keys.Add(prefix + suffix);
        if (IataToIcao.TryGetValue(prefix, out var icao))
        {
            keys.Add(icao + suffix);
        }

        if (IcaoToIata.TryGetValue(prefix, out var iata))
        {
            keys.Add(iata + suffix);
        }
    }

    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        var builder = new StringBuilder(value.Length);
        foreach (var c in value.Trim().ToUpperInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                builder.Append(c);
            }
        }

        var text = builder.ToString();
        while (text.Length > 0 && char.IsAsciiLetter(text[^1]) && ContainsDigit(text))
        {
            text = text[..^1];
        }

        return text;
    }

    private static bool TrySplit(string value, out string prefix, out string suffix)
    {
        foreach (var candidateLength in new[] { 3, 2 })
        {
            if (value.Length <= candidateLength)
            {
                continue;
            }

            var candidatePrefix = value[..candidateLength];
            var candidateSuffix = value[candidateLength..];
            if ((IataToIcao.ContainsKey(candidatePrefix) || IcaoToIata.ContainsKey(candidatePrefix))
                && candidateSuffix.All(char.IsDigit))
            {
                prefix = candidatePrefix;
                suffix = candidateSuffix;
                return true;
            }
        }

        var split = value.TakeWhile(char.IsAsciiLetter).Count();
        if (split == 0 || split >= value.Length || !value[split..].All(char.IsDigit))
        {
            prefix = "";
            suffix = "";
            return false;
        }

        prefix = value[..split];
        suffix = value[split..];
        return suffix.Any(char.IsDigit);
    }

    private static bool ContainsDigit(string value)
    {
        return value.Any(char.IsDigit);
    }
}
