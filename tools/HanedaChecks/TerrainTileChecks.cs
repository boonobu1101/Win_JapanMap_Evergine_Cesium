using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommonGeoRenderer;
using Win_JapanMap;

internal static partial class Program
{
    // Exercise the production downloader and WPF decoder without contacting a
    // map service. Encode tile-local X/Y in the two low bytes of the elevation.
    private sealed class TerrainTileSource : HttpMessageHandler
    {
        private readonly byte[] png;
        internal int Requests;
        internal bool Missing;

        internal TerrainTileSource(bool rgb24=false)
        {
            int stride = rgb24 ? 3 : 4;
            var data = new byte[256*256*stride];
            for (int i=0;i<256*256;i++)
            {
                data[stride*i] = (byte)i;
                data[stride*i+1] = (byte)(i>>8);
                if (!rgb24) data[stride*i+3] = 255;
            }
            var bitmap = BitmapSource.Create(256,256,96,96,rgb24 ? PixelFormats.Bgr24 : PixelFormats.Bgra32,null,data,256*stride);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            png = stream.ToArray();
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Interlocked.Increment(ref Requests);
            return Task.FromResult(Missing ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(png) });
        }
    }

    private static void TestTerrainTiles()
    {
        const int n=TerrainExtent.Width, size=TerrainView.Size;
        var source = new TerrainTileSource();
        using var tiles = new GeoTiles(false,source);
        var view = new TerrainView(139.78,35.55,9);
        tiles.Preload(view,default).GetAwaiter().GetResult();
        int preload = source.Requests;
        var overview = tiles.LoadAsync(view,default).GetAwaiter().GetResult();
        Check(preload>0 && source.Requests==preload && overview.Mesh.MidPhoto!=null &&
            ReferenceEquals(overview.Mesh.MidPhoto,overview.Mesh.FarPhoto),"Preloaded overview layers");
        using (var rgb = new GeoTiles(false,new TerrainTileSource(rgb24:true)))
        {
            var native = rgb.LoadAsync(view,default).GetAwaiter().GetResult();
            Check(native.Mesh.Points.AsSpan().SequenceEqual(overview.Mesh.Points) &&
                native.Pixels.AsSpan().SequenceEqual(overview.Pixels),"24/32 bit terrain colours or elevations");
        }

        view = view with { Zoom=14 };
        var frame = tiles.LoadAsync(view,default).GetAwaiter().GetResult();
        var grid = frame.Mesh.CompactGrid ?? throw new InvalidOperationException("DEM ownership");
        var (left,top)=view.Origin();
        // Reconstruct the sampled DEM directly from global pixel positions,
        // including the stretched edge, repeated pixels and adjacent tiles.
        static float Height(int x,int y) => ((y & 255)*256+(x & 255))/100f;
        for(int y=0;y<n;y++)
        for(int x=0;x<n;x++)
        {
            int sx=TerrainExtent.Sample(x,view.Level), sy=TerrainExtent.Sample(y,view.Level);
            int u=left+sx, v=top+sy;
            float near=Height(u,v), mid=Height(u>>1,v>>1), far=Height(u>>3,v>>3);
            int i=y*n+x;
            float actual=frame.Mesh.Points[i].W;
            Check(grid[i]==frame.Mesh.Points[i] && grid.Elevation(i)==actual,"Reconstructed terrain vertex");
            if(sx>=24 && sx<size-24 && sy>=24 && sy<size-24)
                Check(actual==near,"Near DEM sample");
            else if(sx < -4000 || sy < -4000 || sx > 4800 || sy > 4800)
                Check(actual==far,"Far DEM sample");
            else if((sx<0 || sy<0 || sx>=size || sy>=size) &&
                Math.Max(Math.Abs(sx-size/2),Math.Abs(sy-size/2))<2400)
                Check(actual==mid,"Middle DEM sample");
        }
        var absent = new TerrainTileSource { Missing=true };
        using var ocean = new GeoTiles(false,absent);
        var fallback = ocean.LoadAsync(new(142,31,8),default).GetAwaiter().GetResult();
        Check(fallback.MapsMissing>0 && fallback.DemMissing==fallback.MapsMissing &&
            fallback.Mesh.Min==0 && fallback.Mesh.Max==0 &&
            fallback.Pixels.AsSpan(0,4).SequenceEqual(new byte[]{130,171,202,255}),"Missing tile fallback");
        Console.WriteLine("PASS offline map preload, near/middle/far DEM samples and missing tiles");
    }
}
