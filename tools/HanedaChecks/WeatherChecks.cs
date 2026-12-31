using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Himawari.Link;
using System.Windows.Interop;
using Win_JapanMap;

internal static partial class Program
{
    private static void TestWeatherLink(string pipe)
    {
        var client = new HimawariCloudClient(pipe);
        var view = new TerrainView(137, 36, 5);
        var region = HimawariLayer.RegionFor(view, null);
        var reply = client.RequestAsync(region, null, default, true).GetAwaiter().GetResult();
        Check(reply.Status == "ok", "Unable to request weather");
        var cached = client.RequestAsync(region, reply.Frame, default, true).GetAwaiter().GetResult();
        Check(cached.Status == "unchanged" && cached.Weather == null && cached.Rgba.Length == 0, "Weather resent");
        Console.WriteLine($"Weather {reply.ObservedAt:O} radar={reply.WeatherAvailable} wind={reply.WindAvailable} bytes={reply.Weather?.Length ?? 0}");
        if (reply.Weather is not { } pixels) return; // dry observation, missing radar or a cloud-only peer
        int strongest = 0, rain = 0, snow = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i] > 0) rain++;
            if (pixels[i+1] > 0) snow++;
            if (pixels[i]+pixels[i+1] > pixels[strongest]+pixels[strongest+1]) strongest = i;
        }
        if (rain + snow == 0) return;
        int x = strongest / 4 % region.Width, y = strongest / 4 / region.Width;
        double lon = double.Lerp(region.West, region.East, (x+.5)/region.Width);
        double lat = double.Lerp(region.North, region.South, (y+.5)/region.Height);
        var point = client.RequestAsync(CloudRegion.Point(lon, lat), null, default, true).GetAwaiter().GetResult();
        Check(point.SampleWeather() == reply.SampleWeather(x,y), "Weather point disagrees with grid");
        var weatherOnly = client.RequestAsync(CloudRegion.Point(lon,lat), null, default, weatherOnly:true).GetAwaiter().GetResult();
        Check(weatherOnly.Rgba.Length == 0 && weatherOnly.SampleWeather() == point.SampleWeather(), "Weather-only payload");
        Console.WriteLine($"PASS rain cells={rain}, snow cells={snow}, {lat:F4}N {lon:F4}E {point.SampleWeather()}");
        var local = new TerrainView(lon, lat, 13);
        int uploads = 0;
        HimawariClouds? current = null;
        var layer = new HimawariLayer(client, (image, _) => { current = image; uploads++; });
        void Tick(bool weather,long time) =>
            Task.Run(()=>layer.UpdateAsync(local,65,time,default,weather)).GetAwaiter().GetResult();
        Tick(false,0);
        Check(current != null && current.Weather == null, "Legacy cloud-only transfer");
        Tick(true,100);
        var patch = current ?? throw new InvalidOperationException(layer.Caption(local));
        Check(patch.Weather != null && patch.ObservedAt == reply.ObservedAt, "Missing local weather");
        int start = uploads;
        Tick(true,62_000);
        Check(uploads == start, "Unchanged weather uploaded again");
        Tick(false,63_000);
        Check(current != null && current.Weather == null, "Weather not released");
        using var surface = new HwndSource(new HwndSourceParameters("WeatherLink",640,360){WindowStyle=0});
        using var renderer = new TileRenderer();
        SetupWeather(renderer,surface,local);
        renderer.SetHimawariClouds(patch, .65f, true);
        foreach (var angle in new[]{0,30})
        {
            var a=WeatherFrame(renderer,angle,1);
            var b=WeatherFrame(renderer,angle,1.3);
            int changed=Different(a,b);
            Console.WriteLine($"IPC + DX11 {angle} degrees, animation={renderer.IsAnimatingWeather}, moving pixels={changed}");
            if (angle==0) Check(changed>0 && renderer.IsAnimatingWeather,"No motion near the heaviest precipitation");
        }
    }

    private static void SetupWeather(TileRenderer renderer, HwndSource surface, TerrainView view)
    {
        renderer.Initialize(surface.Handle,640,360);
        renderer.SolarTime = new DateTimeOffset(2026,6,1,3,0,0,TimeSpan.Zero);
        const int count = TerrainExtent.Width * TerrainExtent.Width;
        renderer.Upload(TerrainMesh.Build(view,Enumerable.Repeat(10f,count).ToArray(), TerrainExtent.Width, default),
            Enumerable.Repeat((byte)82,count*4).ToArray());
        renderer.FocusHeight = 10;
    }

    private static uint[] WeatherFrame(TileRenderer renderer, float pitch, double time)
    {
        var pose = new GroundCamera(GroundCamera.MaxSteps,pitch*MathF.PI/180).Resolve(4500,.8f,0);
        float focus=10;
        pose=pose.ForProjection(ref focus);
        renderer.FocusHeight=focus;
        renderer.LookUp=pose.Tilt+pose.Pitch;
        renderer.CaptureResolved(0, pose.Tilt, pose.Distance, 1, time);
        return renderer.VerifiedPixels.ToArray();
    }

    private static int Different(uint[] a,uint[] b)
    {
        int different = 0;
        for (int i=0;i<a.Length;i++) if (a[i]!=b[i]) different++;
        return different;
    }

    private static void TestFallingWeather()
    {
        using var surface = new HwndSource(new HwndSourceParameters("Weather",640,360){WindowStyle=0});
        using var renderer = new TileRenderer();
        SetupWeather(renderer,surface,new TerrainView(139,36,13));
        const int side = 128;
        var patch = new HimawariClouds(138,35,140,37,side,side,new byte[side*side*4],DateTimeOffset.UnixEpoch);
        void Apply(int rain,int snow,int wind,bool animate=true,float strength=1)
        {
            var weather = new byte[side*side*4];
            for(int i=0;i<weather.Length;i+=4)
            {
                weather[i]=(byte)rain;
                weather[i+1]=(byte)snow;
                weather[i+2]=(byte)(128+wind*4);
                weather[i+3]=128;
            }
            renderer.SetHimawariClouds(patch with { Weather=weather, Rgba=[] },0,animate,strength);
        }
        uint[] Shot(double t=1, float angle=0) => WeatherFrame(renderer,angle,t);
        uint[] Airborne(float focus, float tilt, double time)
        {
            renderer.FocusHeight = focus;
            renderer.LookUp = 0;
            renderer.CaptureResolved(0, tilt, 600, 1, time);
            return renderer.VerifiedPixels.ToArray();
        }
        static float Factor(float altitude) =>
            TileRenderer.WeatherAnimationFactor(0, 0, 600, new(0, 0, altitude));
        Check(Factor(1200)==1 && Factor(2150)==.5f && Factor(3100)==0, "Weather altitude fade");
        Check(TileRenderer.WeatherAnimationFactor(0,0,60000,new(0,60000,3000))==0,
            "Weather ignored curvature away from the tangent origin");
        var clear=Shot();
        var clearAbove=Airborne(3500,1,1);
        Apply(0,0,0);
        Check(Different(clear,Shot())==0 && !renderer.IsAnimatingWeather,"Dry animation");
        Apply(210,0,0,false);
        var tinted=Shot();
        Check(!renderer.IsAnimatingWeather && Different(clear,tinted)>0 && Different(tinted,Shot(2))==0,"Static rain tint");
        Apply(0,210,0,false);
        var white=Shot();
        Check(Different(tinted,white)>0 && Different(clear,white)>0,"Static snow tint");
        Apply(0,210,0,false,.25f);
        Check(Different(white,Shot())>0,"Strength ignored");
        foreach(var snow in new[]{false,true})
        {
            Apply(snow?0:240,snow?240:0,8);
            var first=Shot();
            var second=Shot(1.2);
            int moving=Different(first,second);
            Check(moving>0 && renderer.IsAnimatingWeather,"Horizontal precipitation not moving");
            Check(Different(first,Shot())==0,"Weather depends on frame count");
            Apply(snow?0:240,snow?240:0,-8);
            int wind=Different(first,Shot());
            Check(wind>0,"Wind ignored");
            int up=Different(Shot(1,30),Shot(1.2,30));
            Check(up>0,"Look-up precipitation not moving");
            Check(Different(Shot(1,88),Shot(1.2,88))>0,"High angle precipitation not moving");
            Shot(1,-85);
            Check(!renderer.IsAnimatingWeather,"Overhead animation was not suppressed");
            var cruise=Airborne(10000,0,1);
            Check(!renderer.IsAnimatingWeather && Different(cruise,Airborne(10000,0,1.2))==0,
                "Particles followed a high aircraft with a short horizontal camera offset");
            var above=Airborne(3500,1,1);
            Check(!renderer.IsAnimatingWeather && Different(above,clearAbove)>0 &&
                Different(above,Airborne(3500,1,1.2))==0, "High camera lost the static surface tint");
            var low=Airborne(500,0,1);
            Check(renderer.IsAnimatingWeather && Different(low,Airborne(500,0,1.2))>0,
                "Falling precipitation did not resume on descent");
            Console.WriteLine($"PASS {(snow?"snow":"rain")} horizon={moving} wind={wind} look-up={up} altitude fade, cruise, surface tint and descent");
        }
        Apply(255,0,0);
        var heavy=Shot();
        long hits = renderer.BackgroundHits;
        for(int i=0;i<12;i++) Shot(1 + i/30.0);
        Check(renderer.BackgroundHits > hits,"No static weather background reuse");
        Apply(40,0,0);
        Check(Different(heavy,Shot())>0,"Precipitation intensity ignored");
        renderer.SetHimawariClouds(null,0);
        Check(Different(clear,Shot())==0 && !renderer.IsAnimatingWeather,"OFF left weather or changed background");
        Console.WriteLine("PASS weather-only display, dry, surface tint, strength, static and OFF restoration");
    }
}
