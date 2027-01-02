using Win_AirMap.Models;
using Win_AirMap.Services;

namespace Win_JapanMap.Services;

// Owned by one flight. No frame references or unbounded position lists.
internal sealed class FlightManeuvers
{
    internal int GoArounds { get; private set; }
    internal TourAirport? Approach { get; private set; }
    internal DateTime LastGoAround { get; private set; }
    internal int Laps => HoldingMinutes >= 10 && laps >= 2 ? laps : 0;
    internal int HoldingMinutes => laps >= 2 ? (int)(last - entered).TotalMinutes : 0;
    internal bool Oval => Laps > 0 && ovalLaps >= 2;

    private DateTime last, lowAt, entered, lastTurn;
    private double descentPeak, low;
    private TourAirport? final;
    private double latitude, longitude, course = double.NaN;
    private int laps, ovalLaps, direction;
    private double centerLat, centerLon, radius;
    private Circuit circuit;

    internal void Observe(RenderedAircraft plane, DateTime now)
    {
        if (now <= last) return;
        var seconds = (now - last).TotalSeconds;
        last = now;
        if (seconds > 90 || plane.IsGround)
        {
            final = null;
            descentPeak = 0;
            course = double.NaN;
            LeaveHold();
        }
        if (plane.IsGround || plane.IsPositionEstimated || !double.IsFinite(plane.Lat + plane.Lon)) return;
        if (plane.AltitudeFt is double feet && double.IsFinite(feet)) CheckFinal(plane, feet, now, seconds);
        if (plane.GroundSpeedKt is < 75 || plane.AltitudeFt is < 1800)
        {
            LeaveHold();
            course = double.NaN;
            return;
        }

        double xScale = 111 * Math.Cos(plane.Lat * Math.PI / 180);
        double dx = (plane.Lon - longitude) * xScale, dy = (plane.Lat - latitude) * 111;
        if (dx * dx + dy * dy < .0025 && double.IsFinite(course)) return;
        double heading = plane.TrackDeg is double track && double.IsFinite(track)
            ? track : Math.Atan2(dx, dy) * 180 / Math.PI;
        double previous = course;
        (latitude, longitude, course) = (plane.Lat, plane.Lon, heading);
        if (!double.IsFinite(previous)) return;
        var delta = Math.IEEERemainder(heading - previous, 360);
        if (Math.Abs(delta) > 100 || now - lastTurn > TimeSpan.FromMinutes(4) ||
            (laps > 0 && Distance(centerLat, centerLon, xScale) > radius * 1.7 + 3))
            LeaveHold();
        if (Math.Abs(delta) > 100) return;
        if (Math.Abs(delta) >= 3) lastTurn = now;
        if (circuit.Count == 0)
        {
            if (laps == 0 && lastTurn != now) return;
            circuit = new() { Start = now, Lat = latitude, Lon = longitude, Scale = xScale };
            if (laps == 0) entered = now;
            delta = 0;
        }
        circuit.Add(latitude, longitude, delta);
        var elapsed = (now - circuit.Start).TotalSeconds;
        if (elapsed > 900 || circuit.Length > 150 || (laps > 0 && circuit.Turn * direction < -60))
        {
            LeaveHold();
            return;
        }
        if (Math.Abs(circuit.Turn) < 350) return;
        // A winding approach or a succession of S-turns is not a closed lap.
        int sign = Math.Sign(circuit.Turn);
        if (elapsed < 100 || circuit.Length < 8 || circuit.TotalTurn > 520 ||
            Distance(circuit.Lat, circuit.Lon, xScale) > circuit.Length * .22 ||
            (laps > 0 && sign != direction))
        {
            LeaveHold();
            return;
        }
        var nextLat = circuit.Lat + circuit.SumY / circuit.Count / 111;
        var nextLon = circuit.Lon + circuit.SumX / circuit.Count / circuit.Scale;
        if (laps > 0 && GeoMath.DistanceNm(centerLat, centerLon, nextLat, nextLon) * 1.852 > radius + 2)
        {
            LeaveHold();
            return;
        }
        (centerLat, centerLon, direction) = (nextLat, nextLon, sign);
        radius = circuit.Length / (2 * Math.PI);
        laps++;
        if (circuit.IsElongated()) ovalLaps++;
        circuit = default;
    }

    private double Distance(double lat, double lon, double scale)
    {
        double x = (lon - longitude) * scale, y = (lat - latitude) * 111;
        return Math.Sqrt(x * x + y * y);
    }

    private void LeaveHold()
    {
        laps = ovalLaps = 0;
        circuit = default;
    }

    private struct Circuit
    {
        public DateTime Start;
        public int Count;
        public double Lat, Lon, Scale, SumX, SumY, Turn, TotalTurn, Length;
        private double xx, yy, xy, lastX, lastY;

        public void Add(double lat, double lon, double turn)
        {
            double x = (lon - Lon) * Scale, y = (lat - Lat) * 111;
            Length += Math.Sqrt((x-lastX)*(x-lastX) + (y-lastY)*(y-lastY));
            (lastX, lastY) = (x, y);
            Turn += turn;
            TotalTurn += Math.Abs(turn);
            SumX += x; SumY += y;
            xx += x*x; yy += y*y; xy += x*y;
            Count++;
        }

        // Principal-axis ratio, independent of the orientation of the racetrack.
        public readonly bool IsElongated()
        {
            double a = xx - SumX * SumX / Count, b = yy - SumY * SumY / Count, c = xy - SumX * SumY / Count;
            double d = Math.Sqrt((a-b)*(a-b) + 4*c*c);
            return a+b+d >= 1.4 * 1.4 * (a+b-d);
        }
    }

    private void CheckFinal(RenderedAircraft plane, double feet, DateTime now, double seconds)
    {
        // Require a preceding descent, a low point close to an airport, then
        // a substantial climb away from that low point. Never count a takeoff.
        descentPeak = Math.Max(feet, descentPeak - 2 * seconds);
        if (plane.GroundSpeedKt is < 70)
        {
            final = null;
            descentPeak = feet;
            return;
        }
        if (final != null && (now - lowAt).TotalSeconds > 180) final = null;
        if (final != null && feet >= low + 1100 && (now - lowAt).TotalSeconds >= 12)
        {
            GoArounds++;
            Approach = final;
            LastGoAround = now;
            final = null;
            descentPeak = feet;
            return;
        }
        if (feet > 3700 || descentPeak - feet < 850 || (final != null && feet >= low)) return;
        double nearest = 7;
        foreach (var airport in AirportTourPlanner.Airports)
        {
            if (Math.Abs(plane.Lat - airport.Latitude) > .07 || Math.Abs(plane.Lon - airport.Longitude) > .11 ||
                feet - airport.ElevationMeters * 3.28084 is < -300 or > 1350) continue;
            double km = GeoMath.DistanceNm(plane.Lat, plane.Lon, airport.Latitude, airport.Longitude) * 1.852;
            if (km >= nearest) continue;
            nearest = km;
            (final, lowAt, low) = (airport, now, feet);
        }
    }
}
