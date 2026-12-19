namespace Win_AirMap.Models;

public sealed record AirportRunwayPoint(double Latitude, double Longitude);

public sealed record AirportReference(
    string Code,
    string Name,
    double Latitude,
    double Longitude,
    double ElevationMeters,
    string IataCode = "",
    IReadOnlyList<AirportRunwayPoint>? RunwayPoints = null,
    double LandingSlopeFtPerNm = 353.5)
{
    public IReadOnlyList<LandingRunway> LandingRunways { get; init; } = [];
}

public sealed record LandingRunway(double WidthMeters, LandingRunwayThreshold First, LandingRunwayThreshold Second);

public sealed record LandingRunwayThreshold(
    string Designator, double Latitude, double Longitude, double ElevationFt)
{
    public double? CrossingHeightFt { get; init; }
    public double? GlideSlopeDeg { get; init; }
    public IReadOnlyList<LandingApproachFix> FinalApproachFixes { get; init; } = [];
}

public sealed record LandingApproachFix(string Name, double Latitude, double Longitude);
