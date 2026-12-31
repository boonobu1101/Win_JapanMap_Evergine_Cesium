using System.IO;
using Win_AirMap.Models;
using Win_AirMap.Services;
using Win_JapanMap.Services;

internal static partial class Program
{
    private static void TestPositionFreshness(string directory)
    {
        var start = new DateTime(2026,12,31,18,46,4,DateTimeKind.Local);
        var settings = new AppSettings
        {
            CenterLat=35.55, CenterLon=139.79, RadiusNm=120, FetchRadiusMultiplier=3,
            MaxAgeSeconds=120, EnableInterpolation=true, DisplayDelaySeconds=20,
            ShowGround=true, EnableFlightAwareScheduleFilter=false
        };
        var repo = new AircraftRepository(new TrajectoryPatternStore(Path.Combine(directory,"position-patterns.csv")));
        AircraftUpdate Update(int seconds, double? lat, double? lon, bool ground=false) => new()
        {
            Source="FR24", Key="FR24:433219C8", Flight="QR803", TypeCode="B788",
            PositionTime=start.AddSeconds(seconds), DataTime=start.AddSeconds(seconds),
            Lat=lat, Lon=lon, AltitudeFt=ground ? 0 : 28000, TrackDeg=281,
            GroundSpeedKt=ground ? 0 : 390, IsGround=ground
        };
        void Merge(AircraftUpdate update) => repo.MergeRange([update], settings, update.DataTime);
        IReadOnlyList<RenderedAircraft> At(int seconds) => repo.BuildRenderedSnapshot(settings,start.AddSeconds(seconds));

        // QR803 crossing the former 362 NM cut-off. Keep interpolating even
        // when both surrounding positions are outside the old coverage circle.
        Merge(Update(0,35.563164,132.380051));
        Merge(Update(6,35.565491,132.365692));
        Merge(Update(12,35.567863,132.351471));
        var plane=At(29).Single();
        Check(Math.Abs(plane.Lon-(132.365692+132.351471)/2)<1e-6
            && plane.DistanceNm>362 && LargeAircraftSelector.IsEligible(plane,120), "Outside former radius");
        settings.RadiusNm=1;
        Merge(Update(30,null,null));
        Merge(Update(35,double.NaN,129));
        Merge(Update(38,35,181));
        Merge(Update(11,35.5676,132.354));
        plane=At(40).Single();
        Check(plane.PositionAgeSeconds==28 && plane.AgeSeconds==2 && plane.Lon==132.351471,
            "Metadata, invalid and out-of-order packets cannot renew a fix");
        Merge(Update(132,null,null));
        Check(At(132).Count==1 && At(133).Count==0,"Position lifetime independent of data lifetime");
        Merge(Update(134,35.61,132.11));
        Check(At(134).Single().Lon==132.11 && At(155).Single().Lon==132.11,"Recovery after stale position");

        repo.Clear();
        Merge(Update(0,36.26,129.58));
        Merge(Update(121,36.26,129.58));
        Check(At(121).Count==0, "Repeated airborne coordinates");
        Merge(Update(122,36.27,129.56));
        Check(At(122).Single().Lon==129.56 && At(142).Single().PositionAgeSeconds==20,"Moving again");
        repo.Clear();
        Merge(Update(0,35.55,139.79,true));
        Merge(Update(121,35.55,139.79,true));
        Check(At(121).Single().IsGround,"Parked aircraft can report the same fix");
        settings.HelicopterBlockRegexStrict="^QR803$";
        Check(At(122).Count==0,"Filter rule changes apply immediately");
        settings.HelicopterBlockRegexStrict="^OTHER$";
        Check(At(123).Count==1,"Filter cache releases changed rule");

        static RenderedAircraft Target(double age, double fixAge) => new()
        {
            Key="test", Flight="ANA803", TypeCode="B788", Lat=35.55, Lon=139.79,
            GroundSpeedKt=150, TrackDeg=90, AltitudeFt=1000, DisplayOpacity=1,
            AgeSeconds=age, PositionAgeSeconds=fixAge, DisplayState=AircraftDisplayState.ClimbOut
        };
        foreach(var (age,fixAge,expected) in new[] { (0d,120d,true), (0,121,false),
            (121,0,false), (1,double.NaN,false), (1,-1,false) })
        {
            var target=Target(age,fixAge);
            Check(LargeAircraftSelector.IsEligible(target,120)==expected
                && AirportTourVisitCamera.FindOrbitTargets([target],true,120,true).ContainsKey("RJTT")==expected,
                "Orbit position freshness");
        }
        Console.WriteLine("PASS unbounded positions, delayed interpolation, independent fix age, recovery and Orbit filters");
    }
}
