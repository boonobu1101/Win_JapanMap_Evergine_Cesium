using System.IO;
using System.Text.Json;
using System.Windows.Interop;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Win_AirMap.Models;
using Win_AirMap.Services;
using Win_JapanMap.Aircraft;
using AircraftUpdate = Win_AirMap.Models.AircraftUpdate;

internal static partial class Program
{
    private static void TestAirportVehicles(string directory)
    {
        var now = new DateTime(2026,12,22,8,5,20,DateTimeKind.Local);
        var settings = new AppSettings { CenterLat=35.55, CenterLon=139.78, ShowGround=true,
            MaxAgeSeconds=120, HideGroundTest=true, EnableInterpolation=false };
        var repository = new AircraftRepository(new TrajectoryPatternStore(Path.Combine(directory,"inspection.csv")));
        AircraftUpdate Update(string id, string type, string category, string flight, double speed=8.2) => new()
        {
            Key=id, Flight=flight, TypeCode=type, Category=category, IsGround=true,
            Source="FI", PositionTime=now, DataTime=now, Lat=35.55, Lon=139.78,
            GroundSpeedKt=speed, TrackDeg=0, Reg=type is "GND" or "TWR" ? type : ""
        };
        repository.MergeRange([
            Update("87ADAC","GND","C2","TEST"), Update("87ADA8","GND","","TEST"),
            Update("87AAD4","","",""), Update("SERVICE","","","DENKI002"),
            Update("FAST","VEH","17","UNJYO5",55), Update("RESCUE","","C1","CAR1"),
            Update("87AAEA","TWR","C2",""), Update("tower","","C3",""), Update("fixed","GRND","19",""),
            Update("test","","","TEST"), Update("PLANE","B738","A3","ANA793")
        ],settings,now);
        using var relay = JsonDocument.Parse("""
            {"fetchedAt":"2026-12-22T08:05:20","aircraft":[{"key":"FR24:12AB","typeCode":"GRND","isGround":false,
            "altitudeFt":900,"lat":35.55,"lon":139.78,"groundSpeedKt":11}]}
            """);
        repository.MergeRange(ApiClient.ParseFr24Relay(relay.RootElement,120,now).Updates,settings,now);
        var traffic = repository.BuildRenderedSnapshot(settings,now);
        var visible = JapanFlightVisibility.FilterVisibleAircraft(traffic,false);
        var vehicles = visible.Where(a=>a.Key!="PLANE").ToArray();
        Check(vehicles.Select(a=>a.Key).Order().SequenceEqual(
            new[]{"87ADAC","87ADA8","87AAD4","SERVICE","FAST","RESCUE","FR24:12AB"}.Order()),
            "Airport vehicles, tower exclusions and unrelated ground test filter: "+string.Join(",",visible.Select(a=>a.Key)));
        Check(vehicles.All(a=>a.IsGround && a.DisplayState==AircraftDisplayState.Ground &&
            JapanAircraftClassifier.Classify(a)==AircraftObjectClassification.AirportVehicle),
            "An airport vehicle must never become an arrival or departure");
        Check(visible.Any(a=>a.Key=="PLANE"),"Ground aircraft lost");
        settings.ShowGround=false;
        Check(repository.BuildRenderedSnapshot(settings,now).Count==0,"Ground data OFF");
        settings.ShowGround=true;
        Check(repository.BuildRenderedSnapshot(settings,now.AddSeconds(121)).Count==0,"Expired ground traffic");

        var adapter = new GeoAircraftAdapter();
        var style = new FlightStyle { Models=true, Labels=true, Lights=true, Ground=true, AircraftHeadlights=true,
            GroundShadows=true, AircraftGear=true, AircraftCabinLights=true, AirlineLivery=true };
        var poses = adapter.ConvertFrame(visible,true,style).ToDictionary(p=>p.Key);
        var car = poses["87ADAC"];
        Check(car.Decoration?.Label=="点検車 87ADAC\n8kt" && poses["87ADA8"].Decoration?.Label=="点検車 87ADA8\n8kt"
            && poses["SERVICE"].Decoration?.Label.StartsWith("点検車 DENKI002\n")==true, "Distinct ground vehicle labels");
        Check(vehicles.All(a=>ReferenceEquals(poses[a.Key].Model,car.Model)) &&
            car.Ground && car.Taxiing && car.Model.LengthMetres is > 4 and < 6 && car.Livery==null &&
            car.ForwardLight==AircraftForwardLight.Taxi && poses["FAST"].ForwardLight==AircraftForwardLight.Taxi &&
            poses["PLANE"].Model.RoofBeaconRatio==null && poses["PLANE"].Model.LengthMetres>20,
            "Share inspection vehicle mesh, keep aircraft unchanged");
        Check(adapter.ConvertFrame(vehicles,true,style with { Ground=false }).Length==0,"Ground setting OFF");
        var simple = adapter.ConvertFrame(vehicles,false,style with { Readable=false, HighPrecisionModels=false });
        Check(simple.All(p=>ReferenceEquals(p.Model,car.Model) && p.Decoration!.Label.Contains("点検車")),
            "Vehicle without type-specific or readable labels");

        string saved = Path.Combine(directory,"derived.jsonl");
        File.WriteAllText(saved,"""
            {"Kind":"derived","Aircraft":[{"Key":"van","Category":"17","Lat":35.55,"Lon":139.78,"Flight":"SISETU1"},{"Key":"mast","Category":"18","Lat":35.55,"Lon":139.78}]}
            """);
        var replay = new DataPlaybackService().LoadDerivedFramesAsync(saved,settings,default).GetAwaiter().GetResult().Single();
        var old = adapter.ConvertFrame(JapanFlightVisibility.FilterVisibleAircraft(replay.Aircraft,true),true,style).Single();
        Check(old.Ground && old.Decoration!.Label=="点検車 SISETU1" && old.ForwardLight==AircraftForwardLight.Off,
            "Derived vehicle with no speed or ground flag");

        const int width=768, height=432, n=TerrainExtent.Width;
        using var window = new HwndSource(new HwndSourceParameters("Inspection",width,height){ WindowStyle=0 });
        using var renderer = new TileRenderer();
        renderer.Initialize(window.Handle,width,height);
        renderer.Aspect=(float)width/height;
        renderer.Upload(TerrainMesh.Build(new(139.78,35.55,14),new float[n*n],n,default),
            Enumerable.Repeat((byte)95,n*n*4).ToArray());
        renderer.Rasterize = _=>new(Enumerable.Repeat((byte)255,1024).ToArray(),18);
        uint Draw(FlightStyle options)
        {
            renderer.Style=options;
            renderer.UpdateAircraft(adapter.ConvertFrame([visible.Single(a=>a.Key==car.Key)],true,options));
            return renderer.CaptureResolved(.4f,.32f,85,1,.32);
        }
        uint shown = Draw(style);
        Check(renderer.AircraftInstances==1 && renderer.Labels==1 && renderer.Lights==2 &&
            renderer.AircraftDrawCalls==2,"Vehicle, roof beacon, headlights, shadow and label");
        Check(Draw(style with { Labels=false })!=shown && renderer.AircraftInstances==1 && renderer.Labels==0,
            "Label switch must leave the vehicle");
        Draw(style with { Models=false });
        Check(renderer.Labels==1 && renderer.AircraftInstances==0 && renderer.Lights==0,"Labels only");
        Draw(style with { Ground=false });
        Check(renderer.Labels==0 && renderer.AircraftInstances==0 && renderer.Lights==0,"No leftover vehicle");
        Console.WriteLine("PASS DX11 airport vehicle labels, ground traffic, lighting, tower filtering, FR24 and saved data");
    }
}
