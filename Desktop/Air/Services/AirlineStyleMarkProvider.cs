using System.Collections.Concurrent;
using System.IO;
using Win_AirMap.Models;

namespace Win_AirMap.Services;

public static class AirlineStyleMarkProvider
{
    private const string RelativeRoot = "Assets/AirlineStyleMarks";
    private static readonly ConcurrentDictionary<AirlineType, string?> Cache = new();
    private static readonly ConcurrentDictionary<AirlineType, string?> ImageUriCache = new();

    public static string? GetRelativeUri(AirlineType airlineType)
    {
        return Cache.GetOrAdd(airlineType, ResolveRelativeUri);
    }

    public static string? GetImageUri(AirlineType airlineType)
    {
        return ImageUriCache.GetOrAdd(airlineType, ResolveImageUri);
    }

    private static string? ResolveRelativeUri(AirlineType airlineType)
    {
        var fileName = FileNameFor(airlineType);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var relative = "/" + RelativeRoot + "/" + fileName;
        var fullPath = Path.Combine(AppContext.BaseDirectory, RelativeRoot.Replace('/', Path.DirectorySeparatorChar), fileName);
        return File.Exists(fullPath) ? relative : null;
    }

    private static string? ResolveImageUri(AirlineType airlineType)
    {
        var fileName = FileNameFor(airlineType);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var fullPath = Path.Combine(AppContext.BaseDirectory, RelativeRoot.Replace('/', Path.DirectorySeparatorChar), fileName);
        return File.Exists(fullPath) ? new Uri(fullPath).AbsoluteUri : null;
    }

    private static string? FileNameFor(AirlineType airlineType)
    {
        return airlineType switch
        {
            AirlineType.JAL => "JAL_style_mark.png",
            AirlineType.ANA => "ANA_style_mark.png",
            AirlineType.SKY => "SKY_style_mark.png",
            AirlineType.AIRDO => "AIRDO_style_mark.png",
            AirlineType.Solaseed => "Solaseed_style_mark.png",
            AirlineType.StarFlyer => "StarFlyer_style_mark.png",
            AirlineType.Peach => "Peach_style_mark.png",
            AirlineType.Jetstar => "Jetstar_style_mark.png",
            AirlineType.Qatar => "Qatar_style_mark.png",
            AirlineType.Emirates => "Emirates_style_mark.png",
            AirlineType.Singapore => "Singapore_style_mark.png",
            AirlineType.KoreanAir => "KoreanAir_style_mark.png",
            AirlineType.VietnamAir => "VietnamAir_style_mark.png",
            AirlineType.Philippine => "Philippine_style_mark.png",
            AirlineType.ChinaAir => "ChinaAir_style_mark.png",
            AirlineType.AirCanada => "AirCanada_style_mark.png",
            AirlineType.American => "American_style_mark.png",
            AirlineType.AirNZ => "AirNZ_style_mark.png",
            AirlineType.SpringAir => "SpringAir_style_mark.png",
            AirlineType.Asiana => "Asiana_style_mark.png",
            AirlineType.EVA => "EVA_style_mark.png",
            AirlineType.TigerairTaiwan => "TigerairTaiwan_style_mark.png",
            AirlineType.CathayPacific => "CathayPacific_style_mark.png",
            AirlineType.HongKongExpress => "HongKongExpress_style_mark.png",
            AirlineType.AirChina => "AirChina_style_mark.png",
            AirlineType.ChinaEastern => "ChinaEastern_style_mark.png",
            AirlineType.ChinaSouthern => "ChinaSouthern_style_mark.png",
            AirlineType.ShanghaiAirlines => "ShanghaiAirlines_style_mark.png",
            AirlineType.JuneyaoAir => "JuneyaoAir_style_mark.png",
            AirlineType.TianjinAirlines => "TianjinAirlines_style_mark.png",
            AirlineType.ThaiAirways => "ThaiAirways_style_mark.png",
            AirlineType.VietJetAir => "VietJetAir_style_mark.png",
            AirlineType.AirAsiaX => "AirAsiaX_style_mark.png",
            AirlineType.GarudaIndonesia => "GarudaIndonesia_style_mark.png",
            AirlineType.TurkishAirlines => "TurkishAirlines_style_mark.png",
            AirlineType.Lufthansa => "Lufthansa_style_mark.png",
            AirlineType.AirFrance => "AirFrance_style_mark.png",
            AirlineType.BritishAirways => "BritishAirways_style_mark.png",
            AirlineType.SAS => "SAS_style_mark.png",
            AirlineType.ITA => "ITA_style_mark.png",
            AirlineType.Finnair => "Finnair_style_mark.png",
            AirlineType.United => "United_style_mark.png",
            AirlineType.Delta => "Delta_style_mark.png",
            AirlineType.Hawaiian => "Hawaiian_style_mark.png",
            AirlineType.Qantas => "Qantas_style_mark.png",
            AirlineType.Scoot => "Scoot_style_mark.png",
            AirlineType.Generic => "Generic_style_mark.png",
            _ => null
        };
    }
}
