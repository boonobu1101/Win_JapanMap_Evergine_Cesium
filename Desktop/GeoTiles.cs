#if GEO_PREVIEW
using CommonGeoRenderer;
using Win_JapanMap.Services;
using CommonGeoRenderer.Native;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Numerics;
using System.Runtime.InteropServices;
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
    // Keep the decoded DEM in WPF's native BGR order. A missing tile
    // needs only a cache entry, not two 256 KiB arrays of fallback values.
    sealed record Tile(byte[]? Color, byte[]? Dem);

    private async Task<byte[]?> ReadAsync(string path, CancellationToken ct, EsriBasemapSession? current = null,bool bing=false,
        bool elevation=false)
    {
        using var request = current == null
            ? new HttpRequestMessage(HttpMethod.Get, bing?Bing!.Tile(path):"https://cyberjapandata.gsi.go.jp/xyz/" + path)
            : EsriImagery.Request(current, path);
        using var response = await client.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (current != null) await EsriImagery.CheckAsync(response, ct);
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync(ct);
        var frame = BitmapFrame.Create(stream);
        if (frame.PixelWidth != 256 || frame.PixelHeight != 256) throw new InvalidDataException(path);
        // Preserve the original alpha conversion for indexed and transparent
        // PNGs. For native 24-bit DEMs no expansion or conversion is needed.
        if (elevation && frame.Format == System.Windows.Media.PixelFormats.Bgr24)
        {
            var bgr = GC.AllocateUninitializedArray<byte>(256 * 256 * 3);
            frame.CopyPixels(bgr, 256 * 3, 0);
            return bgr;
        }
        var bytes = GC.AllocateUninitializedArray<byte>(256 * 256 * 4);
        BitmapSource source = frame.Format == System.Windows.Media.PixelFormats.Bgra32 ? frame
            : new FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        source.CopyPixels(bytes, 1024, 0);
        if (!elevation)
        {
            // BGRA to RGBA. Each 256-pixel row contains whole SIMD vectors.
            var colors = MemoryMarshal.Cast<byte,Vector<uint>>(bytes.AsSpan());
            var blue = new Vector<uint>(0xffu);
            for (int i=0;i<colors.Length;i++)
            {
                var value = colors[i];
                var swap = (value ^ (value >> 16)) & blue;
                colors[i] = value ^ swap ^ (swap << 16);
            }
        }
        return bytes;
    }

    private async Task<Tile> FetchAsync(string key, CancellationToken ct)
    {
        var current = session;
        if (current?.ExpiresAt <= DateTimeOffset.UtcNow) throw new UnauthorizedAccessException();
        lock (cache) if (cache.TryGetValue(key, out var hit)) return hit;
        var dem = await ReadAsync($"dem_png/{key}.png", ct, elevation:true);
        var image = Bing!=null?await ReadAsync(key,ct,bing:true):current != null ? await ReadAsync(key, ct, current) : await ReadAsync(photo ? $"seamlessphoto/{key}.jpg" : $"std/{key}.png", ct);
        var tile = new Tile(image, dem);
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

    private sealed record Layer(float[] Heights, byte[] Pixels, int[] X, int[] Y, int MapsMissing, int DemMissing);

    // Map each grid sample to its source pixel once. Adjacent samples can
    // share a pixel in the coarser layers. Find the first one at each boundary
    // so every parallel tile writes a disjoint rectangle of the output grid.
    private static int FirstSample(int[] samples, int pixel)
    {
        int lo = 0, hi = samples.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (samples[mid] < pixel) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private async Task<Layer> LayerAsync(TerrainView view, CancellationToken token, int size=Size,
        PreloadBudget? budget=null, TerrainView? meshView=null)
    {
        var (left, top) = view.Origin();
        token.ThrowIfCancellationRequested();
        left-=(size-Size)/2;top-=(size-Size)/2;
        const int width = TerrainExtent.Width;
        // A cache-only preload has no composited image. Full-resolution colour
        // is still required for rendering, but only mesh vertices need heights.
        float[] heights = meshView.HasValue ? new float[width * width] : [];
        // Tile writers fill every colour pixel, including 404s. Outside the
        // Mercator Y range the uncovered rows are filled before starting them.
        // Heights must remain zero for missing DEM samples.
        byte[] pixels = meshView.HasValue ? GC.AllocateUninitializedArray<byte>(size * size * 4) : [];
        int[] xs = [], ys = [];
        const uint missingColour = 0xffcaab82; // RGBA (130,171,202,255) on Windows
        if (meshView is { } target)
        {
            var (originX, originY) = target.Origin();
            int shift = target.Level - view.Level;
            xs = new int[width];
            ys = new int[width];
            for (int i = 0; i < width; i++)
            {
                int sample = TerrainExtent.Sample(i, target.Level);
                xs[i] = ((originX + sample) >> shift) - left;
                ys[i] = ((originY + sample) >> shift) - top;
            }
            if (top < 0 || top + size > (256 << view.Level))
                MemoryMarshal.Cast<byte,uint>(pixels.AsSpan()).Fill(missingColour);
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
                if (!meshView.HasValue) return;
                if (tile.Color == null) Interlocked.Increment(ref maps);
                int dx = x*256 - left, dy = y*256 - top;
                int start = Math.Max(0, dx), end = Math.Min(size, dx+256);
                int firstRow = Math.Max(0,dy), lastRow = Math.Min(size,dy+256);
                for (int row = firstRow; row < lastRow; row++)
                {
                    int src = (row-dy)*256 + start-dx, dest = row*size + start;
                    if (tile.Color != null) Array.Copy(tile.Color, src*4, pixels, dest*4, (end-start)*4);
                    else MemoryMarshal.Cast<byte,uint>(pixels.AsSpan(dest*4,(end-start)*4)).Fill(missingColour);
                }
                if (tile.Dem is not { } dem) { Interlocked.Increment(ref dems); return; }
                int stride = dem.Length / (256*256);
                int x0 = FirstSample(xs,start), x1 = FirstSample(xs,end);
                int y0 = FirstSample(ys,firstRow), y1 = FirstSample(ys,lastRow);
                for (int j = y0; j < y1; j++)
                {
                    int row = (ys[j]-dy)*256 - dx;
                    for (int i = x0; i < x1; i++)
                    {
                        int p = stride*(row+xs[i]);
                        heights[j*width+i] = TerrainView.Elevation(dem[p+2],dem[p+1],dem[p]);
                    }
                }
            });
        return new(heights, pixels, xs, ys, maps, dems);
    }

    public async Task<(TerrainMesh Mesh, byte[] Pixels, int MapsMissing, int DemMissing)> LoadAsync(TerrainView view, CancellationToken token,IReadOnlySet<string>? resident=null, PavementLayer? cachedPavement=null, PreloadBudget? budget=null)
    {
        await gate.WaitAsync(token);
        try
        {
            var parent = view with { Zoom = TerrainExtent.ParentLevel(view.Level) };
            var near = await LayerAsync(view, token,budget:budget,meshView:view);
            var middle = view with { Zoom = TerrainExtent.MiddleLevel(view.Level) };
            int middleSize=TerrainExtent.MiddleSize(view.Level);
            var mid = await LayerAsync(middle,token,middleSize,budget,view);
            bool extend=parent.Level!=middle.Level;
            int farSize=TerrainExtent.ParentSize(view.Level);
            var far = extend ? await LayerAsync(parent,token,farSize,budget,view) : mid;
            const int width = TerrainExtent.Width;
            // Each source height is consumed once. Reuse the far grid in place.
            var heights = far.Heights;
            var pixels = GC.AllocateUninitializedArray<byte>(width * width * 4);
            var output = MemoryMarshal.Cast<byte,uint>(pixels.AsSpan());
            var farColors = MemoryMarshal.Cast<byte,uint>(far.Pixels.AsSpan());
            var midColors = MemoryMarshal.Cast<byte,uint>(mid.Pixels.AsSpan());
            const int feather = 24, solidWidth = Size - 2 * feather;
            for (int y = 0; y < width; y++)
            {
                token.ThrowIfCancellationRequested();
                int sy = near.Y[y], iy = mid.Y[y], fy = far.Y[y];
                for (int x = 0; x < width; x++)
                {
                    // The central square has native pixel spacing and a near
                    // weight of one. Interpolate only the transition bands.
                    if (x == TerrainExtent.Margin + feather && (uint)(sy - feather) < solidWidth)
                    {
                        int start = y * width + x;
                        Array.Copy(near.Heights,start,heights,start,solidWidth);
                        Array.Copy(near.Pixels,(sy*Size+feather)*4,pixels,start*4,solidWidth*4);
                        x += solidWidth - 1;
                        continue;
                    }
                    int sx = near.X[x], ix = mid.X[x], fx = far.X[x];
                    int dest = y * width + x, coarse = fy * farSize + fx;
                    float blend=extend?Math.Clamp(Math.Min(Math.Min(ix,iy),middleSize-1-Math.Max(ix,iy))/40f,0,1):0;
                    int midIndex=blend>0?iy*middleSize+ix:0;
                    int edge = Math.Min(Math.Min(sx, sy), Size - 1 - Math.Max(sx, sy));
                    if (edge < 0)
                    {
                        if (blend == 0)
                        {
                            output[dest] = farColors[coarse];
                            continue;
                        }
                        if (blend == 1)
                        {
                            output[dest] = midColors[midIndex];
                            heights[dest] = mid.Heights[dest];
                            continue;
                        }
                        heights[dest] = float.Lerp(far.Heights[dest],mid.Heights[dest],blend);
                        for(int k=0;k<4;k++)
                            pixels[dest*4+k]=(byte)float.Lerp(far.Pixels[coarse*4+k],mid.Pixels[midIndex*4+k],blend);
                        continue;
                    }
                    int fine = sy * Size + sx;
                    float baseHeight=float.Lerp(far.Heights[dest],mid.Heights[dest],blend);
                    float weight = Math.Min(1f, edge / (float)feather);
                    heights[dest] = float.Lerp(baseHeight, near.Heights[dest], weight);
                    for (int k = 0; k < 4; k++)
                        pixels[dest*4+k] = (byte)float.Lerp(extend?mid.Pixels[midIndex*4+k]:far.Pixels[coarse*4+k], near.Pixels[fine*4+k], weight);
                }
            }
            var mesh = TerrainMesh.Build(view, heights, width, token, takeHeightOwnership:true)
                with { MidPhoto=mid.Pixels,FarPhoto=far.Pixels };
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
