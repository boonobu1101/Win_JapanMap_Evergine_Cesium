using Win_AirMap.Models;

namespace Win_AirMap.Services;

public static class AirlineClassifier
{
    private sealed record AirlineMatch(AirlineType AirlineType, string Iata, string Icao, string[] NameTokens);

    private static readonly AirlineMatch[] AdditionalMatches =
    [
        new(AirlineType.Asiana, "OZ", "AAR", ["ASIANA"]),
        new(AirlineType.EVA, "BR", "EVA", ["EVAAIR", "EVA"]),
        new(AirlineType.TigerairTaiwan, "IT", "TTW", ["TIGERAIRTAIWAN", "TIGERAIR"]),
        new(AirlineType.CathayPacific, "CX", "CPA", ["CATHAYPACIFIC", "CATHAY"]),
        new(AirlineType.HongKongExpress, "UO", "HKE", ["HONGKONGEXPRESS", "HKEXPRESS"]),
        new(AirlineType.AirChina, "CA", "CCA", ["AIRCHINA"]),
        new(AirlineType.ChinaEastern, "MU", "CES", ["CHINAEASTERN"]),
        new(AirlineType.ChinaSouthern, "CZ", "CSN", ["CHINASOUTHERN"]),
        new(AirlineType.ShanghaiAirlines, "FM", "CSH", ["SHANGHAIAIRLINES", "SHANGHAI"]),
        new(AirlineType.JuneyaoAir, "HO", "DKH", ["JUNEYAOAIR", "JUNEYAO"]),
        new(AirlineType.TianjinAirlines, "GS", "GCR", ["TIANJINAIRLINES", "TIANJIN"]),
        new(AirlineType.ThaiAirways, "TG", "THA", ["THAIAIRWAYS", "THAI"]),
        new(AirlineType.VietJetAir, "VJ", "VJC", ["VIETJETAIR", "VIETJET"]),
        new(AirlineType.AirAsiaX, "D7", "XAX", ["AIRASIAX"]),
        new(AirlineType.GarudaIndonesia, "GA", "GIA", ["GARUDAINDONESIA", "GARUDA"]),
        new(AirlineType.TurkishAirlines, "TK", "THY", ["TURKISHAIRLINES", "TURKISH"]),
        new(AirlineType.Lufthansa, "LH", "DLH", ["LUFTHANSA"]),
        new(AirlineType.AirFrance, "AF", "AFR", ["AIRFRANCE"]),
        new(AirlineType.BritishAirways, "BA", "BAW", ["BRITISHAIRWAYS", "BRITISH"]),
        new(AirlineType.SAS, "SK", "SAS", ["SCANDINAVIAN", "SASAIRLINES", "SAS"]),
        new(AirlineType.ITA, "AZ", "ITY", ["ITAAIRWAYS", "ITA"]),
        new(AirlineType.Finnair, "AY", "FIN", ["FINNAIR"]),
        new(AirlineType.United, "UA", "UAL", ["UNITED"]),
        new(AirlineType.Delta, "DL", "DAL", ["DELTA"]),
        new(AirlineType.Hawaiian, "HA", "HAL", ["HAWAIIAN"]),
        new(AirlineType.Qantas, "QF", "QFA", ["QANTAS"]),
        new(AirlineType.Scoot, "TR", "TGW", ["SCOOT"])
    ];

    public static AirlineType Classify(string? flight, string? companyText, bool isGround)
    {
        if (isGround)
        {
            return AirlineType.Ground;
        }

        var flightText = Normalize(flight);
        var company = Normalize(companyText);

        return Match(company, allowNameTokens: true) ?? Match(flightText, allowNameTokens: false) ?? AirlineType.Generic;
    }

    private static AirlineType? Match(string value, bool allowNameTokens)
    {
        if (value.Length == 0)
        {
            return null;
        }

        var compact = NormalizeCompact(value);
        foreach (var match in AdditionalMatches)
        {
            if (MatchesAdditionalIcao(compact, match))
            {
                return match.AirlineType;
            }
        }

        if (value.StartsWith("JAL", StringComparison.Ordinal)
            || value.StartsWith("JL", StringComparison.Ordinal)
            || value.StartsWith("JTA", StringComparison.Ordinal)
            || value.StartsWith("JAC", StringComparison.Ordinal)
            || value.StartsWith("RAC", StringComparison.Ordinal))
        {
            return AirlineType.JAL;
        }

        if (value.StartsWith("ANA", StringComparison.Ordinal) || value.StartsWith("NH", StringComparison.Ordinal))
        {
            return AirlineType.ANA;
        }

        if (value.StartsWith("SKY", StringComparison.Ordinal) || value.StartsWith("BC", StringComparison.Ordinal))
        {
            return AirlineType.SKY;
        }

        if (value.StartsWith("ADO", StringComparison.Ordinal) || value.StartsWith("HD", StringComparison.Ordinal))
        {
            return AirlineType.AIRDO;
        }

        if (value.StartsWith("SNA", StringComparison.Ordinal)
            || value.StartsWith("SNJ", StringComparison.Ordinal)
            || value.StartsWith("6J", StringComparison.Ordinal))
        {
            return AirlineType.Solaseed;
        }

        if (value.StartsWith("SFJ", StringComparison.Ordinal) || value.StartsWith("7G", StringComparison.Ordinal))
        {
            return AirlineType.StarFlyer;
        }

        if (value.StartsWith("APJ", StringComparison.Ordinal) || value.StartsWith("MM", StringComparison.Ordinal))
        {
            return AirlineType.Peach;
        }

        if (value.StartsWith("JJP", StringComparison.Ordinal) || value.StartsWith("GK", StringComparison.Ordinal))
        {
            return AirlineType.Jetstar;
        }

        if (value.StartsWith("QTR", StringComparison.Ordinal) || value.StartsWith("QR", StringComparison.Ordinal))
        {
            return AirlineType.Qatar;
        }

        if (value.StartsWith("UAE", StringComparison.Ordinal) || value.StartsWith("EK", StringComparison.Ordinal))
        {
            return AirlineType.Emirates;
        }

        if (value.StartsWith("SIA", StringComparison.Ordinal) || value.StartsWith("SQ", StringComparison.Ordinal))
        {
            return AirlineType.Singapore;
        }

        if (value.StartsWith("KAL", StringComparison.Ordinal) || value.StartsWith("KE", StringComparison.Ordinal))
        {
            return AirlineType.KoreanAir;
        }

        if (value.StartsWith("HVN", StringComparison.Ordinal) || value.StartsWith("VN", StringComparison.Ordinal))
        {
            return AirlineType.VietnamAir;
        }

        if (value.StartsWith("PAL", StringComparison.Ordinal) || value.StartsWith("PR", StringComparison.Ordinal))
        {
            return AirlineType.Philippine;
        }

        if (value.StartsWith("CAL", StringComparison.Ordinal) || value.StartsWith("CI", StringComparison.Ordinal))
        {
            return AirlineType.ChinaAir;
        }

        if (value.StartsWith("ACA", StringComparison.Ordinal) || value.StartsWith("AC", StringComparison.Ordinal))
        {
            return AirlineType.AirCanada;
        }

        if (value.StartsWith("AAL", StringComparison.Ordinal) || value.StartsWith("AA", StringComparison.Ordinal))
        {
            return AirlineType.American;
        }

        if (value.StartsWith("ANZ", StringComparison.Ordinal) || value.StartsWith("NZ", StringComparison.Ordinal))
        {
            return AirlineType.AirNZ;
        }

        if (value.StartsWith("SJO", StringComparison.Ordinal) || value.StartsWith("IJ", StringComparison.Ordinal))
        {
            return AirlineType.SpringAir;
        }

        foreach (var match in AdditionalMatches)
        {
            if (MatchesAdditionalFallback(compact, match, allowNameTokens))
            {
                return match.AirlineType;
            }
        }

        return null;
    }

    private static string Normalize(string? value)
    {
        return (value ?? "").Trim().ToUpperInvariant();
    }

    private static bool MatchesAdditionalIcao(string compact, AirlineMatch match)
        => compact.StartsWith(match.Icao, StringComparison.Ordinal);

    private static bool MatchesAdditionalFallback(string compact, AirlineMatch match, bool allowNameTokens)
    {
        if (compact.Length == 0)
        {
            return false;
        }

        return StartsWithIataFlightNumber(compact, match.Iata)
            || (allowNameTokens && match.NameTokens.Any(token => compact.Contains(token, StringComparison.Ordinal)));
    }

    private static bool StartsWithIataFlightNumber(string value, string iata)
    {
        return value.StartsWith(iata, StringComparison.Ordinal)
            && value.Length > iata.Length
            && char.IsDigit(value[iata.Length]);
    }

    private static string NormalizeCompact(string value)
    {
        return new string(value.Where(char.IsAsciiLetterOrDigit).ToArray());
    }
}
