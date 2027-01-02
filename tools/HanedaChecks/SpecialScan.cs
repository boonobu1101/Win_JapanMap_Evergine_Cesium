using Win_AirMap.Models;
using Win_JapanMap.Services;
using System.IO;
using System.IO.Compression;
using System.Text.Json;

internal static partial class Program
{
    private sealed record SnapshotForScan(AircraftUpdate[] Updates);
    private static void ScanSpecialFlights(string root, string cache)
    {
        _ = System.Windows.Application.Current ?? new System.Windows.Application();
        var history = new FlightRouteHistory();
        history.Load(root,new DateTime(2027,1,1),cache,default);
        foreach (var (day,from,to) in new[]{("20270101",1600,2245),("20270102",1200,2030)})
        {
            var detector = new SpecialFlightDetector(history);
            var first = new HashSet<(string,string)>();
            var ids = new HashSet<string>();
            var landings = new Dictionary<string,(string Expected, string? Observed)>();
            int count=0;
            foreach(var f in Directory.GetFiles(Path.Combine(root,day),"*.zip").Order())
            {
                int hhmm=int.Parse(Path.GetFileName(f).Split('-')[3]);
                if(hhmm<from || hhmm>=to)continue;
                using var zip=ZipFile.OpenRead(f);
                foreach(var e in zip.Entries.Where(e=>e.FullName.StartsWith("polling/")).OrderBy(e=>e.Name).Where((_,i)=>i%4==0))
                {
                    using var stream=e.Open();
                    var poll=JsonSerializer.Deserialize<SnapshotForScan>(stream);
                    if(poll?.Updates==null) continue;
                    foreach(var fix in poll.Updates)
                    {
                        if(fix.Lat is not {} lat || fix.Lon is not {} lon || fix.Flight.Length==0)continue;
                        ids.Add(fix.Key);
                        count++;
                        var plane=new RenderedAircraft{Key=fix.Key,Flight=fix.Flight,Lat=lat,Lon=lon,AltitudeFt=fix.AltitudeFt,
                            GroundSpeedKt=fix.GroundSpeedKt,TrackDeg=fix.TrackDeg,IsGround=fix.IsGround==true};
                        if(plane.IsGround && landings.TryGetValue(fix.Key,out var arrival) && arrival.Observed == null &&
                            FlightRouteHistory.Nearest(lat,lon,6) is {} a) landings[fix.Key]=(arrival.Expected,a.Code);
                        if(detector.Observe(plane,fix.PositionTime) is {} hit && JapanOutline.Allows(plane,20) &&
                            first.Add((fix.Key,hit.EventId)))
                        {
                            if(hit.Alternate != null && (hit.EventId == "return" || hit.EventId.StartsWith("alternate:")))
                                landings[fix.Key]=(hit.Alternate.Code,null);
                            Console.WriteLine($"{day} {fix.PositionTime:HH:mm:ss} {fix.Key} {fix.Flight} {hit.EventId} {hit.Caption}");
                        }
                    }
                }
            }
            Console.WriteLine($"{day} {count} positions {ids.Count} keys {first.Count} events");
            Check(count > 0, "No polling records " + day);
            foreach(var (id,result) in landings)
                Console.WriteLine($"Arrival check {id} expected={result.Expected} observed={result.Observed ?? "missing"}");
            Console.WriteLine($"Matched subsequent ground observations: {landings.Values.Count(r=>r.Observed==r.Expected)}/{landings.Count}");
        }
    }
}
