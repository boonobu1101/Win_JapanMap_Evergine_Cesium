namespace Win_JapanMap.Services;

internal enum AircraftShotKind
{
    Over, Under, Front, Back, Diagonal, Wave, Free,
    Overtake, HeadOn, Top, Belly, Tail, Spiral, Flyby, PullAway
}

// Bearings are measured clockwise from the nose. Draw all random parameters once,
// before preloading, so sampling a shot never depends on frame rate.
internal sealed record LargeAircraftShot(AircraftShotKind Kind, int Side, double StartBearing,
    double StartPitch, double StartDistance, double Phase)
{
    private const double Approach = LargeAircraftFollowPath.ApproachSeconds;
    private const double Rad = Math.PI / 180;
    private static readonly AircraftShotKind[] Kinds = Enum.GetValues<AircraftShotKind>();
    internal double TotalSeconds => Approach + (Kind switch
    {
        AircraftShotKind.Flyby => 90,
        AircraftShotKind.Over or AircraftShotKind.Under or AircraftShotKind.Front or
            AircraftShotKind.Back or AircraftShotKind.Diagonal => 180,
        _ => 150
    });

    internal static LargeAircraftShot Choose(Random random, double speedKt, double sideDistance,
        AircraftShotKind? requested = null)
    {
        var kind = requested ?? Kinds[random.Next(Kinds.Length)];
        int side = random.Next(2) == 0 ? 1 : -1;
        // The seven orbits use either the original side approach or the adjacent
        // 40-degree-grid view of the close approach.
        bool wide = kind <= AircraftShotKind.Free && random.Next(2) == 0;
        double bearing = wide ? 90 : 80;
        double pitch = wide ? 5 : random.NextDouble() * 17;
        double distance = wide ? sideDistance : 500 + random.NextDouble() * 200;
        switch (kind)
        {
            case AircraftShotKind.Overtake: bearing = 160; distance = 1200; break;
            case AircraftShotKind.HeadOn: bearing = 0; distance = 1200; break;
            case AircraftShotKind.Top: bearing = 180; break;
            case AircraftShotKind.Tail: bearing = 180; pitch = 5; distance = 1200; break;
            case AircraftShotKind.Spiral: bearing = random.Next(9) * 40; distance = 1200; pitch = 17; break;
            case AircraftShotKind.Flyby:
                // About 40 seconds ahead, one half that distance to the side.
                bearing = Math.Atan(.5) / Rad;
                distance = Math.Clamp(speedKt * (1852d / 3600) * 40, 1500, 16000) * Math.Sqrt(1.25);
                pitch = 5;
                break;
            case AircraftShotKind.PullAway: bearing = random.Next(9) * 40; distance = 500; break;
        }
        return new(kind, side, side * bearing, pitch, distance, random.NextDouble() * Math.Tau);
    }

    internal static float ClearTerrain(float tilt, float distance, float altitude, float terrain)
    {
        // Keep the eye at least 100 m above terrain, never cross the vertical.
        float minimum = (terrain + 100 - altitude) / distance;
        return minimum <= MathF.Sin(tilt) ? tilt : MathF.Asin(Math.Min(.99f, minimum));
    }

    private static double Ease(double t) => t * t * (3 - 2 * t);

    // Mostly uniform rotation, easing over the first and last ten percent.
    private static double Sweep(double t) =>
        t < .1 ? t*t/.18 : t > .9 ? 1-(1-t)*(1-t)/.18 : (t-.05)/.9;

    internal (double Distance, double Pitch, double Yaw) Sample(double elapsed, double track, double flybyLead = 1, AircraftZoom? zoom = null)
    {
        double t = Math.Clamp(elapsed / Approach, 0, 1);
        double u = Math.Clamp((elapsed - Approach) / (TotalSeconds - Approach), 0, 1);
        double a = Sweep(u);
        double bearing = StartBearing;
        double pitch = double.Lerp(75, StartPitch, Ease(t));
        double approachRange = Kind == AircraftShotKind.Flyby ? Math.Max(500, StartDistance * flybyLead) : StartDistance;
        double range = LargeAircraftOrbitPath.Travel(zoom?.Start ?? 100_000, approachRange, t);
        if (Kind == AircraftShotKind.Spiral)
            bearing += Side * 65 * Sweep(t);

        if (u > 0)
        {
            // A slow push in and out. Only the first leg starts at the approach distance.
            double seconds = Math.Min(elapsed, TotalSeconds) - Approach;
            if (Kind <= AircraftShotKind.Free)
            {
                int cycle = (int)(seconds / 100);
                double leg = seconds % 100;
                range = leg < 50 ? LargeAircraftOrbitPath.Travel(cycle == 0 ? StartDistance : zoom?.Retreat(cycle - 1) ?? 1200, 500, leg / 50)
                    : LargeAircraftOrbitPath.Travel(500, zoom?.Retreat(cycle) ?? 1200, (leg - 50) / 50);
            }
            double arch = Math.Sin(Math.PI * a);
            switch (Kind)
            {
                case AircraftShotKind.Over:
                case AircraftShotKind.Under:
                    bearing += Side * 180 * a;
                    pitch = double.Lerp(StartPitch, Kind == AircraftShotKind.Over ? 80 : -70,
                        Sweep(2 * Math.Min(u, 1-u)));
                    break;
                case AircraftShotKind.Front:
                case AircraftShotKind.Back:
                    bearing += Side * (Kind == AircraftShotKind.Front ? -180 : 180) * a;
                    pitch += 8 * arch;
                    break;
                case AircraftShotKind.Diagonal:
                    bearing -= Side * 190 * a;
                    pitch += 34 * Math.Sin(Math.Tau * a);
                    break;
                case AircraftShotKind.Wave:
                    bearing += Side * 145 * a;
                    pitch += 13 * Math.Sin(2 * Math.Tau * a);
                    break;
                case AircraftShotKind.Free:
                    bearing += Side * (82 * a + 24 * arch * Math.Cos(Math.PI * a + Phase));
                    pitch += 44 * arch * Math.Sin(Math.PI * a + Phase);
                    break;
                case AircraftShotKind.Overtake:
                case AircraftShotKind.HeadOn:
                    bearing = double.Lerp(StartBearing, Side * (Kind == AircraftShotKind.Overtake ? 30 : 165), a);
                    double outer = u <= .5 ? StartDistance : zoom?.Retreat(0) ?? StartDistance;
                    range = double.Lerp(outer, 500, arch);
                    pitch = double.Lerp(StartPitch, 2, arch);
                    break;
                case AircraftShotKind.Top:
                case AircraftShotKind.Belly:
                    pitch = double.Lerp(StartPitch, Kind == AircraftShotKind.Top ? 88 : -70, Ease(Math.Min(1, u * 1.5)));
                    range = LargeAircraftOrbitPath.Travel(StartDistance, 650, u);
                    break;
                case AircraftShotKind.Tail:
                    pitch = double.Lerp(StartPitch, 0, Ease(u));
                    range = LargeAircraftOrbitPath.Travel(StartDistance, 500, u);
                    break;
                case AircraftShotKind.Spiral:
                    bearing += Side * 150 * a;
                    pitch = double.Lerp(StartPitch, 0, Ease(u));
                    range = LargeAircraftOrbitPath.Travel(StartDistance, 500, u);
                    break;
                case AircraftShotKind.Flyby:
                    range = approachRange; // Live displacement is applied by FlybyAnchor.
                    break;
                case AircraftShotKind.PullAway:
                    range = LargeAircraftOrbitPath.Travel(StartDistance, 2_500_000, u);
                    pitch = double.Lerp(StartPitch, 84, Ease(u));
                    break;
            }
        }
        return (range, pitch, (180 - track - bearing) * Rad);
    }
}

// A real geographic anchor, independent of heading changes and playback speed.
// The camera pans to follow the interpolated aircraft as it passes the anchor.
internal readonly record struct FlybyAnchor(double Lat, double Lon, double Height)
{
    private const double MetresPerDegree = 6378137 * Math.PI / 180;
    private static double LongitudeScale(double lat) => MetresPerDegree * Math.Cos(lat * Math.PI / 180);

    internal static FlybyAnchor Place(double lat, double lon, double height,
        (double Distance, double Pitch, double Yaw) pose)
    {
        double tilt = pose.Pitch * Math.PI / 180;
        double radius = pose.Distance * Math.Cos(tilt);
        return new(lat - radius * Math.Cos(pose.Yaw) / MetresPerDegree,
            lon + radius * Math.Sin(pose.Yaw) / LongitudeScale(lat), height + pose.Distance * Math.Sin(tilt));
    }

    internal (double Distance, double Pitch, double Yaw) LookAt(double lat, double lon, double height)
    {
        double east = (Lon - lon) * LongitudeScale(lat), north = (Lat - lat) * MetresPerDegree;
        double horizontal = double.Hypot(east, north);
        double pitch = Math.Atan2(Height - height, horizontal) * 180 / Math.PI;
        return (Math.Max(500, double.Hypot(horizontal, Height - height)), Math.Clamp(pitch, -70, 80), Math.Atan2(east, -north));
    }
}
