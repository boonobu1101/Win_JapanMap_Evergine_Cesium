using System.Numerics;
using System.Windows.Interop;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Himawari.Link;
using Win_AirMap.Models;
using Win_JapanMap.Aircraft;

internal static partial class Program
{
    private static void TestStars()
    {
        static Vector3 Unit(double ra, double dec)
        {
            var (s,c) = Math.SinCos(ra*Math.PI/180);
            var (p,q) = Math.SinCos(dec*Math.PI/180);
            return new((float)(c*q),(float)(s*q),(float)p);
        }
        var epoch = new DateTimeOffset(2000,1,1,12,0,0,TimeSpan.Zero);
        var basis = StarCoordinates.EquatorialToLocal(epoch,0,0);
        Check(Vector3.Distance(Vector3.TransformNormal(Unit(280.46062,0),basis),Vector3.UnitZ)<.00001f &&
            Vector3.Distance(Vector3.TransformNormal(Unit(10.46062,0),basis),Vector3.UnitX)<.00001f &&
            Vector3.Distance(Vector3.TransformNormal(Unit(10.46062,0),StarCoordinates.EquatorialToLocal(epoch,0,90)),Vector3.UnitZ)<.00001f,
            "J2000 meridian, east and longitude sign");

        var night = new DateTimeOffset(2026,12,31,14,0,0,TimeSpan.Zero);
        var view = new TerrainView(139.78,35.55,14);
        basis = StarCoordinates.EquatorialToLocal(night,view.Latitude,view.Longitude);
        var pole = Vector3.TransformNormal(Unit(37.95,89.264),basis);
        Check(Math.Abs(pole.X)<.02 && pole.Y>.79 && Math.Abs(pole.Z-.581)<.02, "Polaris north at Haneda latitude");
        var sirius = Vector3.TransformNormal(Unit(101.287,-16.716),basis);
        float yaw = -MathF.Atan2(sirius.X,sirius.Y);
        using var window = new HwndSource(new HwndSourceParameters("StarChecks",640,360){WindowStyle=0});
        using var renderer = new TileRenderer();
        SetupWeather(renderer,window,view);
        renderer.Aspect=640f/360;
        renderer.FocusHeight=100;
        renderer.SolarTime=night;
        renderer.LookUp=MathF.Asin(sirius.Z);
        var style=new FlightStyle { Atmosphere=true,Night=true,Auto=true,CacheBackground=true };
        uint[] Frame(int n,float heading,float tilt=0)
        {
            renderer.Style=style with { StarrySky=n>=0, StarCount=n<0 ? 3500 : n };
            renderer.CaptureResolved(heading,tilt,500,1);
            return renderer.VerifiedPixels.ToArray();
        }
        static int Count(ReadOnlySpan<uint> a,ReadOnlySpan<uint> b)
        {
            int count=0;
            for(int i=0;i<a.Length;i++)
                for(int shift=0;shift<24;shift+=8)
                    if(Math.Abs((int)(a[i]>>shift&255)-(int)(b[i]>>shift&255))>5){count++;break;}
            return count;
        }
        var off=Frame(-1,yaw);
        Check(Count(off,Frame(0,yaw))==0 && renderer.StarDraws==0,"No draw when disabled or zero");
        var single=Frame(1,yaw);
        int center=180*640+320;
        Check(Count(off,single)>0 && single[center]!=off[center],"Brightest star centred on Sirius");
        Check(Count(Frame(-1,yaw+1.57f),Frame(1,yaw+1.57f))==0,"Sirius out of view after turn");
        renderer.SolarTime=night.AddHours(-4);
        Check(Count(Frame(-1,yaw),Frame(1,yaw))==0,"Playback time rotates sky");
        renderer.SolarTime=night;
        int normal=Count(off,Frame(3500,yaw));
        int clear=Count(off,Frame(8000,yaw));
        var draws=renderer.StarDraws;
        var hits=renderer.BackgroundHits;
        Frame(8000,yaw);
        Check(renderer.BackgroundHits>hits && renderer.StarDraws==draws,"Stars reused in static background");
        Check(clear>normal && normal>100,"Star count affects night sky");
        Check(!renderer.HasCachedDepth,"Sky-only cache does not allocate a depth copy");
        var marker=new GeoAircraftAdapter().ConvertFrame([new RenderedAircraft
        {
            Key="test",Flight="ANA793",TypeCode="B763",Lon=139.78,Lat=35.55,AltitudeFt=1500
        }],true,style).Single();
        renderer.UpdateAircraft([marker]);
        var firstTraffic=Frame(8000,yaw);
        Check(renderer.HasCachedDepth && renderer.AircraftInstances>0,"First traffic frame restores depth caching");
        renderer.UpdateAircraft([]);
        Frame(8000,yaw);
        renderer.UpdateAircraft([marker]);
        hits=renderer.BackgroundHits;
        Check(Count(firstTraffic,Frame(8000,yaw))==0 && renderer.BackgroundHits>hits &&
            renderer.HasCachedDepth,"Traffic can return to the same cached scene");
        renderer.UpdateAircraft([]);
        var deck=new HimawariClouds(118,19,156,50,1,1,[102,95,255,255],night);
        // Same view with just the eastern half of the sky obscured.
        const int side=128;
        var patch=new byte[side*side*4];
        for(int y=0;y<side;y++)
        for(int x=side/2;x<side;x++)
            deck.Rgba.CopyTo(patch,(y*side+x)*4);
        var half=new HimawariClouds(139.48,35.25,140.08,35.85,side,side,patch,night);
        renderer.SetHimawariClouds(half,.65f);
        var mixed=Frame(-1,0);
        var withStars=Frame(8000,0);
        int west=0,east=0;
        for(int y=0;y<360;y++)
        {
            west+=Count(mixed.AsSpan(y*640,240),withStars.AsSpan(y*640,240));
            east+=Count(mixed.AsSpan(y*640+400,240),withStars.AsSpan(y*640+400,240));
        }
        Console.WriteLine($"Star pixels in mixed sky: clear west={west}, cloudy east={east}");
        Check(west>200 && east<west/4,"Cloud patches hide only stars behind them");
        renderer.SetHimawariClouds(deck,.65f);
        int under=Count(Frame(-1,yaw),Frame(8000,yaw));
        var uploads=renderer.HimawariTransfers.Uploads;
        int cloudDraws=renderer.CloudDraws;
        renderer.FocusHeight=16000;
        int above=Count(Frame(-1,yaw),Frame(8000,yaw));
        Console.WriteLine($"Star pixels at 640x360: 3500={normal}, 8000={clear}, below deck={under}, above deck={above}");
        Check(under<clear/4 && above>clear*.95 && uploads==renderer.HimawariTransfers.Uploads,"Clouds mask stars only below deck");
        Check(renderer.CloudDraws==cloudDraws,"Entire view above deck skips cloud pass");
        // A roll can bring a corner of the deck into view. A higher distant
        // layer must prevent the optimisation even when the local one is low.
        renderer.LookUp=.4f;
        renderer.CameraRoll=.9f;
        Frame(8000,0);
        Check(renderer.CloudDraws>cloudDraws,"Banked horizon still draws clouds");
        renderer.CameraRoll=0;
        renderer.LookUp=.8f;
        cloudDraws=renderer.CloudDraws;
        var highDeck=deck with { West=110,East=160,Rgba=[241,24,255,255] };
        renderer.SetHimawariClouds(deck with { Distant=highDeck },.65f);
        Frame(8000,0);
        Check(renderer.CloudDraws==cloudDraws+1,"Distant high clouds included in ceiling");
        renderer.SetHimawariClouds(deck,.65f);
        Frame(8000,0);
        Check(renderer.CloudDraws==cloudDraws+1,"Dropping distant layer restores cloud culling");
        var rgba=new byte[4*(Vector<byte>.Count+1)];
        rgba[0]=229;
        Check(TerrainPass.CloudCeiling(rgba)==0,"Transparent layer has no cloud coverage");
        rgba[^1]=255;
        Check(TerrainPass.CloudCeiling(rgba)>17960,"Filtering includes transparent texel heights");
        rgba[^4]=255;
        Check(TerrainPass.CloudCeiling(rgba)>20000,"Cloud ceiling includes the scalar tail");
        renderer.SetHimawariClouds(null,0);
        renderer.FocusHeight=100;
        renderer.LookUp=0;
        var horizon=Frame(-1,0);
        var stars=Frame(8000,0);
        Check(Count(horizon.AsSpan(0,640*150),stars.AsSpan(0,640*150))>100 &&
            Count(horizon.AsSpan(640*190),stars.AsSpan(640*190))==0,"No stars below horizon");
        draws=renderer.StarDraws;
        Frame(8000,yaw,1.35f);
        Check(renderer.StarDraws==draws,"No star draw for downward view");
        renderer.LookUp=.65f;
        renderer.SolarTime=night.AddHours(-11);
        Check(Count(Frame(-1,0),Frame(8000,0))==0 && renderer.StarDraws==draws,"No star draw in daylight");
        style=style with { ForceNight=true, Atmosphere=false, MapQualityPercent=200 };
        Check(Count(Frame(-1,0),Frame(3500,0))>100,"Forced night with supersampling and atmosphere off");
        style=new();
        Check(Count(Frame(-1,0),Frame(3500,0))==0,"Manual sky unchanged in daylight");
        renderer.SolarTime=night;
        var manual=Frame(-1,0);
        var nightSky=Frame(3500,0);
        static int Blue(uint pixel) => (int)((pixel>>16)&255);
        Check(Blue(nightSky[0])<Blue(manual[0])/2 && Count(manual,Frame(0,0))==0,
            "Starry sky darkens manual daylight background at night and restores it at zero");
        // Compare the same moving view without staging texture readbacks.
        long BytesPerFrame(bool enabled)
        {
            renderer.Style=new() { StarrySky=enabled,StarCount=8000,Night=true,Auto=true };
            for(int i=0;i<5;i++) renderer.Draw(i*.01f,0,500,1,false);
            long start=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<32;i++) renderer.Draw(i*.01f,0,500,1,false);
            return (GC.GetAllocatedBytesForCurrentThread()-start)/32;
        }
        long baseline=BytesPerFrame(false);
        long full=BytesPerFrame(true);
        Console.WriteLine($"Star test managed bytes/frame on render thread: OFF={baseline}, 8000={full}");
        Console.WriteLine("PASS DX11 star positions, time, clouds, altitude, count, day, depth and cache");
    }
}
