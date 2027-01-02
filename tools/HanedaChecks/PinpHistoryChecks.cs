using System.Diagnostics;
using Win_AirMap.Models;
using Win_JapanMap;
using Win_JapanMap.Services;

internal static partial class Program
{
    // Local JST polling recordings. No playback or live settings are modified.
    private static void TestPinpHistory(string root)
    {
        using var process = Process.GetCurrentProcess();
        using var player = new HimaPinp(() => { });
        using var history = new PinpTrackHistory();
        Verify("BC177","4335193E",new(2027,1,1,22,0,0),35.82404,140.18373,180);
        Verify("7C1603","4337827C",new(2027,1,2,18,45,0),35.55634,140.55788,120);
        Verify("NH1071","433741DA",new(2027,1,2,14,45,0),35.57238,140.17456,70);

        var rewind = new DateTime(2027,1,1,21,0,0);
        var earlier = new RenderedAircraft { Key="FR24:4335193E", Flight="BC177", Lat=41.44229, Lon=141.91379 };
        var special = new SpecialFlightInfo("待機",1,"test",[new(earlier.Lat,earlier.Lon,32350,false,Time:rewind)],null,null,null);
        SpecialFlightInfo? Rewind() => history.Update(earlier,special,root,true,rewind,20);
        Check(Rewind()==special,"rewind drops later data");
        history.Stop();
        Rewind();
        Check(SpinWait.SpinUntil(() => !history.Loading,30000),"reselection timeout");
        var replay = Rewind();
        Check(replay is { EventId: "test", Track.Count: > 200 } && replay.Track.All(p=>p.Time<=rewind),"rewind and cancel");
        var archive = new PinpTrackArchive();
        Check(archive.Read(root,new() { Key=earlier.Key,Flight="OTHER" },rewind,default).Count==0,"different flight");
        Check(archive.Read(root,earlier,rewind,default,rewind.AddMinutes(-2)).All(p=>p.Time>=rewind.AddMinutes(-2)),"incremental");
        Console.WriteLine("PinP rewind, cancellation, special overlay, flight boundary and incremental read passed");

        void Verify(string flight,string id,DateTime now,double lat,double lon,int minutes)
        {
            var plane = new RenderedAircraft { Key="FR24:"+id, Flight=flight, Lat=lat, Lon=lon, AltitudeFt=5000,
                GeoTrackPoints = [new(lat,lon,5000,false,Time:now)] };
            SpecialFlightInfo? Read() => history.Update(plane,null,root,true,now,20);
            int before = history.Reads;
            var cpu = process.TotalProcessorTime;
            var watch = Stopwatch.StartNew();
            Read();
            Check(SpinWait.SpinUntil(() => !history.Loading,30000),"archive timeout");
            var result = Read() ?? throw new InvalidOperationException(flight+" missing");
            watch.Stop();
            var elapsed = (process.TotalProcessorTime-cpu).TotalMilliseconds;
            var track = result.Track;
            var span = now-track[0].Time!.Value;
            Console.WriteLine($"{flight} {track.Count} points {track[0].Time:HH:mm:ss}-{now:HH:mm:ss} {span.TotalMinutes:F1} min wall={watch.ElapsedMilliseconds}ms CPU={elapsed:F1}ms");
            Check(span.TotalMinutes >= minutes && span.TotalHours <= 24,"duration "+flight);
            Check(track[^1].Time == now && track.Zip(track.Skip(1)).All(x=>x.First.Time<x.Second.Time),"ordered and no future");
            var view = new HimaPinp.View("",lat,lon,75,100,640,360);
            var fit = HimaPinp.FitFlightMap(view,result);
            Check(fit.Distance>100 && HimaPinp.FitFlightMap(view,result,fit)==fit,"route fit");
            Check(track.Count(p=>p.AltitudeFt>0) > track.Count/2,"recorded altitudes");
            player.DrawTrail(fit,plane,result);
            cpu = process.TotalProcessorTime;
            watch.Restart();
            for (int i=0;i<100;i++) player.DrawTrail(fit,plane,result);
            Console.WriteLine($"100 trail rasterizations 640x360 wall={watch.ElapsedMilliseconds}ms CPU={(process.TotalProcessorTime-cpu).TotalMilliseconds:F1}ms");
            history.Stop();
            cpu = process.TotalProcessorTime;
            watch.Restart();
            for (int i=0;i<1000;i++)
            {
                var cached = Read();
                Check(cached?.Track.Count==track.Count,"cached length");
                Check(HimaPinp.FitFlightMap(view,cached!,fit)==fit,"stable map");
            }
            Console.WriteLine($"cache and map fit 1000 updates wall={watch.ElapsedMilliseconds}ms CPU={(process.TotalProcessorTime-cpu).TotalMilliseconds:F1}ms");
            Check(history.Reads == before+1,"no duplicate I/O");
        }
    }
}
