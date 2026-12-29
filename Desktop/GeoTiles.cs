#if GEO_PREVIEW
using CommonGeoRenderer;
using Win_JapanMap.Services;
using CommonGeoRenderer.Native;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Media.Imaging;

namespace Win_JapanMap;

internal sealed class GeoTiles(bool photo, HttpMessageHandler? handler = null) : IDisposable
{
    internal BingImagery? Bing {get;init;}
    public bool IncludeNightAtlas { get; init; }
    private volatile EsriBasemapSession? session;
    internal void SetSession(EsriBasemapSession value)
    {
        session = value;
        lock (cache) { cache.Clear(); order.Clear(); }
    }

    internal async Task<string> CreditsAsync(EsriBasemapSession current, CancellationToken ct)
    {
        using var request = EsriImagery.Request(current);
        using var response = await client.SendAsync(request, ct);
        await EsriImagery.CheckAsync(response, ct);
        using var doc = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        var credit = doc.RootElement.GetProperty("copyrightText").GetString();
        return !string.IsNullOrWhiteSpace(credit) ? credit : throw new InvalidDataException("Esri 出典取得失敗");
    }

    const int Size = TerrainView.Size;
    readonly HttpClient client = new(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(15) };
    readonly Dictionary<string, Tile> cache = new();
    readonly Queue<string> order = new();
    readonly SemaphoreSlim gate = new(1);
    sealed record Tile(byte[] Color, float[] Height, bool MissingMap, bool MissingDem);

    private async Task<byte[]?> ReadAsync(string path, CancellationToken ct, EsriBasemapSession? current = null,bool bing=false)
    {
        using var request = current == null
            ? new HttpRequestMessage(HttpMethod.Get, bing?Bing!.Tile(path):"https://cyberjapandata.gsi.go.jp/xyz/" + path)
            : EsriImagery.Request(current, path);
        using var response = await client.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (current != null) await EsriImagery.CheckAsync(response, ct);
        response.EnsureSuccessStatusCode();
        using var stream = new MemoryStream(await response.Content.ReadAsByteArrayAsync(ct));
        var frame = BitmapFrame.Create(stream);
        if (frame.PixelWidth != 256 || frame.PixelHeight != 256) throw new InvalidDataException(path);
        var bytes = new byte[256 * 256 * 4];
        new FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Bgra32, null, 0)
            .CopyPixels(bytes, 1024, 0);
        for (int i = 0; i < bytes.Length; i += 4)
            (bytes[i], bytes[i+2]) = (bytes[i+2], bytes[i]);
        return bytes;
    }

    private async Task<Tile> FetchAsync(string key, CancellationToken ct)
    {
        var current = session;
        if (current?.ExpiresAt <= DateTimeOffset.UtcNow) throw new UnauthorizedAccessException();
        lock (cache) if (cache.TryGetValue(key, out var hit)) return hit;
        var dem = await ReadAsync($"dem_png/{key}.png", ct);
        var image = Bing!=null?await ReadAsync(key,ct,bing:true):current != null ? await ReadAsync(key, ct, current) : await ReadAsync(photo ? $"seamlessphoto/{key}.jpg" : $"std/{key}.png", ct);
        var heights = new float[65536];
        if (dem != null)
            for (int i = 0; i < heights.Length; i++)
                heights[i] = TerrainView.Elevation(dem[4*i], dem[4*i+1], dem[4*i+2]);
        var pixels = image ?? new byte[65536 * 4];
        if (image == null)
            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = 130; pixels[i+1] = 171; pixels[i+2] = 202; pixels[i+3] = 255;
            }
        var tile = new Tile(pixels, heights, image == null, dem == null);
        lock (cache)
        {
            ct.ThrowIfCancellationRequested();
            if (current != session) throw new OperationCanceledException();
            if (order.Count >= 128) cache.Remove(order.Dequeue());
            cache.Add(key, tile);
            order.Enqueue(key);
        }
        return tile;
    }

    internal async Task Preload(TerrainView view,CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            await LayerAsync(view,token);
            await LayerAsync(view with {Zoom=TerrainExtent.MiddleLevel(view.Level)},token,TerrainExtent.MiddleSize(view.Level));
            await LayerAsync(view with {Zoom=TerrainExtent.ParentLevel(view.Level)},token,TerrainExtent.ParentSize(view.Level));
        }
        finally{gate.Release();}
    }

    // One producer changes the number of in-flight downloads between tiles.
    // A lower limit never aborts an active tile or skips any requested imagery.
    internal static async Task ForEachTileAsync<T>(IEnumerable<T> tiles, PreloadBudget? budget,
        CancellationToken token, Func<T,CancellationToken,ValueTask> load)
    {
        if (budget == null)
        {
            await Parallel.ForEachAsync(tiles, new ParallelOptions { MaxDegreeOfParallelism=3, CancellationToken=token }, load);
            return;
        }

        var active = new List<Task>(3);
        using var batch = CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            foreach (var tile in tiles)
            {
                token.ThrowIfCancellationRequested();
                var policy = budget.Sample();
                if (active.Count >= policy.Loads)
                {
                    // Pace bursts, not each individual download. Reap every
                    // completed request so the whole budget can be reused.
                    await Task.Delay(policy.DelayMs,token);
                    do
                    {
                        await Task.WhenAny(active);
                        for (int i=active.Count-1; i>=0; --i)
                        {
                            if (!active[i].IsCompleted) continue;
                            await active[i];
                            active.RemoveAt(i);
                        }
                    } while (active.Count >= policy.Loads);
                }
                active.Add(load(tile,batch.Token).AsTask());
            }
            await Task.WhenAll(active);
        }
        catch
        {
            batch.Cancel();
            // Wait for all writers before releasing the terrain gate.
            try { await Task.WhenAll(active); } catch { /* preserve the initial error */ }
            throw;
        }
    }

    private async Task<(float[] Heights, byte[] Pixels, int MapsMissing, int DemMissing)> LayerAsync(
        TerrainView view, CancellationToken token,int size=Size, PreloadBudget? budget=null)
    {
        var (left, top) = view.Origin();
        left-=(size-Size)/2;top-=(size-Size)/2;
        var heights = new float[size * size];
        var pixels = new byte[heights.Length * 4];
        if (top < 0 || top + size > (256 << view.Level))
            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = 130; pixels[i+1] = 171; pixels[i+2] = 202; pixels[i+3] = 255;
            }
        var tiles = (from x in Enumerable.Range(left >> 8, size/256+1)
                     from y in Enumerable.Range(top >> 8, size/256+1)
                     where y >= 0 && y < (1 << view.Level) && x*256 < left+size && y*256 < top+size select (x,y)).ToArray();
        int maps = 0, dems = 0;
        await ForEachTileAsync(tiles, budget, token,
            async (xy, ct) =>
            {
                var (x, y) = xy;
                int wrappedX = x & ((1 << view.Level) - 1);
                var tile = await FetchAsync($"{view.Level}/{wrappedX}/{y}", ct);
                if (tile.MissingMap) Interlocked.Increment(ref maps);
                if (tile.MissingDem) Interlocked.Increment(ref dems);
                int dx = x*256 - left, dy = y*256 - top;
                int start = Math.Max(0, dx), length = Math.Min(size, dx+256) - start;
                for (int row = Math.Max(0,dy); row < Math.Min(size,dy+256); row++)
                {
                    int src = (row-dy)*256 + start-dx, dest = row*size + start;
                    Array.Copy(tile.Height, src, heights, dest, length);
                    Array.Copy(tile.Color, src*4, pixels, dest*4, length*4);
                }
            });
        return (heights, pixels, maps, dems);
    }

    public async Task<(TerrainMesh Mesh, byte[] Pixels, int MapsMissing, int DemMissing)> LoadAsync(TerrainView view, CancellationToken token,IReadOnlySet<string>? resident=null, PavementLayer? cachedPavement=null, PreloadBudget? budget=null)
    {
        await gate.WaitAsync(token);
        try
        {
            var parent = view with { Zoom = TerrainExtent.ParentLevel(view.Level) };
            var near = await LayerAsync(view, token,budget:budget);
            var middle = view with { Zoom = TerrainExtent.MiddleLevel(view.Level) };
            int middleSize=TerrainExtent.MiddleSize(view.Level);
            var mid = await LayerAsync(middle,token,middleSize,budget);
            bool extend=parent.Level!=middle.Level;
            int farSize=TerrainExtent.ParentSize(view.Level);
            var far = extend ? await LayerAsync(parent,token,farSize,budget) : mid;
            var (mx,my)=middle.Origin();
            mx-=(middleSize-Size)/2;my-=(middleSize-Size)/2;
            int middleShift=view.Level-middle.Level;
            const int width = TerrainExtent.Width;
            var heights = new float[width * width];
            var pixels = new byte[width * width * 4];
            var (left, top) = view.Origin();
            var (px, py) = parent.Origin();
            px-=(farSize-Size)/2;py-=(farSize-Size)/2;
            int shift = view.Level - parent.Level;
            for (int y = 0; y < width; y++)
            {
                token.ThrowIfCancellationRequested();
                int sy = TerrainExtent.Sample(y, view.Level);
                int fy = ((top + sy) >> shift) - py;
                for (int x = 0; x < width; x++)
                {
                    int sx = TerrainExtent.Sample(x, view.Level);
                    int fx = ((left + sx) >> shift) - px;
                    int dest = y * width + x, coarse = fy * farSize + fx;
                    int ix=((left+sx)>>middleShift)-mx;
                    int iy=((top+sy)>>middleShift)-my;
                    float blend=extend?Math.Clamp(Math.Min(Math.Min(ix,iy),middleSize-1-Math.Max(ix,iy))/40f,0,1):0;
                    int midIndex=blend>0?iy*middleSize+ix:0;
                    float baseHeight=float.Lerp(far.Heights[coarse],mid.Heights[midIndex],blend);
                    int edge = Math.Min(Math.Min(sx, sy), Size - 1 - Math.Max(sx, sy));
                    if (edge < 0)
                    {
                        heights[dest] = baseHeight;
                        for(int k=0;k<4;k++)
                            pixels[dest*4+k]=(byte)float.Lerp(far.Pixels[coarse*4+k],mid.Pixels[midIndex*4+k],blend);
                        continue;
                    }
                    int fine = sy * Size + sx;
                    float weight = Math.Min(1f, edge / 24f);
                    heights[dest] = float.Lerp(baseHeight, near.Heights[fine], weight);
                    for (int k = 0; k < 4; k++)
                        pixels[dest*4+k] = (byte)float.Lerp(extend?mid.Pixels[midIndex*4+k]:far.Pixels[coarse*4+k], near.Pixels[fine*4+k], weight);
                }
            }
            var mesh = TerrainMesh.Build(view, heights, width, token) with { MidPhoto=mid.Pixels,FarPhoto=far.Pixels };
            if (IncludeNightAtlas)
            {
                mesh = mesh with { Emission = GeoNightAtlas.Build(view, token), RegionalLights = GeoNightAtlas.RegionalLights,
                    Lamps=GeoNightAtlas.Lamps(view,token,out var bases), LampGround=bases };
                mesh = AirportAssets.Attach(mesh, DesktopApp.Scenery, token, resident, cachedPavement);
                if (DesktopApp.Rendering.BuildingCullingEnableBit)
                    for (int i=0; i<mesh.Scenery.Length; ++i)
                    {
                        token.ThrowIfCancellationRequested();
                        mesh.Scenery[i] = mesh.Scenery[i].WithVisibilityBounds();
                    }
            }
            return (mesh, pixels,
                near.MapsMissing + far.MapsMissing + (extend?mid.MapsMissing:0), near.DemMissing + far.DemMissing + (extend?mid.DemMissing:0));
        }
        finally { gate.Release(); }
    }

    // Refine the inner ~8 km at Haneda. Do not request DEM above its native zoom.
    internal async Task<(byte[] Data,int X,int Y,int Loaded)> Detail(TerrainView view,CancellationToken ct,PreloadBudget? budget=null)
    {
        const int size=2048;
        var current=session;
        var (left,top)=view.Origin();
        int x0=((left+384)*4+128)/256-4;
        int y0=((top+384)*4+128)/256-4;
        var rgba=new byte[size*size*4];
        int loaded=0;
        await ForEachTileAsync(Enumerable.Range(0,64),budget,ct,async (i,token)=>{
            int x=i%8,y=i/8;
            string key=$"{view.Level+2}/{x0+x}/{y0+y}";
            byte[]? image;
            try{
                image=Bing!=null?await ReadAsync(key,token,bing:true):current!=null ? await ReadAsync(key,token,current) :
                    await ReadAsync(photo?$"seamlessphoto/{key}.jpg":$"std/{key}.png",token);
            }catch(HttpRequestException){return;}
            if(image==null)return;
            for(int row=0;row<256;row++)
                Buffer.BlockCopy(image,row*1024,rgba,((y*256+row)*size+x*256)*4,1024);
            Interlocked.Increment(ref loaded);
        });
        return (rgba,(left+384)*4-x0*256,(top+384)*4-y0*256,loaded);
    }

    public void Dispose() => client.Dispose();
}
#endif
