using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Win_AirMap.Models;
using Win_JapanMap.Aircraft;
using System.Windows.Interop;

internal static partial class Program
{
    private static void TestTrackedFlightEffects()
    {
        const int w=768,h=432,n=TerrainExtent.Width;
        using var window=new HwndSource(new HwndSourceParameters("Contrail",w,h){WindowStyle=0});
        using var renderer=new TileRenderer();
        renderer.Initialize(window.Handle,w,h);
        var site=new TerrainView(143.67108,38.24359,14);
        renderer.Upload(TerrainMesh.Build(site,new float[n*n],n,default),Enumerable.Repeat((byte)45,n*n*4).ToArray());
        renderer.Aspect=(float)w/h;
        renderer.SolarTime=new DateTimeOffset(2026,12,31,4,40,0,TimeSpan.Zero);
        renderer.Style=new() { Atmosphere=true,CacheBackground=true,GroundShadows=false,FarPixels=28, Lights=false };
        var aircraft=new GeoAircraftAdapter().ConvertFrame([new RenderedAircraft {
            Key="UA867",Flight="UAL867",TypeCode="B788",Lat=site.Latitude,Lon=site.Longitude,
            TrackDeg=0,GroundSpeedKt=442,AltitudeFt=39975
        }],true,renderer.Style).Single();
        renderer.UpdateAircraft([aircraft]);
        renderer.FocusHeight=(float)aircraft.HeightMetres;
        renderer.LargeOrbitTargetKey=aircraft.Key;
        renderer.LargeOrbitBaseDistance=12000;
        var strong=new TrackedFlightEffects(12.94f,false,true,26000*.3048f,227);
        uint[] Frame(TrackedFlightEffects effect,double seconds=64,float yaw=1.5707963f)
        {
            renderer.TrackingEffects=effect;
            renderer.Draw(yaw,.10f,600,1,true,seconds:seconds);
            return renderer.VerifiedPixels.ToArray();
        }
        Check(strong.Density(25999*.3048f)==0 && strong.Density(26000*.3048f)>0,"Contrail threshold in real feet");
        var clear=Frame(default);
        uint still=renderer.AircraftMask;
        var builds=renderer.AircraftBatchBuilds;
        var cloud=Frame(strong);
        Check(renderer.AircraftMask==still,"Contrail must preserve the aircraft silhouette");
        int behind=0,ahead=0;
        for(int i=0;i<clear.Length;i++)
        {
            if((clear[i]>>24)==253)Check(clear[i]==cloud[i],"Vapour in front of aircraft");
            if(clear[i]==cloud[i])continue;
            if(i%w<w/3)behind++;
            if(i%w>w*2/3)ahead++;
        }
        Check(behind>300 && ahead==0,$"Contrail direction {behind}/{ahead}");
        Check(Different(cloud,Frame(strong,64.7))>200,"Contrail movement");
        Check(Different(cloud,Frame(strong with {Seed=12.01f}))>200,"Contrail density variation");
        Check(clear.SequenceEqual(Frame(strong with {Contrail=false})),"Contrail off");
        Check(clear.SequenceEqual(Frame(strong with {MinimumAltitudeMetres=14000})),"Aircraft below threshold");
        Check(renderer.AircraftBatchBuilds==builds,"Effects should reuse the geometry batch");
        var sway=strong with {Sway=true,Contrail=false};
        var angles=new List<float>();
        for(int i=0;i<=600;i++)
        {
            var bank=sway.Bank(i/60d);
            Check(Math.Abs(bank.Z)<.22f && Math.Abs(bank.X)<.0081f,"Small motion bounds");
            if(i>0)Check(Math.Abs(angles[^1]-bank.X)<.00014,"Smooth bank");
            angles.Add(bank.X);
        }
        Check(angles.Min()<-.002f && angles.Max()>.002f,"Bank in both directions");
        Frame(default,64,0);
        uint rear=renderer.AircraftMask;
        var center=renderer.AircraftCentre;
        bool moved=false;
        for(int i=0;i<10;i++)
        {
            Frame(sway,64+i,0);
            moved|=renderer.AircraftMask!=rear;
            Check(System.Numerics.Vector2.Distance(center,renderer.AircraftCentre)<1.5f,"No camera jitter");
        }
        Check(moved,"Wing roll must reach the model");
        renderer.LargeOrbitTargetKey=null;
        Check(Frame(default).SequenceEqual(Frame(strong with {Sway=true})),"No effect outside large tracking");
        renderer.LargeOrbitTargetKey=aircraft.Key;
        renderer.Style=renderer.Style with {AltitudeScale=3,MapQualityPercent=200};
        var low=aircraft with {HeightMetres=3200};
        renderer.FocusHeight=9600;
        renderer.UpdateAircraft([low]);
        Check(Frame(default).SequenceEqual(Frame(strong)),"Altitude display scale cannot trigger a contrail");
        renderer.UpdateAircraft([aircraft]);
        renderer.Style=renderer.Style with {AltitudeScale=1};
        renderer.FocusHeight=(float)aircraft.HeightMetres;
        uint Resolved(TrackedFlightEffects effect)
        {
            renderer.TrackingEffects=effect;
            return renderer.CaptureResolved(1.57f,.1f,600,1,64);
        }
        var off=Resolved(default);
        Check(Resolved(strong)!=off && Resolved(default)==off,"SSAA and cached background reset");
        Console.WriteLine($"PASS tracked vapour behind={behind}, bank, altitude, target isolation, SSAA");
    }
}
