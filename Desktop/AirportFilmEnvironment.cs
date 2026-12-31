using CommonGeoRenderer;
using Win_AirMap.Models;
using Win_AirMap.Services;
using Win_JapanMap.Services;

namespace Win_JapanMap;

internal sealed partial class GeoPane
{
    internal AirportFilmEnvironment FilmEnvironment(TourAirport airport, IReadOnlyList<RenderedAircraft> traffic,
        DateTimeOffset now, double maxAgeSeconds = AirportTourPlanner.PresenceMaxAgeSeconds)
    {
        var settings = DesktopApp.Rendering;
        return AirportFilmConditions.At(airport, traffic, now, renderer.Style, cloudLayer,
            settings.HimawariCloudsEnableBit, settings.HimawariPrecipitationEnableBit, maxAgeSeconds);
    }
}

internal sealed partial class HimawariLayer
{
    // Reuse the exact raster the destination will show, including a completed
    // preload which has not yet been published. Never wait on the pipe here.
    internal (bool Cloudy, bool Rain) FilmWeather(TourAirport airport)
    {
        if (prepared?.Ready.IsCompletedSuccessfully == true && prepared.Ready.Result.Data is {} image &&
            SampleAirport(ToPatch(image), airport) is {} next) return next;
        return SampleAirport(patch, airport) ?? SampleAirport(patch?.Distant, airport) ?? default;
    }

    internal static (bool Cloudy, bool Rain)? SampleAirport(HimawariClouds? image, TourAirport airport)
    {
        if (image == null) return null;
        int x = (int)Math.Floor((airport.Longitude - image.West) * image.Width / (image.East - image.West));
        int y = (int)Math.Floor((image.North - airport.Latitude) * image.Height / (image.North - image.South));
        if ((uint)x >= image.Width || (uint)y >= image.Height) return null;
        int i = (y * image.Width + x) * 4;
        // A clear cell may still have a nominal top height. Weather-only
        // transfers have no cloud raster. Rain and snow are separate channels.
        bool cloudy = image.Rgba.Length != 0 && image.Rgba[i+3] > 0 &&
            image.Rgba[i] * (20000d / 255) > airport.ElevationMeters;
        return (cloudy, image.Weather is {} weather && weather[i] > 0);
    }
}

internal static class AirportFilmConditions
{
    internal static AirportFilmEnvironment At(TourAirport airport, IReadOnlyList<RenderedAircraft> traffic,
        DateTimeOffset now, FlightStyle style, HimawariLayer? layer = null, bool clouds = true, bool precipitation = true,
        double maxAgeSeconds = AirportTourPlanner.PresenceMaxAgeSeconds)
    {
        var (cloudy, rain) = layer?.FilmWeather(airport) ?? default;
        var sun = FlightLighting.Sun(now, airport.Latitude, airport.Longitude);
        double bearing = GeoMath.NormalizeDegrees(Math.Atan2(sun.Direction.X, sun.Direction.Y) * 180 / Math.PI);
        bool forcedNight = style.Night && style.ForceNight;
        bool twilight = style.Atmosphere && !forcedNight &&
            SolarFollow.NearEvent(now, airport.Latitude, airport.Longitude, airport.ElevationMeters).HasValue;
        var location=Terminal(airport, style.Ground ? traffic : [], maxAgeSeconds, out var nextStand);
        return new(clouds && cloudy, precipitation && rain,
            forcedNight || (!twilight && sun.Elevation < -.83), twilight, bearing,
            SeaBearing(airport.Code), CityBearing(airport), location, nextStand);
    }

    // Airport-to-camera bearings, precomputed against the renderer's SeaAtlas
    // land mask. Check a +/-12 degree corridor up to 12 km offshore. Keep the
    // inland airports out of this draw and avoid a second copy of the atlas.
    private static double? SeaBearing(string code) => code switch
    {
        "RJTT" => 95, "RJBB" => 315, "RJGG" => 250, "RJBE" => 180, "RJFR" => 100,
        "ROAH" => 270, "RJFU" => 325, "RJFO" => 30, "RJFM" => 85, "RJDC" => 90,
        "RJSS" => 105, "RJSN" => 35, "RJOM" => 245, "RJOK" => 145, "RJFS" => 160,
        "RJCW" => 320, "RJER" => 325, "RJEB" => 45, "RJSY" => 290, "RJTO" => 290,
        "RJAN" => 70, "RJTQ" => 135, "RJOR" => 0, "RJDO" => 195,
        "RJDB" => 80, "RJFC" => 0, "RJKA" => 105, "RJKI" => 290, "RJKN" => 225,
        "RJKB" => 65, "RORY" => 0, "RORA" => 20, "ROKJ" => 230, "RORK" => 50,
        "RORS" => 255, "RORT" => 260, "ROIG" => 85, "RORH" => 30, "ROYN" => 0,
        "RJNK" => 325, "RJOH" => 65, "RJOI" => 100, "RJOS" => 70,
        _ => null
    };

    private static double? CityBearing(TourAirport airport)
    {
        // Aim the approach through a labelled urban centre on the 20 km leg.
        double best = double.MaxValue;
        double? bearing = null;
        foreach (var place in JapanPlaces.All)
        {
            if (Math.Abs(place.Lat - airport.Latitude) > .2 || Math.Abs(place.Lon - airport.Longitude) > .3) continue;
            double metres = GeoMath.DistanceNm(airport.Latitude, airport.Longitude, place.Lat, place.Lon) * GeoMath.NauticalMileToMeters;
            if (metres is < 2000 or > 20000) continue;
            double score = metres + place.Tier * 3500;
            if (score >= best) continue;
            best = score;
            bearing = GeoMath.BearingDeg(airport.Latitude, airport.Longitude, place.Lat, place.Lon);
        }
        return bearing;
    }

    private static (double East, double North)? Terminal(TourAirport airport, IReadOnlyList<RenderedAircraft> traffic,
        double maxAgeSeconds, out (double East,double North)? nextStand)
    {
        // Model origins (sites.json) and main apron centroids from the bundled
        // major-airport-lighting-osm.json. A parked aircraft takes precedence.
        (double Lon, double Lat)? site = airport.Code switch
        {
            "RJTT" => (139.78,35.55), "RJAA" => (140.385692,35.763559), "RJBB" => (135.244789,34.434513),
            "RJGG" => (136.811539,34.858522), "RJFF" => (130.448749,33.593455),
            "RJCC" => (141.682643,42.784858), "ROAH" => (127.649069,26.20942),
            _ => null
        };
        var centre = GeoMath.ToLocalMeters(site?.Lat ?? airport.Latitude, site?.Lon ?? airport.Longitude,
            null, true, airport.Latitude, airport.Longitude, 1);
        (double, double)? focus = site.HasValue ? (centre.X, centre.Z) : null;
        nextStand = null;
        double nearest = double.MaxValue;
        double farthest = 100*100;
        foreach (var plane in traffic)
        {
            if (!plane.IsGround || plane.DisplayOpacity <= 0 || plane.GroundSpeedKt is not (>= 0 and <= 1) ||
                plane.DisplayState is AircraftDisplayState.TakeoffRoll or AircraftDisplayState.LandingRoll ||
                !plane.IsFresh(maxAgeSeconds) ||
                !double.IsFinite(plane.Lat + plane.Lon) || Math.Abs(plane.Lat-airport.Latitude) > .03 ||
                Math.Abs(plane.Lon-airport.Longitude) > .04) continue;
            var point = GeoMath.ToLocalMeters(plane.Lat, plane.Lon, null, true, airport.Latitude, airport.Longitude, 1);
            if (point.LengthSquared() > 3000 * 3000) continue;
            double d = (point - centre).LengthSquared();
            if (d > farthest && d < 1800*1800)
            {
                farthest = d;
                nextStand = (point.X,point.Z);
            }
            if (d >= nearest) continue;
            nearest = d;
            focus = (point.X, point.Z);
        }
        if (focus == nextStand) nextStand=null;
        return focus;
    }
}
