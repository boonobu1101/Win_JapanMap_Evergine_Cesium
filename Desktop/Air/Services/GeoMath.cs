using System.Globalization;
using System.Numerics;

namespace Win_AirMap.Services;

public static class GeoMath
{
    public const double FeetToMeters = 0.3048;
    public const double NauticalMileToMeters = 1852.0;
    private const double EarthRadiusNm = 3440.065;
    private const double MetersPerDegLat = 111_320.0;

    public static string FormatInvariant(double value, string pattern = "0.########")
        => value.ToString(pattern, CultureInfo.InvariantCulture);

    public static double DistanceNm(double lat1, double lon1, double lat2, double lon2)
    {
        var p1 = DegreesToRadians(lat1);
        var p2 = DegreesToRadians(lat2);
        var dp = DegreesToRadians(lat2 - lat1);
        var dl = DegreesToRadians(lon2 - lon1);

        var a = Math.Sin(dp / 2.0) * Math.Sin(dp / 2.0)
            + Math.Cos(p1) * Math.Cos(p2) * Math.Sin(dl / 2.0) * Math.Sin(dl / 2.0);
        var c = 2.0 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(Math.Max(0.0, 1.0 - a)));
        return EarthRadiusNm * c;
    }

    public static double BearingDeg(double lat1, double lon1, double lat2, double lon2)
    {
        var p1 = DegreesToRadians(lat1);
        var p2 = DegreesToRadians(lat2);
        var dl = DegreesToRadians(lon2 - lon1);
        var y = Math.Sin(dl) * Math.Cos(p2);
        var x = Math.Cos(p1) * Math.Sin(p2) - Math.Sin(p1) * Math.Cos(p2) * Math.Cos(dl);
        return NormalizeDegrees(RadiansToDegrees(Math.Atan2(y, x)));
    }

    public static (double Lat, double Lon) MoveByBearing(double lat, double lon, double bearingDeg, double distanceNm)
    {
        var angularDistance = distanceNm / EarthRadiusNm;
        var bearing = DegreesToRadians(bearingDeg);
        var p1 = DegreesToRadians(lat);
        var l1 = DegreesToRadians(lon);

        var p2 = Math.Asin(Math.Sin(p1) * Math.Cos(angularDistance)
            + Math.Cos(p1) * Math.Sin(angularDistance) * Math.Cos(bearing));
        var l2 = l1 + Math.Atan2(
            Math.Sin(bearing) * Math.Sin(angularDistance) * Math.Cos(p1),
            Math.Cos(angularDistance) - Math.Sin(p1) * Math.Sin(p2));

        return (RadiansToDegrees(p2), NormalizeLongitude(RadiansToDegrees(l2)));
    }

    public static Vector3 ToLocalMeters(
        double lat,
        double lon,
        double? altitudeFt,
        bool isGround,
        double centerLat,
        double centerLon,
        double altitudeScale)
    {
        var metersPerDegLon = MetersPerDegLat * Math.Cos(DegreesToRadians(centerLat));
        var x = (lon - centerLon) * metersPerDegLon;
        var z = (lat - centerLat) * MetersPerDegLat;
        var y = isGround ? 2.0 : Math.Max(0.0, (altitudeFt ?? 0.0) * FeetToMeters * altitudeScale);
        return new Vector3((float)x, (float)y, (float)z);
    }

    public static double Lerp(double a, double b, double t) => a + (b - a) * t;

    public static double? LerpNullable(double? a, double? b, double t)
    {
        if (a is null) return b;
        if (b is null) return a;
        return Lerp(a.Value, b.Value, t);
    }

    public static double? LerpAngle(double? from, double? to, double t)
    {
        if (from is null) return to;
        if (to is null) return from;
        return NormalizeDegrees(from.Value + ShortestAngleDelta(from.Value, to.Value) * t);
    }

    public static double NormalizeDegrees(double value)
    {
        var normalized = value % 360.0;
        return normalized < 0 ? normalized + 360.0 : normalized;
    }

    public static double ShortestAngleDelta(double from, double to)
    {
        var delta = (to - from + 540.0) % 360.0 - 180.0;
        return delta;
    }

    public static DateTime FromEpochSeconds(double seconds)
    {
        if (seconds <= 0) return DateTime.Now;
        return DateTimeOffset.FromUnixTimeMilliseconds((long)(seconds * 1000.0)).LocalDateTime;
    }

    public static DateTime FromEpochMilliseconds(double milliseconds)
    {
        if (milliseconds <= 0) return DateTime.Now;
        return DateTimeOffset.FromUnixTimeMilliseconds((long)milliseconds).LocalDateTime;
    }

    public static double DegreesToRadians(double degrees) => degrees * Math.PI / 180.0;

    private static double RadiansToDegrees(double radians) => radians * 180.0 / Math.PI;

    private static double NormalizeLongitude(double value)
    {
        var normalized = (value + 540.0) % 360.0 - 180.0;
        return normalized;
    }
}
