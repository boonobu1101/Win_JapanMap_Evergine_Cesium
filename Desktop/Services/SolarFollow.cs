using CommonGeoRenderer;

namespace Win_JapanMap.Services;

internal readonly record struct SolarFollow(DateTimeOffset Reference, bool Rising)
{
    internal const double HorizonOffset = 8;
    internal string Name => Rising ? "朝日" : "夕日";

    private static double Horizon(double height)
    {
        const double radius = AtmosphereState.PlanetRadiusMetres;
        return -Math.Acos(radius / (radius + Math.Max(0, height))) * 180 / Math.PI;
    }

    // Anchor a forced preview to the requested half of the local solar day.
    internal static SolarFollow Preview(DateTimeOffset now, double lat, double lon, double height, bool rising)
    {
        var offset = TimeSpan.FromMinutes(lon*4);
        var date = (now.UtcDateTime + offset).Date;
        var noon = new DateTimeOffset(date.AddHours(12) - offset, TimeSpan.Zero);
        var time = FindTime(noon.AddHours(rising ? -6 : 6), 6, rising, lat, lon, Horizon(height));
        return new(time, rising);
    }

    internal static SolarFollow? NearEvent(DateTimeOffset now, double lat, double lon, double height)
    {
        double horizon = Horizon(height);
        bool before = FlightLighting.Elevation(now.AddMinutes(-30), lat, lon) >= horizon;
        bool after = FlightLighting.Elevation(now.AddMinutes(30), lat, lon) >= horizon;
        return before == after ? null : new(now, after);
    }

    private static DateTimeOffset FindTime(DateTimeOffset reference, int hours, bool rising, double lat, double lon, double desired)
    {
        var low = reference.AddHours(-hours);
        var high = reference.AddHours(hours);
        for (int i = 0; i < 22; i++)
        {
            var mid = low + (high - low) / 2;
            if ((FlightLighting.Elevation(mid, lat, lon) < desired) == rising) low = mid;
            else high = mid;
        }
        return low + (high - low) / 2;
    }

    internal (DateTimeOffset Time, double Pitch, double Yaw) Sample(double elapsed, double lat, double lon, double height)
    {
        const double approach = LargeAircraftFollowPath.ApproachSeconds;
        double t = Math.Clamp((elapsed - approach) / (LargeAircraftFollowPath.DurationSeconds - approach), 0, 1);
        double horizon = Horizon(height);
        // Allow the enlarged disc (vertical radius ~1.52 degrees) to clear
        // the horizon even with 0.57 degrees of refraction at sea level.
        double desired = horizon + double.Lerp(-2.2, 4, Rising ? t : 1-t);
        var time = FindTime(Reference, 2, Rising, lat, lon, desired);
        var sun = FlightLighting.Sun(time, lat, lon).Direction;
        // Leave space above the fuselage for the disc, keeping the aircraft centred.
        double u = Math.Clamp(elapsed / approach, 0, 1);
        return (time, double.Lerp(75, HorizonOffset - horizon, u*u*(3-2*u)), -Math.Atan2(sun.X, sun.Y));
    }
}
