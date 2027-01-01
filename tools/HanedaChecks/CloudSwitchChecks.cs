using System.Diagnostics;
using System.Windows.Interop;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Himawari.Link;
using Win_JapanMap;
using Win_JapanMap.Services;

internal static partial class Program
{
    private static async Task TestCloudRequests(HimawariCloudClient client)
    {
        var shared=new HimawariTransfers(client);
        HimawariClouds? current=null, second=null;
        var a=new HimawariLayer(shared,(patch,_)=>current=patch);
        var b=new HimawariLayer(shared,(patch,_)=>second=patch);
        var tokyo=new TerrainView(139.78,35.55,13);
        var naha=new TerrainView(127.64,26.2,12);
        var chitose=new TerrainView(141.69,42.77,13);
        var prefetch=a.Preload(tokyo,30,0,default,true);
        Check(ReferenceEquals(prefetch,b.Preload(tokyo,30,0,default,true)),"Duplicate transfer for two screens");
        await prefetch;
        await a.UpdateAsync(tokyo,30,1000,default,true);
        await b.UpdateAsync(tokyo,40,1000,default,true);
        Check(current!=null && ReferenceEquals(current.Rgba,second?.Rgba),"Shared observation buffer");
        b.Reset();
        var stale=a.Preload(naha,30,2000,default,true);
        var next=a.Preload(chitose,30,2100,default,true);
        await Task.WhenAll(stale,next);
        Check(current!.West<139.78 && current.East>139.78,"Speculative camera changed visible location");
        // Simulate a long fixed-camera hold; display now, validate generation in parallel.
        var refresh=a.UpdateAsync(chitose,30,78000,default,true);
        Check(current.North>42.77 && current.South<42.77,"Expired preload was not shown immediately");
        await refresh;
        for(int i=0;i<5;i++)
        {
            // Cancel a speculative request, then let the current camera take over another in flight.
            var discarded=a.Preload(naha,30,80000+i,default,true);
            a.CancelPreload();
            var dest=i%2==0 ? tokyo : chitose;
            var loading=a.Preload(dest,30,80000+i,default,true);
            await a.UpdateAsync(dest,30,80000+i,default,true);
            await Task.WhenAll(discarded,loading);
            Check(current!=null && current.West<dest.Longitude && current.East>dest.Longitude &&
                current.South<dest.Latitude && current.North>dest.Latitude,"Obsolete cloud transfer won");
        }
        a.Reset();
        Check(current==null && second==null,"Cloud reset after rapid cuts");
        Console.WriteLine("PASS shared observation, delayed validation, cancelled and in-flight cloud preloads");
    }

    private static void TestSwitchResources()
    {
        using var window=new HwndSource(new HwndSourceParameters("SwitchResources",640,360){WindowStyle=0});
        using var renderer=new TileRenderer();
        SetupWeather(renderer,window,new TerrainView(139.78,35.55,12));
        renderer.Style=new(){ CacheBackground=true,Atmosphere=true };
        uint Frame()=>renderer.CaptureResolved(.2f,1.2f,32000,1,1);
        var clear=Frame();
        var patch=new HimawariClouds(138,34,142,37,64,64,new byte[64*64*4],DateTimeOffset.UnixEpoch);
        renderer.SetHimawariClouds(patch,.60f);
        Check(Frame()==clear && renderer.HimawariTransfers.Uploads==0,"Transparent cloud bypass");
        var rgba=Enumerable.Repeat((byte)120,64*64*4).ToArray();
        var weather=Enumerable.Repeat((byte)100,64*64*4).ToArray();
        var full=patch with { Rgba=rgba, Weather=weather };
        renderer.SetHimawariClouds(full,.6f);
        var clouds=Frame();
        Check(clouds!=clear && renderer.HimawariTransfers.Allocations==2,"Cloud and weather upload");
        renderer.SetHimawariClouds(full with { Rgba=rgba.ToArray(),Weather=weather.ToArray() },.6f);
        Check(Frame()==clouds && renderer.HimawariTransfers.Uploads==2,"Duplicate cloud transfer");
        var changed=rgba.ToArray();
        for(int i=3;i<changed.Length;i+=4)changed[i]=245;
        renderer.SetHimawariClouds(full with { Rgba=changed },.6f);
        Check(Frame()!=clouds && renderer.HimawariTransfers is { Allocations:2, Uploads:3 },"Cloud reuse and new opacity");
        renderer.SetHimawariClouds(null,0);
        Check(Frame()==clear,"Disable cloud and weather");
        // A dry patch can still contain wind. Snow by itself must keep the
        // weather texture, and a dry cut must release any preceding showers.
        var wind = new byte[patch.Rgba.Length];
        for (int i=2;i<wind.Length;i+=4) { wind[i]=120; wind[i+1]=175; }
        var dry = patch with { Weather=wind };
        var snow = wind.ToArray();
        for (int i=1;i<snow.Length;i+=4) snow[i]=190;
        renderer.SetHimawariClouds(dry,0,true,1,true);
        Check(Frame()==clear && !renderer.IsAnimatingWeather && renderer.HimawariTransfers.Uploads==3,
            "Wind-only weather allocated a texture or altered the map");
        renderer.SetHimawariClouds(patch with { Weather=snow },0,false,1,true);
        Check(Frame()!=clear && renderer.HimawariTransfers.Uploads==4,"Snow without rain was skipped");
        renderer.SetHimawariClouds(dry,0,true,1,true);
        Check(Frame()==clear && renderer.HimawariTransfers.Uploads==4,"Stale snow on dry terrain");
        renderer.SetHimawariClouds(patch with { Weather=weather },0,false,1,true);
        Check(Frame()!=clear && renderer.HimawariTransfers.Uploads==5,"Weather did not resume");
        renderer.SetHimawariClouds(null,0);
        Check(Frame()==clear,"Stale rain on clear terrain");
        Console.WriteLine("PASS DX11 wind-only, snow, dry and rain transitions and transfer counts");
        ScreenOverlay Overlay(byte value)
        {
            var pixels=Enumerable.Repeat(value,64*32*4).ToArray();
            for(int i=3;i<pixels.Length;i+=4)pixels[i]=255;
            return new(pixels,64,32,.25f,.25f,.1f,.1f);
        }
        var clock=Overlay(255);
        renderer.ScreenOverlays=[clock];
        uint first=Frame();
        renderer.ScreenOverlays=[Overlay(128)];
        var second=Frame();
        Check(first!=clear && second!=first,"Update resident overlay");
        renderer.ScreenOverlays=[clock,clock with { X=.5f }];
        Check(Frame()!=first,"Add overlay during camera switch");
        renderer.ScreenOverlays=[clock];
        Check(Frame()==first,"Remove second overlay");
        renderer.ScreenOverlays=[];
        Check(Frame()==clear,"Overlay reset");

        var (outline,dot)=GeoPreview.CreateLocatorOverlays();
        var airport=AirportTourPlanner.Airports.First(a=>a.Code=="RJTT");
        var size=new System.Windows.Size(640,360);
        var airportPoint=GeoPreview.LocatorPoint(airport,null,null)!.Value;
        var plane=new Win_AirMap.Models.RenderedAircraft { Key="test", Lon=140, Lat=36 };
        var point=GeoPreview.LocatorPoint(airport,"test",plane)!.Value;
        Check(Math.Abs(point.X-160.2)<.001 && Math.Abs(point.Y-112.2)<.001 && point!=airportPoint &&
            GeoPreview.LocatorPoint(airport,null,plane)==airportPoint &&
            GeoPreview.LocatorPoint(airport,"missing",plane)==null &&
            GeoPreview.LocatorPoint(airport,"test",null)==null,"Tracked locator and airport restoration");
        var initial=GeoPreview.PositionLocator(outline,dot,point,size);
        var moved=GeoPreview.PositionLocator(outline,dot,new(point.X+9,point.Y-11),size);
        Check(initial.Map==moved.Map && ReferenceEquals(initial.Dot.Pixels,moved.Dot.Pixels) &&
            Math.Abs((moved.Dot.X-initial.Dot.X)*640-9)<.001 &&
            Math.Abs((moved.Dot.Y-initial.Dot.Y)*360+11)<.001,"Move marker without changing map texture");
        renderer.ScreenOverlays=[initial.Map];
        var mapOnly=Frame();
        renderer.ScreenOverlays=[initial.Map,initial.Dot];
        var marked=Frame();
        renderer.ScreenOverlays=[moved.Map,moved.Dot];
        Check(mapOnly!=clear && marked!=mapOnly && Frame()!=marked,"DX11 map and moving aircraft marker");
        var offshore=GeoPreview.PositionLocator(outline,dot,new(-100,350),size);
        Check(offshore.Dot.X>0 && offshore.Dot.Y+offshore.Dot.H<1 && offshore.Map.W<initial.Map.W,
            "Offshore aircraft and Japan fit together");
        renderer.ScreenOverlays=[];
        Check(Frame()==clear,"Locator disabled");
        Console.WriteLine("PASS DX11 Japan locator, live aircraft, offshore fit, airport restoration and OFF");
        Console.WriteLine("PASS DX11 overlay changes, no duplicate transfers, transparent cloud bypass and resource reuse");
    }

    // Real pipe, isolated hidden D3D surface. Never touch the live application profile.
    private static void TestCloudSwitches(string pipe)
    {
        using var window=new HwndSource(new HwndSourceParameters("CloudSwitch",960,540){WindowStyle=0});
        using var renderer=new TileRenderer();
        renderer.Initialize(window.Handle,960,540);
        renderer.SolarTime=new DateTimeOffset(2026,6,1,3,0,0,TimeSpan.Zero);
        renderer.Style=new(){CacheBackground=true, Atmosphere=true};
        renderer.Aspect=16/9f;
        const int side=TerrainExtent.Width;
        var flat=new float[side*side];
        var tile=Enumerable.Repeat((byte)90,side*side*4).ToArray();
        var client=new HimawariCloudClient(pipe);
        // Run the asynchronous dispatch tests without blocking a WPF synchronization context.
        Task.Run(()=>TestCloudRequests(client)).GetAwaiter().GetResult();
        int gaps=0, changes=0, immediate=0;
        HimawariClouds? current=null;
        var layer=new HimawariLayer(client,(image,opacity)=>{
            if(image==null)gaps++;
            changes++;
            current=image;
            renderer.SetHimawariClouds(image,opacity,true);
        });
        string[] codes=["RJTT","ROAH","RJCC","RJFF","RJAA","RJBB","RJGG","RJTT"];
        var timings=new List<double>();
        foreach(string code in codes)
        {
            var airport=AirportTourPlanner.Airports.Single(a=>a.Code==code);
            var view=new TerrainView(airport.Longitude,airport.Latitude,13);
            var old=current;
            var start=Stopwatch.GetTimestamp();
            layer.Preload(view,30,Environment.TickCount64,default,true).GetAwaiter().GetResult();
            Check(current==old,"Preloading changed the visible airport");
            double preload=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            start=Stopwatch.GetTimestamp();
            var task=layer.UpdateAsync(view,30,Environment.TickCount64,default,true);
            if(task.IsCompletedSuccessfully && current!=null)immediate++;
            task.GetAwaiter().GetResult();
            double latency=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            timings.Add(latency);
            Check(current!=null && current.West<view.Longitude && current.East>view.Longitude &&
                current.South<view.Latitude && current.North>view.Latitude,code+" missing cloud region: "+layer.Caption(view));
            renderer.Upload(TerrainMesh.Build(view,flat,side,default),tile);
            renderer.Draw(.3f,.45f,view.Distance,1,true);
            uint first=renderer.ColorSignature;
            renderer.Draw(.3f,.45f,view.Distance,1,true);
            uint stable=renderer.ColorSignature;
            Console.WriteLine($"SWITCH {code} prepare={preload:F2}ms bind={latency:F3}ms first={first:X8} stable={stable:X8} {current!.ObservedAt:O}");
        }
        Console.WriteLine($"SUMMARY ready={immediate}/{codes.Length} gaps={gaps} changes={changes} bindMean={timings.Average():F3}ms bindMax={timings.Max():F3}ms");
        Check(immediate==codes.Length && gaps==0 && changes==codes.Length,"Cloud gap at prepared airport");
        var oldPatch=current;
        var far=new TerrainView(139.78,35.55,9);
        Task.Run(()=>layer.UpdateAsync(far,30,Environment.TickCount64,default,true)).GetAwaiter().GetResult();
        Check(current!=null && current!=oldPatch && gaps==0,"Zoom lost valid cloud cover");
        layer.Reset();
        Check(current==null,"Cloud reset");
        Console.WriteLine($"PASS cloud switching, zoom and reset; GPU {renderer.HimawariTransfers}");
    }
}
