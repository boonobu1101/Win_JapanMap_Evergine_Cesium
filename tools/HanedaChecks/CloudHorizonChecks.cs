using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Windows.Interop;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Himawari.Link;
using Win_JapanMap;

internal static partial class Program
{
    // UA867 at 13:53 JST. A uniform test deck isolates region edges from gaps
    // in the real weather. No live producer or satellite files are needed.
    private static void TestCloudHorizon()
    {
        var view = new TerrainView(143.67108,38.24359,14);
        var (local,combined) = Task.Run(()=>LoadFlightClouds(view)).GetAwaiter().GetResult();
        using var window = new HwndSource(new HwndSourceParameters("CloudHorizon",640,360){WindowStyle=0});
        using var renderer = new TileRenderer();
        SetupWeather(renderer,window,view);
        renderer.Aspect=640f/360;
        uint[] Frame(HimawariClouds? patch,float yaw)
        {
            renderer.SetHimawariClouds(patch,.30f);
            renderer.CaptureResolved(yaw,.015f,600,1);
            return renderer.VerifiedPixels.ToArray();
        }
        // The resolved sky can vary by one 8-bit step between swap-chain buffers.
        static int Delta(uint a,uint b)
        {
            int d=0;
            for(int shift=0;shift<24;shift+=8)
                d=Math.Max(d,Math.Abs((int)((a>>shift)&255)-(int)((b>>shift)&255)));
            return d;
        }
        foreach(int gain in new[]{3,1})
        foreach(float heading in new[]{21f,111f,201f,291f})
        {
            renderer.FocusHeight=39975*.3048f*gain;
            renderer.Style=new() { CacheBackground=true, Atmosphere=true, AltitudeScale=gain,
                MapQualityPercent=gain==3 ? 200 : 0 };
            float yaw=-heading*MathF.PI/180;
            var sky=Frame(null,yaw);
            var close=Frame(local,yaw);
            var full=Frame(combined,yaw);
            var uploads=renderer.HimawariTransfers.Uploads;
            Check(full.Zip(Frame(combined,yaw),Delta).Max()<=1 && uploads==renderer.HimawariTransfers.Uploads,
                "Stable far cloud texture");
            var regional=Frame(combined.Distant,yaw);
            int added=0, holes=0, nearChanges=0;
            for(int i=0;i<full.Length;i++)
            {
                if(Delta(regional[i],sky[i])>8 && Delta(close[i],sky[i])<=1 && Delta(full[i],sky[i])>8)added++;
                if(Delta(regional[i],sky[i])>8 && Delta(full[i],sky[i])<=1)holes++;
                int nearRow=gain==3 ? 342 : 270;
                if(i>=640*nearRow && Delta(full[i],close[i])>1)nearChanges++;
            }
            Console.WriteLine($"Cloud horizon x{gain} {heading} degrees: added={added}, holes={holes}, nearChanges={nearChanges}");
            Check(added>(gain==3 ? 10000 : 1000) && holes<100 && nearChanges==0,"Cloud horizon extends without a seam or loss of local detail");
            int maxDelta=close.Zip(Frame(local,yaw),Delta).Max();
            Check(maxDelta<=1,$"Local-only cache restoration: delta {maxDelta}");
        }
        var clear=local with {Rgba=new byte[local.Rgba.Length]};
        var clearSky=Frame(clear,0);
        var offshore=Frame(clear with {Distant=combined.Distant},0);
        Check(clearSky.Zip(offshore,Delta).Count(d=>d>8)>1000 && clearSky.Zip(offshore,Delta).Skip(640*270).Max()<=1,
            "A clear local patch must neither hide distant clouds nor inherit their weather");
        Console.WriteLine("PASS DX11 high flight cloud horizon, four directions, cached layers and local clear sky");
    }

    private static async Task<(HimawariClouds Local,HimawariClouds Combined)> LoadFlightClouds(TerrainView view)
    {
        string pipe="JapanMap-Test-"+Guid.NewGuid().ToString("N");
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var token=timeout.Token;
        async Task Serve()
        {
            // Local, regional, recentered local, recentered with a new observation,
            // then a stale wide response which must not be mixed into that image.
            for(int i=0;i<5;i++)
            {
                using var server=new NamedPipeServerStream(pipe,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(token);
                using var reader=new StreamReader(server,leaveOpen:true);
                var req=JsonSerializer.Deserialize<CloudRegion>((await reader.ReadLineAsync(token))!,JsonSerializerOptions.Web);
                bool regional=i is 1 or 4;
                Check(req.Width==(regional ? 1024 : 600) && req.Height==(regional ? 832 : 600),"Flight coverage size");
                var observedAt=DateTimeOffset.UnixEpoch.AddMinutes(i==3 ? 10 : 0);
                var pixels=new byte[req.Width*req.Height*4];
                for(int n=0;n<pixels.Length;n+=4)
                {
                    pixels[n]=38; pixels[n+1]=30; pixels[n+2]=230; pixels[n+3]=255;
                }
                var header=JsonSerializer.Serialize(new {version=1,status="ok",frame=$"frame{i}",observedAt,
                    req.West,req.South,req.East,req.North,req.Width,req.Height,byteLength=pixels.Length});
                await server.WriteAsync(System.Text.Encoding.UTF8.GetBytes(header+"\n"),token);
                await server.WriteAsync(pixels,token);
            }
        }
        var serving=Serve();
        var images=new List<HimawariClouds>();
        var layer=new HimawariLayer(new HimawariCloudClient(pipe),(patch,_)=>{if(patch!=null)images.Add(patch);});
        await layer.UpdateAsync(view,65,0,token,highFlight:true);
        Check(images.Count==2 && images[0].Distant==null && images[1].Distant!=null &&
            ReferenceEquals(images[0].Rgba,images[1].Rgba),"Publish local first, then add distant coverage");
        await layer.UpdateAsync(view with { Longitude=view.Longitude+1 },65,1000,token,highFlight:true);
        Check(ReferenceEquals(images[^1].Distant?.Rgba,images[1].Distant!.Rgba),"Reuse wide raster on recenter");
        await layer.UpdateAsync(view with { Longitude=view.Longitude+1 },65,1500,token,highFlight:false);
        Check(images[^1].Distant==null && images[^1].West>images[0].West,"Drop distant coverage at low altitude");
        await layer.UpdateAsync(view,65,2000,token,highFlight:true);
        await serving;
        Check(images[^1].ObservedAt==DateTimeOffset.UnixEpoch.AddMinutes(10) && images[^1].Distant==null,
            "Do not mix different observations");
        layer.Reset();
        return (images[0],images[1]);
    }
}
