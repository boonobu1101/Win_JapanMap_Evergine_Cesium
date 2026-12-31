using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using System.Windows.Interop;

internal static partial class Program
{
    private static void TestSeaAtlas()
    {
        using var window = new HwndSource(new HwndSourceParameters("SeaAtlas",640,360){WindowStyle=0});
        using var renderer = new TileRenderer();
        renderer.Initialize(window.Handle,640,360);
        renderer.SolarTime = new DateTimeOffset(2026,6,1,3,0,0,TimeSpan.Zero);
        const int side=TerrainExtent.Width;
        var grey=Enumerable.Repeat((byte)98,side*side*4).ToArray();
        uint[] Frame(TerrainView view, float elevation=0)
        {
            var dem = new float[side*side];
            if (elevation!=0) Array.Fill(dem,elevation);
            renderer.Upload(TerrainMesh.Build(view,dem,side,default),grey);
            renderer.Draw(0,1.56f,view.Distance,1,true);
            return renderer.VerifiedPixels.ToArray();
        }
        static int Red(uint p) => (int)(p&255);
        static int Blue(uint p) => (int)((p>>16)&255);
        const int centre=180*640+320;
        var bay = new TerrainView(139.84,35.48,13);
        var sea = Frame(bay);
        var pacific = Frame(new(141,34.5,13));
        var land = Frame(new(139.70,35.69,13));
        var pier = Frame(bay,5);
        Console.WriteLine($"Tokyo Bay={sea[centre]:X8} Pacific={pacific[centre]:X8} Shinjuku={land[centre]:X8} pier={pier[centre]:X8}");
        Check(Blue(sea[centre])-Red(sea[centre])>60 && Blue(pacific[centre])-Red(pacific[centre])>40 &&
            Blue(pacific[centre])+35<Blue(sea[centre]),"Japan sea palette and depth variation");
        Check(Math.Abs(Blue(land[centre])-Red(land[centre]))<3 &&
              Math.Abs(Blue(pier[centre])-Red(pier[centre]))<3,"Sea covered a land sample");
        var shore = new TerrainView(139.84,35.48,10);
        var daylight = Frame(shore);
        Check(daylight.Count(p=>Blue(p)-Red(p)>60)>2000 && daylight.Count(p=>Math.Abs(Blue(p)-Red(p))<4)>2000,
            "Land and sea missing in Tokyo Bay");
        var clearStyle = renderer.Style;
        renderer.Style = clearStyle with { TerrainHaze=new(0,1000) };
        var hazy = Frame(shore);
        renderer.SetHimawariClouds(new HimawariClouds(138,34,142,38,1,1,[102,85,255,255],DateTimeOffset.UnixEpoch),1);
        var cloudy = Frame(shore);
        Check(Different(daylight,cloudy)>10000,"Overcast layer absent");
        // Trace across the land/sea transitions and look for the dark keyline
        // against a uniform white cloud bank at those same screen positions.
        int crossings=0, marked=0, rims=0;
        for(int y=0; y<360; y++)
        for(int x=6; x<634; x++)
        {
            int i=y*640+x;
            if (Math.Abs(Blue(daylight[i-4])-Red(daylight[i-4]))>4 ||
                Blue(daylight[i+4])-Red(daylight[i+4])<60) continue;
            crossings++;
            int peak=0;
            for(int d=-3; d<=3; d++) peak=Math.Max(peak,Red(hazy[i+d]));
            if(peak>6+(Red(hazy[i-6])+Red(hazy[i+6]))/2) rims++;
            int darkest=255;
            for(int d=-3; d<=3; d++) darkest=Math.Min(darkest,Red(cloudy[i+d]));
            if(darkest+24<(Red(cloudy[i-6])+Red(cloudy[i+6]))/2) marked++;
        }
        Console.WriteLine($"Overcast shoreline contrast at {marked}/{crossings} transition samples");
        Check(crossings>100 && marked>crossings/4,"Coastline lost under overcast");
        Console.WriteLine($"PASS shoreline with full haze: {rims}/{crossings} transitions");
        Check(rims>crossings/4,"Coastline lost under full haze");
        renderer.Style = clearStyle;
        renderer.SetHimawariClouds(null,0);
        Check(daylight.SequenceEqual(Frame(shore)), "Sea was tied to cloud feed");
        Console.WriteLine("PASS ocean colour, land and pier isolation, Tokyo Bay and cloud OFF restoration");
    }
}
