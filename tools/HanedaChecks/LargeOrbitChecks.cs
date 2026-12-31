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
        renderer.LargeOrbitTargetKey=plane.Key;
        renderer.LargeOrbitBaseDistance=12000;
        var masks=new HashSet<uint>();
        foreach(double t in new[]{0d,30,60,90,120,150,180})
        {
            var p=LargeAircraftOrbitPath.Sample(t,255,12000,1,60);
            renderer.Draw((float)p.Yaw,(float)(p.Pitch*Math.PI/180),(float)p.Distance,1,true,seconds:t);
            var centre=renderer.AircraftCentre;
            if(p.Distance==500)
            {
                int left=768,right=0,top=512,bottom=0;
                var pixels=renderer.VerifiedPixels;
                for(int i=0;i<pixels.Length;i++)
                {
                    if((pixels[i]>>24)!=253) continue;
                    left=Math.Min(left,i%768);right=Math.Max(right,i%768);
                    top=Math.Min(top,i/768);bottom=Math.Max(bottom,i/768);
                }
                Console.WriteLine($"Orbit 500m t={t}: bounds {left},{top}..{right},{bottom} centre {centre}");
                Check(left>38 && right<730 && top>26 && bottom<486 &&
                    left<384 && right>384 && top<256 && bottom>256 &&
                    Math.Abs(centre.X-384)<(right-left)*.25 && Math.Abs(centre.Y-256)<(bottom-top)*.25,
                    "Close orbit framing and five percent margin");
            }
            else Check(renderer.AircraftPixels>5 && Math.Abs(centre.X-384)<12 &&
                Math.Abs(centre.Y-256)<12,$"Orbit framing t={t} {centre} px={renderer.AircraftPixels}");
            masks.Add(renderer.AircraftMask);
        }
        Check(masks.Count>=5,"Aircraft aspect must change during orbit");
        // Hold bearing constant to isolate the visible change in projected size.
        renderer.Draw(0,.1f,12000,1,true);
        int outer=renderer.AircraftPixels;
        renderer.Draw(0,.1f,6000,1,true);
        int inner=renderer.AircraftPixels;
        Check(outer>5 && inner>outer*3,"Tracked aircraft must grow during approach");
        Console.WriteLine($"PASS orbit approach: {outer} to {inner} aircraft pixels");
        // The ground map offset is rounded to a grid cell, while the moving aircraft is not.
        // Hold bearing and attitude constant to isolate translation at closest approach.
        var origin=new CommonGeoRenderer.TerrainView(plane.Longitude,plane.Latitude,14);
        renderer.UpdateAircraft([plane]);
        var previous=System.Numerics.Vector2.Zero;
        float maxStep=0, maxDrift=0;
        var initial=previous;
        for(int segment=0;segment<6;segment++)
        {
            var end=plane with { Longitude=plane.Longitude+.00052*(segment+1),
                Latitude=plane.Latitude+.00021*(segment+1), HeightMetres=plane.HeightMetres+2*(segment+1) };
            renderer.TransitionAircraft([end],segment*.2,.2);
            for(int frame=0;frame<12;frame++)
            {
                double now=segment*.2+frame/60d;
                var sample=renderer.SampleAircraft(plane.Key,now)!.Value;
                var (east,north)=CommonGeoRenderer.TerrainExtent.Offset(origin,new(sample.Longitude,sample.Latitude,14));
                renderer.FocusHeight=(float)sample.HeightMetres;
                renderer.Draw(.3f,.08726646f,500,1,true,east,north,now);
                Check(renderer.AircraftPixels>100,"Moving orbit target missing");
                var centre=renderer.AircraftCentre;
                if(segment==0 && frame==0) initial=previous=centre;
                maxStep=Math.Max(maxStep,System.Numerics.Vector2.Distance(previous,centre));
                maxDrift=Math.Max(maxDrift,System.Numerics.Vector2.Distance(initial,centre));
                previous=centre;
            }
        }
        Console.WriteLine($"Orbit motion at 500m: max step {maxStep:F3}px, drift {maxDrift:F3}px");
        Check(maxStep<.5f && maxDrift<.5f,"Moving orbit jitter");
        renderer.FocusHeight=(float)plane.HeightMetres;
        renderer.LargeOrbitTargetKey=null;
        renderer.LargeOrbitBaseDistance=0;
        var raster=renderer.Rasterize;
        renderer.Rasterize=_=>new(Enumerable.Repeat((byte)255,1024).ToArray(),22);
        renderer.Style=renderer.Style with { Labels=true, Haze=new(0,1000,0,1000) };
        var subject=plane with { Decoration=new("ANA793",new System.Numerics.Vector4(1,0,1,1),null,null,default,0,1,false) };
        renderer.UpdateAircraft([subject,subject with { Key="other", Longitude=139.80 }]);
        void Draw() => renderer.Draw(0,.1f,12000,1,true);
        Draw();
        Check(renderer.AircraftInstances==0 && renderer.Labels==0,"Full haze outside orbit");
        renderer.LargeOrbitTargetKey=subject.Key;
        Draw();
        Check(renderer.AircraftInstances==1 && renderer.Labels==1 && renderer.AircraftPixels>5 &&
            Math.Abs(renderer.AircraftCentre.X-384)<12,"Only orbit target and label exempt from haze");
        // Compare actual aircraft coverage and solid glyph pixels, not just draw counts.
        int Ink() => renderer.VerifiedPixels.ToArray().Count(p => (p & 0xffffff)==0xff00ff);
        var clearMask=renderer.AircraftMask;
        int clearInk=Ink();
        Check(clearInk>50,"Opaque label reference");
        var deck=new CommonGeoRenderer.HimawariClouds(138,34,142,38,1,1,[153,85,255,255],DateTimeOffset.UnixEpoch);
        renderer.SetHimawariClouds(deck,1);
        renderer.UpdateAircraft([subject with { Decoration=subject.Decoration! with { Opacity=.2f } }]);
        Draw();
        Console.WriteLine($"Orbit under clouds: mask {clearMask}/{renderer.AircraftMask}, label {clearInk}/{Ink()}");
        Check(renderer.AircraftMask==clearMask && Ink()==clearInk,"Orbit target faded through cloud or data opacity");
        renderer.LargeOrbitTargetKey=null;
        Draw();
        Check(renderer.AircraftInstances==0 && renderer.Labels==0,"Haze restored after orbit");
        renderer.Style=renderer.Style with { Haze=original.Haze };
        Draw();
        Check(renderer.AircraftMask!=clearMask && Ink()<clearInk,"Non-target cloud attenuation lost");
        renderer.SetHimawariClouds(null,0);
        renderer.Rasterize=raster;
        Console.WriteLine("PASS orbit target and label isolated from haze, restored on exit");
        renderer.FocusHeight=null;
        renderer.Style=original;
        renderer.UpdateAircraft([]);
        Console.WriteLine("PASS DX11 large orbit aircraft centred at seven camera positions");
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

        const double distance=12000, speed=1, approach=60;
        Check(LargeAircraftOrbitPath.Duration(approach,75)==180 &&
            LargeAircraftOrbitPath.Duration(approach,240)==240,"Large orbit duration");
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
            for(int frame=1;frame<=180*60;frame++)
            {
                var p=Pose(approach+frame/60d,track);
                int phase=frame%(60*60);
                Check(p.Distance>=500 && p.Distance<=(frame<=1800 ? distance : 6000) &&
                    (phase>0 && phase<=1800 ? p.Distance<=last.Distance : p.Distance>=last.Distance),
                    "Orbit inward and outward travel");
                if(phase==1800) Check(p.Distance==500,"Orbit closest point");
                if(phase==0) Check(p.Distance==6000,"Orbit return point");
                Check(Math.Abs((last.Yaw-p.Yaw)*180/Math.PI-speed/60)<1e-8 && p.Pitch==5,"Steady orbit");
                last=p;
            }
        }
        Console.WriteLine("PASS large aircraft orbit: ANA793 B763, exclusions, descent, right wing and rotation");
    }
}
