using Win_AirMap.Models;
using Win_JapanMap.Services;

internal static partial class Program
{
    private static void TestFlightManeuvers()
    {
        var start = DateTime.UnixEpoch;
        static RenderedAircraft Fix(double x, double y, double heading, double feet = 12000) => new()
        {
            Lat = 42 + y / 111, Lon = 141 + x / 82.49, GroundSpeedKt = 230,
            AltitudeFt = feet, TrackDeg = heading
        };
        foreach (var ratio in new[] { 1d, 2d })
        foreach (int sign in new[] { -1, 1 })
        {
            var track = new FlightManeuvers();
            for (int i = 0; i <= 200; i++)
            {
                double t = sign * i * Math.PI / 30;
                double x = 5 * ratio * Math.Cos(t), y = 5 * Math.Sin(t);
                // Rotate the test orbit 45 degrees to exercise covariance.
                double heading = Math.Atan2(-sign * ratio * Math.Sin(t), sign * Math.Cos(t)) * 180 / Math.PI;
                var plane = Fix((x+y)*.7071, (y-x)*.7071, heading+45);
                track.Observe(plane, start.AddSeconds(i*6));
                if (i < 100) Check(track.Laps == 0, "Short turn classified as holding");
            }
            Check(track.Laps >= 3 && track.HoldingMinutes >= 18 && track.Oval == (ratio > 1),
                "Repeated circle vs oval, either direction");
            for (int i = 1; i <= 60; i++)
                track.Observe(Fix(.8*i, 0, 90), start.AddSeconds((200+i)*6));
            Check(track.Laps == 0 && !track.Oval, "Holding continued after leaving the area");
        }
        var drift = new FlightManeuvers();
        for (int i = 0; i <= 180; i++)
        {
            drift.Observe(Fix(i, 2*Math.Sin(i*.1), 90+30*Math.Cos(i*.1)), start.AddSeconds(i*6));
            Check(drift.Laps == 0, "Enroute S-turn classified as holding");
        }

        var airport = AirportTourPlanner.Airports.First(a => a.IataCode == "FSZ");
        var approach = new FlightManeuvers();
        void Pass(int offset, params int[] heights)
        {
            foreach (var height in heights)
            {
                approach.Observe(new RenderedAircraft
                {
                    Lat = airport.Latitude, Lon = airport.Longitude + .01,
                    AltitudeFt = airport.ElevationMeters * 3.28084 + height,
                    GroundSpeedKt = 135, TrackDeg = 290
                }, start.AddSeconds(offset));
                offset += 12;
            }
        }
        Pass(0, 50, 350, 900, 1500, 2300);
        Check(approach.GoArounds == 0, "Takeoff classified as go-around");
        Pass(90, 2000, 1400, 950, 650, 800, 1250, 1950, 2600);
        Check(approach.GoArounds == 1 && approach.Approach == airport, "First go-around");
        Pass(960, 2500, 1400, 950, 650, 800, 1250, 1950, 2600);
        Check(approach.GoArounds == 2 && approach.LastGoAround == start.AddSeconds(1032), "Second go-around");
        Console.WriteLine("PASS circular and oval holding, exit, S-turns, takeoff and repeated go-arounds");
    }
}
