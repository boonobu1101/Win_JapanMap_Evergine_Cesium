using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Win_JapanMap;
using Win_JapanMap.Settings;

internal static partial class Program
{
    // Match the existing PersistentMapCache layout for GSI imagery only.
    // No fallback HTTP handler. Never alter files in the source cache.
    private sealed class PreviewMapCache(string root) : HttpMessageHandler
    {
        internal int Photos, Dem;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string url = request.RequestUri!.AbsoluteUri;
            bool height = url.StartsWith("https://cyberjapandata.gsi.go.jp/xyz/dem_png/", StringComparison.Ordinal);
            if (height || url.StartsWith("https://cyberjapandata.gsi.go.jp/xyz/seamlessphoto/", StringComparison.Ordinal))
            {
                string key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url)));
                string file = Path.Combine(root,key[..2],key[2..4],key+".bin");
                if (File.Exists(file))
                {
                    if (height) Interlocked.Increment(ref Dem); else Interlocked.Increment(ref Photos);
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                        { Content = new ByteArrayContent(File.ReadAllBytes(file)) });
                }
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static void ExportRainPreview(string directory, bool closeUp=false)
    {
        Directory.CreateDirectory(directory);
        const int w=1920, h=1080, n=TerrainExtent.Width;
        using var window = new HwndSource(new HwndSourceParameters("RainPreview",w,h){WindowStyle=0});
        using var renderer = new TileRenderer();
        renderer.Initialize(window.Handle,w,h);
        var cache = Environment.GetEnvironmentVariable("JAPANMAP_PREVIEW_CACHE");
        var noon = new DateTimeOffset(2026,3,20,3,0,0,TimeSpan.Zero);
        foreach (bool airport in new[]{false,true})
        {
            if (closeUp && !airport) continue;
            var view = closeUp ? new TerrainView(139.791,35.5514,15) : airport ? new TerrainView(139.789,35.551,14) : new TerrainView(139.50,35.77,11);
            // A fixed test elevation keeps rain coverage independent of DEM availability.
            var heights = Enumerable.Repeat(airport ? 5f : 35f,n*n).ToArray();
            var mesh = TerrainMesh.Build(view,heights,n,default);
            byte[] pixels = [];
            if (Directory.Exists(cache))
            {
                var handler = new PreviewMapCache(cache);
                using var tiles = new GeoTiles(true,handler);
                var layer = Task.Run(()=>tiles.LoadAsync(view,default)).GetAwaiter().GetResult();
                if (handler.Photos>0)
                {
                    pixels=layer.Pixels;
                    mesh=handler.Dem>0 ? layer.Mesh : mesh with { MidPhoto=layer.Mesh.MidPhoto, FarPhoto=layer.Mesh.FarPhoto };
                    Console.WriteLine($"GSI seamlessphoto, processed: {handler.Photos} cached, {handler.Dem} elevations, {layer.MapsMissing} missing");
                }
            }
            if (pixels.Length==0)
            {
                Console.WriteLine("Synthetic ground (no cached imagery)");
                pixels=new byte[n*n*4];
                for(int i=0;i<n*n;i++)
                {
                    int field=(i%n/17 + i/n/23)%3;
                    pixels[4*i]=(byte)(72+field*13);
                    pixels[4*i+1]=(byte)(99+field*8);
                    pixels[4*i+2]=61;
                    pixels[4*i+3]=255;
                }
            }
            if (airport)
            {
                var lamps=GeoNightAtlas.Lamps(view,default,out var bases);
                mesh=mesh with { Emission=GeoNightAtlas.Build(view,default), Lamps=lamps, LampGround=bases };
                mesh=AirportAssets.Attach(mesh,new HanedaScenerySettings
                    { HanedaDetailEnableBit=true,HanedaPavementEnableBit=true,DoubleHeightEnableBit=false },default);
                Check(mesh.Pavement!=null && mesh.Scenery.Length>0,"Preview airport missing");
            }
            renderer.Upload(mesh,pixels);
            const int side=256;
            var rain=new byte[side*side*4];
            for(int i=0;i<side*side;i++)
            {
                double x=(i%side+.5)/side-.5, y=(i/side+.5)/side-.5;
                double dx=x+.42*y+.025*Math.Sin(y*29);
                double shower=Math.Exp(-72*dx*dx-14*y*y);
                rain[i*4]=(byte)(255*(airport ? .55+.21*shower : shower));
                rain[i*4+2]=156;
                rain[i*4+3]=136;
            }
            var patch=new HimawariClouds(view.Longitude-.5,view.Latitude-.4,view.Longitude+.5,view.Latitude+.4,
                side,side,[],noon,rain);
            if (closeUp)
            {
                Pair("Apron-Day",noon,1.31f,.15f,155);
                Pair("Apron-Sunset",noon.AddMinutes(341),1.59f,.083f,210);
                Pair("Apron-Night",noon.AddHours(9),1.37f,.086f,175);
            }
            else if (!airport)
            {
                Pair("Kanto",noon,.20f,.45f,26500);
                // Use a broken cloud deck to show the view toward a distant shower.
                var deck = new byte[rain.Length];
                var cells = rain.ToArray();
                for (int i=0; i<deck.Length; i+=4)
                {
                    double x=(i/4%side+.5)/side-.5, y=(i/4/side+.5)/side-.5;
                    double dx=x+.29*y+.009*Math.Sin(y*73);
                    double core=Math.Exp(-640*dx*dx-320*y*y);
                    cells[i]=(byte)(255*core);
                    deck[i]=(byte)(95+18*core);
                    deck[i+1]=110;
                    deck[i+2]=165;
                    deck[i+3]=(byte)(235*Math.Pow(core,.22));
                }
                patch=patch with { Rgba=deck, Weather=cells };
                Pair("Rainband",noon,.32f,.10f,16400);
            }
            else
            {
                Pair("Haneda-Day",noon,1.48f,.27f,1900);
                Pair("Haneda-Sunset",noon.AddMinutes(345),1.58f,.145f,1820);
                Pair("Haneda-Night",noon.AddHours(9),1.48f,.24f,1900);
            }

            void Pair(string name,DateTimeOffset time,float yaw,float tilt,float distance)
            {
                renderer.SolarTime=time;
                renderer.SolarEffects=true;
                renderer.Style=new(){ Atmosphere=true, Night=true, Auto=true, TaxiwayLights=true, MapQualityPercent=125 };
                uint baseline=0;
                foreach(bool realistic in new[]{false,true})
                {
                    renderer.SetHimawariClouds(patch,patch.Rgba.Length>0 ? .60f : 0,!closeUp,1,realistic);
                    uint signature=renderer.CaptureResolved(yaw,tilt,distance,1,12);
                    if(!realistic) baseline=signature;
                    else Check(signature!=baseline,"Unchanged rain preview "+name);
                    var frame=renderer.VerifiedPixels;
                    var bgr=new byte[w*h*3];
                    for(int i=0;i<frame.Length;i++)
                    {
                        uint p=frame[i];
                        bgr[i*3]=(byte)(p>>16);
                        bgr[i*3+1]=(byte)(p>>8);
                        bgr[i*3+2]=(byte)p;
                    }
                    var image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr24,null,bgr,w*3);
                    var encoder=new BmpBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(image));
                    string file=Path.Combine(directory,name+(realistic?"-Realistic":"-Legacy")+".bmp");
                    using var stream=File.Create(file);
                    encoder.Save(stream);
                    Console.WriteLine($"{file} {signature:X8}");
                }
            }
        }
    }
}
