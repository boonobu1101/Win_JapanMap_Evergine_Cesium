using Win_JapanMap.Services;
using Win_JapanMap.Settings;

internal static partial class Program
{
    private static void TestAirportFilmPaths()
    {
        const double rad = Math.PI / 180;
        var random = new Random(27681);
        var planner = new AirportTourPlanner(random);
        var settings = new AirportTourSettings
        {
            MajorAirportOverviewEnableBit = true,
            MajorAirportStandardViewEnableBit = true,
            MajorAirportZoomEnableBit = true
        };
        var sky = new AirportFilmEnvironment(Cloudy:true, Twilight:true, SunBearing:72,
            SeaBearing:105, CityBearing:234, Terminal:(360,-243));
        var target = new AirportFilmTarget(680,-876,120,345);
        static (double East, double North, double Height) Eye(AirportFilmPose p)
        {
            double r = p.Distance * Math.Cos(p.Tilt);
            return (p.East + r*Math.Sin(p.Yaw), p.North - r*Math.Cos(p.Yaw), p.Height + p.Distance*Math.Sin(p.Tilt));
        }

        int count = 0;
        foreach (var airport in AirportTourPlanner.Airports)
        foreach (int slot in AirportTourPlanner.MajorAirportCodes.Contains(airport.Code) ? new[] {0,1,2,4} : new[] {0})
        {
            var shot = planner.PlanSpecifiedShot(airport,settings,4,slot,true);
            var frame = AirportApproachPath.For(shot);
            var junction = new AirportFilmPose(0,0,0,frame.Destination.Distance,frame.Yaw,frame.Tilt,frame.LookUp);
            foreach (var mode in Enum.GetValues<AirportFilmMode>().Where(m=>m>=AirportFilmMode.Horizontal))
            {
                var path = new AirportFilmPath(shot, mode, sky, random);
                bool approach = mode <= AirportFilmMode.Bank;
                Check(path.Sample(approach ? 1 : 0, target) == junction, "Airport film join");
                var first = path.Sample(0, target);
                var p = first;
                for (int step = 1; step <= 600; step++)
                {
                    var next = path.Sample(step/600d, target);
                    Check(double.IsFinite(next.East + next.North + next.Height + next.Distance + next.Yaw +
                        next.Tilt + next.LookUp + next.Roll) && next.Distance > 0 && Math.Abs(next.Tilt)<Math.PI/2,
                        "Airport film finite camera");
                    Check(Math.Abs(Math.Log(next.Distance/p.Distance))<.06 && Math.Abs(next.Yaw-p.Yaw)<.05 &&
                        Math.Abs(next.Tilt-p.Tilt)<.03 && Math.Abs(next.Roll-p.Roll)<.01, "Airport film continuity");
                    p = next;
                }
                if (mode == AirportFilmMode.Landing)
                {
                    var entry = Eye(path.Sample(.75));
                    var runways = LandingAltitudeProfileCatalog.RunwaysFor(airport.Code);
                    Check(Math.Abs(entry.Height-30)<.001 && Math.Abs(Eye(first).Height-1050)<400, "Landing height");
                    if (runways.Count>0)
                        Check(runways.SelectMany(r=>new[]{r.First,r.Second}).Any(threshold=>
                            Math.Abs(entry.East-(threshold.Longitude-airport.Longitude)*111320*Math.Cos(airport.Latitude*rad))<.5 &&
                            Math.Abs(entry.North-(threshold.Latitude-airport.Latitude)*111320)<.5), "Landing over threshold");
                }
                count++;
            }
        }

        var haneda = AirportTourPlanner.Airports.Single(a=>a.Code=="RJTT");
        var normal = new AirportTourShot(haneda, 359, -30, 3500, 10, false, 6000);
        AirportFilmPath PathFor(AirportFilmMode mode) => new(normal, mode, sky, random);
        var sea = Eye(PathFor(AirportFilmMode.Sea).Sample(0));
        Check(Math.Abs(sea.Height-75)<.01 && Math.Abs(sea.East-12000*Math.Sin(105*rad))<.01, "Sea corridor");
        var city = Eye(PathFor(AirportFilmMode.City).Sample(0));
        Check(Math.Abs(city.East-20000*Math.Sin(234*rad))<.01 && city.Height>2500, "City corridor");
        var horizontal = PathFor(AirportFilmMode.Horizontal);
        Check(Math.Abs(Eye(horizontal.Sample(.5)).Height-420)<.01 &&
            Math.Abs(Math.IEEERemainder(horizontal.Sample(0).Yaw+72*rad,Math.Tau))<1e-6, "Sunlit side approach");
        var bank = PathFor(AirportFilmMode.Bank);
        Check(Math.Abs(bank.Sample(.5).Roll)>6*rad && bank.Sample(1).Roll==0, "Bank and level out");
        var cloud = PathFor(AirportFilmMode.Cloud);
        Check(Eye(cloud.Sample(0)).Height>40000 && Eye(cloud.Sample(.62)).Height<250, "Cloud dive");
        var tower = PathFor(AirportFilmMode.Tower);
        var before = Eye(tower.Sample(.5, target));
        var after = Eye(tower.Sample(.9, target with {East=-3000, North=2000, Height=1000}));
        Check(double.Hypot(before.East-after.East, before.North-after.North)<.01 &&
            Math.Abs(before.Height-after.Height)<.01, "Tower stays fixed as aircraft moves");
        var climb = PathFor(AirportFilmMode.Departure);
        double heading = climb.Sample(.5,target with {Track=359}).Yaw;
        var tail = climb.Sample(.6,target with {Track=1,Height=350});
        Check(Math.Abs(heading-tail.Yaw)<3*rad && tail.Height==350 && tail.East==target.East, "Departure tracks across north");
        var terminal = PathFor(AirportFilmMode.Terminal).Sample(1);
        Check(terminal.East==360 && terminal.North== -243, "Terminal focus");
        var second=new AirportFilmPath(normal,AirportFilmMode.Terminal,sky with {NextStand=(700, -650)},random);
        Check(second.Sample(1).East==700 && second.Sample(1).North== -650, "Terminal visits next stand");
        var lost=climb.ReturnToAirport(tail,1);
        Check(climb.ReturnToAirport(tail,0)==tail && lost.Distance==climb.Sample(0).Distance &&
            lost.East==0 && lost.North==0 && Math.Abs(lost.Yaw-tail.Yaw)<=Math.PI, "Lost target returns to airport");
        var wave = PathFor(AirportFilmMode.WaveOrbit);
        Check(Math.Abs(Eye(wave.Sample(.65)).Height-Eye(wave.Sample(1)).Height-1400)<.01, "Airport orbit height change");
        Check(PathFor(AirportFilmMode.PullAway).Sample(1).Distance>3000000, "Pull away to nationwide view");
        Console.WriteLine($"PASS {count} airport paths, all airports and major slots, runway thresholds, framing and continuity");
    }
}
