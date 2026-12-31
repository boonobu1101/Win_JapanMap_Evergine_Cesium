using System.Numerics;
using Win_JapanMap.Settings;

namespace Win_JapanMap.Services;

// Focus in metres east/north/above the airport. As in TerrainPass, angles are
// radians, yaw is measured from south towards east and tilt is eye elevation.
internal readonly record struct AirportFilmPose(double East, double North, double Height,
    double Distance, double Yaw, double Tilt, double LookUp, double Roll = 0);

internal sealed class AirportFilmPath
{
    private const double Rad = Math.PI / 180;
    private readonly AirportFilmMode mode;
    private readonly AirportFilmEnvironment environment;
    private readonly AirportFilmPose framing;
    private readonly int side;
    private readonly Vector2 threshold, axis, middle, national;
    private readonly double length, runwayYaw, glide;
    private double? previousTargetYaw;
    private readonly Vector2 tower;

    internal AirportFilmPath(AirportTourShot shot, AirportFilmMode mode, AirportFilmEnvironment environment, Random random)
    {
        this.mode = mode;
        this.environment = environment;
        var path = AirportApproachPath.For(shot);
        framing = new(0, 0, 0, path.Destination.Distance, path.Yaw, path.Tilt, path.LookUp);
        side = random.Next(2) == 0 ? 1 : -1;
        var airport = shot.Airport;
        double lonScale = 111320 * Math.Cos(airport.Latitude * Rad);
        Vector2 Local(double latitude, double longitude) =>
            new((float)((longitude - airport.Longitude) * lonScale), (float)((latitude - airport.Latitude) * 111320));
        national = Local(36, 137);

        // Pick a real runway once per visit. Use its nearer-facing end so the
        // pull-up does not have to turn 180 degrees to reach the tour framing.
        var runways = LandingAltitudeProfileCatalog.RunwaysFor(airport.Code);
        if (runways.Count > 0)
        {
            var runway = runways[random.Next(runways.Count)];
            var first = runway.First;
            var second = runway.Second;
            var start = Local(first.Latitude, first.Longitude);
            var end = Local(second.Latitude, second.Longitude);
            if (Vector2.Dot(end - start, Forward(framing.Yaw)) < 0)
            {
                (start, end) = (end, start);
                first = second;
            }
            threshold = start;
            middle = (start + end) * .5f;
            length = Vector2.Distance(start, end);
            glide = Math.Clamp(first.GlideSlopeDeg ?? 3, 2.5, 4) * Rad;
        }
        if (length < 100)
        {
            // Only used for a site with no usable runway coordinates.
            length = 2000;
            threshold = -1000 * Forward(framing.Yaw);
            middle = default;
            glide = 3 * Rad;
        }
        axis = Vector2.Normalize(middle - threshold);
        var across = new Vector2(axis.Y, -axis.X);
        runwayYaw = Near(-Math.Atan2(axis.X, axis.Y), framing.Yaw);
        // Approach the tower from the nearer side of the runway, then keep it fixed.
        tower = middle + across * (Vector2.Dot(across, Forward(framing.Yaw)) > 0 ? -1350 : 1350);
    }

    private static Vector2 Forward(double yaw) => new(-(float)Math.Sin(yaw), (float)Math.Cos(yaw));
    private static double Near(double angle, double reference) => reference + Math.IEEERemainder(angle - reference, Math.Tau);
    private static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t*t*(3 - 2*t);
    }

    private static AirportFilmPose Aim(Vector2 focus, double yaw, double radius, double height) =>
        new(focus.X, focus.Y, 0, double.Hypot(radius, height), yaw, Math.Atan2(height, radius), 0);

    // Interpolate zoom logarithmically and angles on their unwrapped branch.
    private static AirportFilmPose Mix(AirportFilmPose a, AirportFilmPose b, double t)
    {
        if (t <= 0) return a;
        if (t >= 1) return b;
        return new(double.Lerp(a.East, b.East, t), double.Lerp(a.North, b.North, t), double.Lerp(a.Height, b.Height, t),
            a.Distance * Math.Pow(b.Distance / a.Distance, t), double.Lerp(a.Yaw, b.Yaw, t),
            double.Lerp(a.Tilt, b.Tilt, t), double.Lerp(a.LookUp, b.LookUp, t), double.Lerp(a.Roll, b.Roll, t));
    }

    internal AirportFilmPose Sample(double progress, AirportFilmTarget? target = null)
    {
        double t = Math.Clamp(progress, 0, 1);
        if (mode <= AirportFilmMode.Bank)
            return t >= 1 ? framing : Approach(t);
        if (t <= 0) return framing;
        if (mode == AirportFilmMode.PullAway)
        {
            // Keep the airport centred until the regional map is visible.
            double zoom = Ease(t);
            double pan = Ease((zoom - .65) / .35);
            return Mix(framing, new(0, 0, 0, 3_600_000, Near(0, framing.Yaw), 87*Rad, 0), zoom)
                with { East = national.X * pan, North = national.Y * pan };
        }

        // Start with the exact pose where the independently chosen approach
        // ended. Ease into the next move before continuing along the runway.
        double u = Ease((t - .30) / .70);
        var pose = Stay(u, target);
        double entry = mode is AirportFilmMode.Tower or AirportFilmMode.Departure ? .45 : .40;
        return Mix(framing, pose, Ease(t / entry));
    }

    internal AirportFilmPose ReturnToAirport(AirportFilmPose last, double progress) =>
        Mix(last,framing with { Yaw=Near(framing.Yaw,last.Yaw) },Ease(progress));

    private AirportFilmPose Approach(double t)
    {
        double yaw = framing.Yaw;
        double blend = Ease(t);
        double radius = Math.Max(30000, framing.Distance * 1.45);
        double close = Math.Max(2500, framing.Distance * .85);
        switch (mode)
        {
            case AirportFilmMode.Landing:
                return Landing(t);
            case AirportFilmMode.Horizontal:
                if (environment.Twilight)
                    yaw = double.Lerp(Near(-environment.SunBearing * Rad, yaw), yaw, Ease((t-.25)/.75));
                return Mix(Aim(default, yaw, double.Lerp(radius, close, blend), 420), framing, Ease((t-.58)/.42));
            case AirportFilmMode.Slide:
                // A straight lateral dolly, keeping the airport in view as
                // the camera passes the centreline and slows on the other side.
                double lateral = side * Math.Max(14500, framing.Distance) * (1 - 1.5*blend);
                double forward = double.Lerp(Math.Max(9500, close), close, blend);
                return Mix(Aim(default, yaw + Math.Atan2(lateral, forward), double.Hypot(forward, lateral), 1600),
                    framing, Ease((t-.55)/.45));
            case AirportFilmMode.Spiral:
                var high = new AirportFilmPose(0, 0, 0, Math.Max(65000, framing.Distance*2),
                    yaw + side*155*Rad, 52*Rad, 0);
                return Mix(high, framing, blend);
            case AirportFilmMode.Horizon:
                // Relative to the airport tangent plane, the far eye starts
                // below the horizon and rises above it on the way in.
                double far = Math.Max(85000, framing.Distance*1.6);
                var reveal = Aim(default, yaw, double.Lerp(far, close, blend),
                    double.Lerp(-430, 980, Ease(t/.65)));
                return Mix(reveal, framing, Ease((t-.45)/.55));
            case AirportFilmMode.Sea:
            case AirportFilmMode.City:
                bool sea = mode == AirportFilmMode.Sea;
                double? bearing = sea ? environment.SeaBearing : environment.CityBearing;
                double incoming = bearing.HasValue ? Near(Math.PI - bearing.Value*Rad, yaw) : yaw;
                double range = double.Lerp(sea ? 12000 : 20000, sea ? 2800 : 4500, Ease(t/.8));
                // In the city, look down into the foreground at first, then
                // transfer the focus to the airport. Stay near sea level offshore.
                double lead = sea ? 0 : 10500 * (1 - Ease(t/.65));
                var low = Aim(-Forward(incoming) * (float)lead, incoming, range-lead, sea ? 75 : 2800);
                return Mix(low, framing, Ease((t-.4)/.6));
            case AirportFilmMode.Cloud:
                // Descend through the cloud cell sampled immediately over the
                // airport, then pull back even for a major-airport overview.
                double height = LargeAircraftOrbitPath.Travel(42000, 220, t/.62);
                return Mix(Aim(default, yaw, 160, height), framing, Ease((t-.62)/.38));
            case AirportFilmMode.Bank:
                var turn = Mix(Aim(default, yaw + side*75*Rad, radius, 1450), framing, blend);
                return turn with { Roll = side*7*Rad * Math.Pow(Math.Sin(t*Math.PI), 2) };
            default:
                return framing;
        }
    }

    private AirportFilmPose Landing(double t)
    {
        // First three quarters: 20 km, ~12 km, ~5 km, then 30 m above the
        // threshold. Carry the same forward velocity into the fly-over.
        double f = t/.75;
        double exit = Math.Max(0, (t-.75)/.25);
        double remaining = f < 1 ? 20000*(1-f)*(1-.35*f) : -13000/3d * exit*(1-.5*exit);
        double height = double.Hypot(30, Math.Max(0, remaining) * Math.Tan(glide));
        double aimAhead = Math.Min(1000, length*.45) + .5*(double.Hypot(remaining, 100)-remaining);
        var pose = Aim(threshold + axis * (float)aimAhead, runwayYaw, remaining + aimAhead, height);
        return Mix(pose, framing, Ease(exit));
    }

    private AirportFilmPose Stay(double u, AirportFilmTarget? target)
    {
        switch (mode)
        {
            case AirportFilmMode.RunwayAlong:
                var point = threshold + axis * (float)(length * u);
                double inward = runwayYaw + (runwayYaw > framing.Yaw ? -1 : 1) * Math.PI/2;
                return Aim(point, inward, 720, 390);
            case AirportFilmMode.RunwayAcross:
                // Offset down the runway to avoid a singular straight-down
                // look when the camera crosses the centreline.
                double sweep = Math.Atan2(1700, 790) * (runwayYaw > framing.Yaw ? -1 : 1) * (1 - 2*u);
                return Aim(middle, runwayYaw + sweep, 790 / Math.Cos(sweep), 460);
            case AirportFilmMode.Terminal:
                var terminal = environment.Terminal ?? (East: 0d, North: 0d);
                var next = environment.NextStand ?? terminal;
                double pan = Ease((u-.12)/.76);
                var stand = new Vector2((float)double.Lerp(terminal.East,next.East,pan),
                    (float)double.Lerp(terminal.North,next.North,pan));
                return Aim(stand, framing.Yaw + side*110*Rad*u,
                    900 - 300*Math.Sin(Math.PI*u), 310);
            case AirportFilmMode.LowOrbit:
                return Aim(default, framing.Yaw + side*105*Rad*u, 2600, 220);
            case AirportFilmMode.WaveOrbit:
                return Aim(default, framing.Yaw + side*125*Rad*u, 3400, 975 - 700*Math.Cos(Math.Tau*u));
            case AirportFilmMode.Tower when target is {} plane:
                double dx = tower.X - plane.East, dy = tower.Y - plane.North;
                double horizontal = Math.Max(80, double.Hypot(dx, dy));
                double dz = 175 - plane.Height;
                return new(plane.East, plane.North, plane.Height, double.Hypot(horizontal, dz),
                    FollowYaw(Math.Atan2(dx, -dy)), Math.Atan2(dz, horizontal), 0);
            case AirportFilmMode.Departure when target is {} departing:
                return new(departing.East, departing.North, departing.Height, double.Lerp(1450, 850, u),
                    FollowYaw((-departing.Track + side*22)*Rad), double.Lerp(12, 5, u)*Rad, 0);
            default:
                return framing;
        }
    }

    private double FollowYaw(double angle)
    {
        // A moving subject can pass the angle seam during the entry blend.
        double continuous = Near(angle, previousTargetYaw ?? framing.Yaw);
        previousTargetYaw = continuous;
        return continuous;
    }
}
