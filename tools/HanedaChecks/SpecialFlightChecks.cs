using System.IO;
using Win_AirMap.Models;
using Win_AirMap.Services;
using Win_JapanMap;
using Win_JapanMap.Services;
using Win_JapanMap.Settings;

internal static partial class Program
{
    private static void TestSpecialFlights(string directory)
    {
        TestFlightManeuvers();
        var h = new FlightRouteHistory();
        var monitor = new SpecialFlightDetector(h);
        var start = DateTime.UnixEpoch;
        static RenderedAircraft Flight(string key, string destination, string changed = "", string label = "CTS",
            string id = "NH001", double age = 0, double lon = 139.72) => new()
        {
            Key = key, Flight = id, ReceivedOrigin = "RJTT", ReceivedDestination = destination,
            DestinationAirportCode = label, DivertedToAirportCode = changed, TypeCode = "B738",
            Lat = 35.68, Lon = lon, TrackDeg = 0, AltitudeFt = 12000, GroundSpeedKt = 240,
            AgeSeconds = age, PositionAgeSeconds = age
        };
        var diverted = Flight("A","CTS","HKD");
        var change = monitor.Observe(diverted,start)!;
        Check(change is { Priority: 100, Destination.Code: "RJCC", Alternate.Code: "RJCH" } &&
            change.Caption.Contains("ダイバート") && change.Caption.Contains("受信"),"Reported diversion priority and caption");
        Check(monitor.Observe(Flight("A","CTS"),start.AddSeconds(6)) == null,"Cancelled diversion");
        Check(monitor.Observe(Flight("A","CTS",label:"ITM"),start.AddSeconds(12)) == null,
            "Schedule-only change must not divert");
        Check(monitor.Observe(Flight("A","RJCC"),start.AddSeconds(18)) == null,"ICAO/IATA aliases");
        var update = Flight("A","KIX");
        Check(monitor.Observe(update,start.AddSeconds(24)) == null &&
              monitor.Observe(update,start.AddSeconds(42)) is { EventId:"reported:KIX", Destination.Code:"RJCC" },
            "Sustained received destination change");
        Check(monitor.Observe(Flight("A","KIX",id:"NH002"),start.AddSeconds(48)) == null,"Changed flight identity");
        Check(monitor.Observe(Flight("B","CTS","HND"),start)?.Caption.Contains("引き返し") == true,
            "Received return to origin");
        for (int i=0;i<=390;i++) change = monitor.Observe(diverted,start.AddSeconds(60+i*10))!;
        Check(change.Track.Count == 361 && change.Track[^1].Time - change.Track[0].Time == TimeSpan.FromHours(1),
            "Bounded 60-minute snapshot independent of ordinary trails");
        Check(monitor.Observe(diverted,start)!.Track.Count == 1,"Rewind clears previous flight track");

        var hold = Flight("B","CTS");
        var hits = new Dictionary<string,SpecialFlightInfo> {
            ["A"] = change, ["B"] = change with { EventId = "oval", Priority = 60 }
        };
        var filmed = new Dictionary<(string,string),DateTime>();
        RenderedAircraft? Pick(params RenderedAircraft[] planes) =>
            GeoPreview.PickSpecial(planes, p=>hits.GetValueOrDefault(p.Key),filmed,start,120,20);
        Check(!LargeAircraftSelector.IsEligible(diverted,120) && Pick(hold,diverted)==diverted,
            "Diversion outranks waiting aircraft, narrow-body override is scoped");
        Check(Pick(Flight("A","CTS",age:130),hold)==hold && Pick(Flight("A","CTS",lon:148))==null,
            "Special selection respects freshness and land range");
        filmed[("A",change.EventId)] = start;
        Check(Pick(hold,diverted)==hold,"Same event cooldown");
        hits["A"] = change with { EventId = "reported:KIX" };
        Check(Pick(hold,diverted)==diverted,"A different event can be filmed immediately");
        var tour = new AirportTourSettings { SpecialFlightSelectionEnableBit=true, AircraftOrbitEnableBit=true };
        var rng = new Random(24);
        var history = new TourHistory();
        var regular = Flight("C","CTS");
        var traffic = GeoPreview.OrdinaryTraffic([hold,regular,diverted], p=>hits.GetValueOrDefault(p.Key));
        Check(traffic.Count == 1 && traffic[0] == regular, "Ordinary draw cannot reselect either special flight");
        var camera = TourSelection.Draw(tour,rng,false,false,diverted,null,history);
        Check(camera?.Mode == AirportTourCameraMode.LargeAircraftOrbit,"Special flight tracking camera");
        var airport = new TourSelection(AirportTourCameraMode.Airport);
        var local = new TourSelection(AirportTourCameraMode.AircraftOrbit);
        foreach (var (airportWeight,aircraftWeight) in new[] { (30,20),(1,99),(99,1) })
        {
            tour.AirportGroup.Weight = airportWeight;
            tour.AircraftGroup.Weight = aircraftWeight;
            int chosen = 0;
            for (int i=0; i<100000; i++)
            {
                var ordinary = TourSelection.Draw(tour,rng,true,true,null,null,history);
                if (TourSelection.ChooseSpecial(tour,rng,history,true,ordinary,camera)) chosen++;
            }
            Check(Math.Abs(chosen-50000) <= 600,"Special share depends on ordinary weights");
            Console.WriteLine($"PASS special draw {airportWeight}:{aircraftWeight} {chosen}/100000 eligible cuts");
        }
        Check(TourSelection.ChooseSpecial(tour,rng,history,false,null,camera) &&
            !TourSelection.ChooseSpecial(tour,rng,history,true,local,null),"Only one group has a camera");
        tour.TourBalanceEnableBit = true;
        tour.MaxConsecutiveAircraft = tour.MaxConsecutiveAirports = 2;
        history.Record(tour,local);
        history.Record(tour,local);
        for(int i=0;i<100;i++)
            Check(!TourSelection.ChooseSpecial(tour,rng,history,true,airport,camera),"Mandatory airport");
        history.Record(tour,airport);
        history.Record(tour,airport);
        Check(TourSelection.ChooseSpecial(tour,rng,history,true,airport,camera),"Mandatory aircraft if no ordinary aircraft");
        tour.AircraftGroup.EnableBit = false;
        Check(!TourSelection.ChooseSpecial(tour,rng,history,true,airport,camera),"Disabled aircraft group");
        tour.AircraftGroup.EnableBit = true;
        tour.SpecialFlightSelectionEnableBit = false;
        Check(!TourSelection.ChooseSpecial(tour,rng,history,true,airport,camera),"Special selection OFF");

        // An omitted feed field leaves the route unchanged. An explicit empty string clears it.
        string path = Path.Combine(directory,"polling.jsonl");
        File.WriteAllText(path,"""
            {"Kind":"polling","PollTime":"2027-01-01T10:10:10","Updates":[{"Key":"X","DivertedToAirportCode":"HKD"},{"Key":"Y"},{"Key":"Z","DivertedToAirportCode":""}]}
            """);
        var replay = new DataPlaybackService().LoadPollingBatchesAsync(path,default).GetAwaiter().GetResult();
        Check(replay.Single().Updates.Select(x=>x.DivertedToAirportCode).SequenceEqual(new string?[]{"HKD", null, ""}),
            "Playback preserves route availability");
        Console.WriteLine("PASS special flight reports, history bound, priorities, camera selection and replay fields");
    }
}
