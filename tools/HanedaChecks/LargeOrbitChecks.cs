using Win_AirMap.Models;
using Win_JapanMap.Services;

internal static partial class Program
{
    private static void TestLargeOrbitFrames(CommonGeoRenderer.Native.TileRenderer renderer, Win_JapanMap.Aircraft.GeoAircraftAdapter adapter)
    {
        var original=renderer.Style;
        renderer.Style=new() { FarPixels=48, GroundShadows=false, Atmosphere=true };
        var plane=adapter.ConvertFrame([new RenderedAircraft {
            Key="ANA793",Flight="ANA793",TypeCode="B763",Lat=35.55,Lon=139.78,
            TrackDeg=255,AltitudeFt=31875,GroundSpeedKt=374
        }],true,renderer.Style).Single();
        renderer.UpdateAircraft([plane]);
        renderer.FocusHeight=(float)plane.HeightMetres;
        var masks=new HashSet<uint>();
        foreach(double t in new[]{0d,12,24,50,90,130})
        {
            var p=LargeAircraftOrbitPath.Sample(t,255,12000,2,24);
            renderer.Draw((float)p.Yaw,(float)(p.Pitch*Math.PI/180),(float)p.Distance,1,true,seconds:t);
            Check(renderer.AircraftPixels>5 && Math.Abs(renderer.AircraftCentre.X-384)<12 &&
                Math.Abs(renderer.AircraftCentre.Y-256)<12,$"Orbit framing t={t} {renderer.AircraftCentre} px={renderer.AircraftPixels}");
            masks.Add(renderer.AircraftMask);
        }
        Check(masks.Count>=5,"Aircraft aspect must change during orbit");
        var raster=renderer.Rasterize;
        renderer.Rasterize=_=>new(Enumerable.Repeat((byte)255,1024).ToArray(),22);
        renderer.Style=renderer.Style with { Labels=true, Haze=new(0,1000,0,1000) };
        var subject=plane with { Decoration=new("ANA793",System.Numerics.Vector4.One,null,null,default,0,1,false) };
        renderer.UpdateAircraft([subject,subject with { Key="other", Longitude=139.80 }]);
        void Draw() => renderer.Draw(0,.1f,12000,1,true);
        Draw();
        Check(renderer.AircraftInstances==0 && renderer.Labels==0,"Full haze outside orbit");
        renderer.LargeOrbitTargetKey=subject.Key;
        Draw();
        Check(renderer.AircraftInstances==1 && renderer.Labels==1 && renderer.AircraftPixels>5 &&
            Math.Abs(renderer.AircraftCentre.X-384)<12,"Only orbit target and label exempt from haze");
        renderer.LargeOrbitTargetKey=null;
        Draw();
        Check(renderer.AircraftInstances==0 && renderer.Labels==0,"Haze restored after orbit");
        renderer.Rasterize=raster;
        Console.WriteLine("PASS orbit target and label isolated from haze, restored on exit");
        renderer.FocusHeight=null;
        renderer.Style=original;
        renderer.UpdateAircraft([]);
        Console.WriteLine("PASS DX11 large orbit aircraft centred at six camera positions");
    }

    private static void TestLargeOrbit()
    {
        static RenderedAircraft Plane(string type, bool ground=false, double age=1,
            double? track=255, double opacity=1, double? altitude=31875, double? speed=374) => new()
        {
            Key="flight-"+type, Flight=type=="B763" ? "ANA793" : "JAL123", TypeCode=type,
            Lat=35.8, Lon=138.9, TrackDeg=track, AltitudeFt=altitude, GroundSpeedKt=speed,
            AgeSeconds=age, IsGround=ground, DisplayOpacity=opacity
        };
        var ana=Plane("B763");
        var other=Plane("A359");
        var random=new Random(793);
        RenderedAircraft[] excluded=[Plane("B738"),Plane("A321"),Plane(""),Plane("B77W",ground:true),
            Plane("B788",age:61),Plane("A388",track:null),Plane("B744",track:double.NaN),
            Plane("B789",opacity:0),Plane("B763",altitude:null),Plane("B763",speed:0)];
        Check(LargeAircraftSelector.IsEligible(ana,60) &&
            LargeAircraftSelector.Select(excluded,60,null,random)==null,"Large orbit target filtering");
        Check(LargeAircraftSelector.Select([..excluded,ana],60,null,random)==ana &&
            LargeAircraftSelector.Select([ana,other],60,ana.Key,random)==other &&
            LargeAircraftSelector.Select([ana],60,ana.Key,random)==ana,"Large orbit repeat avoidance");

        const double distance=12000, speed=2, approach=24;
        static (double Distance, double Pitch, double Yaw) Pose(double seconds, double track) =>
            LargeAircraftOrbitPath.Sample(seconds,track,distance,speed,approach);
        foreach(double track in new[]{0d,90,180,255,359.99})
        {
            var last=Pose(0,track);
            Check(last.Distance>=100000 && last.Pitch is >= 70 and < 90,"Large orbit aerial start");
            for(int frame=1;frame<=60*approach;frame++)
            {
                var p=Pose(frame/60d,track);
                Check(p.Distance<=last.Distance && p.Pitch<=last.Pitch && p.Yaw==last.Yaw,
                    "Large orbit descent before rotation");
                last=p;
            }
            // TerrainPass eye offset is (sin(yaw), -cos(yaw)); project onto the right wing.
            double heading=track*Math.PI/180;
            double side=Math.Sin(last.Yaw)*Math.Cos(heading)+Math.Cos(last.Yaw)*Math.Sin(heading);
            Check(side>.999999 && last.Distance==distance && last.Pitch is > 0 and < 10,
                "Large orbit side framing");
            var ramp=Pose(approach+.1,track);
            var a=Pose(approach+2,track);
            var b=Pose(approach+3,track);
            Check(last.Yaw>ramp.Yaw && last.Yaw-ramp.Yaw<.0001 &&
                Math.Abs((a.Yaw-b.Yaw)*180/Math.PI-speed)<1e-8 &&
                b.Distance==last.Distance && b.Pitch==last.Pitch,"Large orbit smooth ramp and steady rate");
        }
        Console.WriteLine("PASS large aircraft orbit: ANA793 B763, exclusions, descent, right wing and rotation");
    }
}
