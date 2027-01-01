using System.IO;
using System.Net.Http;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Win_JapanMap.Settings;
using Evergine.Bindings.Draco;

namespace Win_JapanMap;

internal sealed partial class GeoPane
{
    private CancellationTokenSource? cityRequest;
    private async void LoadCity(TerrainView target,int version,TerrainGrid terrain)
    {
        cityRequest?.Cancel();
        if(target.Level<9)return;
        using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        cityRequest=request;
        try{
            await Task.Delay(DesktopApp.Scenery.WardThrottleEnableBit?1000:500,request.Token);
            int count=0,triangles=0;
            await Task.Run(()=>CityTiles.Load(target,terrain,request.Token,async (mesh,n)=>{
                if (DesktopApp.Rendering.BuildingCullingEnableBit) mesh=mesh.WithVisibilityBounds();
                await Dispatcher.InvokeAsync(()=>{
                    if(request.IsCancellationRequested || closed || version!=uploads || displayed?.Camera!=target.Camera)return;
                    renderer.AddCity([mesh with{CastShadow=DesktopApp.Scenery.Shadows}]);
                    count+=n;
                    triangles+=mesh.Indices.Length/3;
                    drawPending=true;
                    Subscribe();
                },System.Windows.Threading.DispatcherPriority.Background,request.Token);
            }),request.Token);
            if(count>0)DesktopApp.Log($"PLATEAU tiles={count} triangles={triangles}");
        }
        catch(OperationCanceledException){}
        catch(Exception ex){DesktopApp.Log("PLATEAU "+ex.GetType().Name+" "+ex.Message);}
        finally{if(cityRequest==request)cityRequest=null;}
    }
}

internal static partial class CityTiles
{
    private static readonly HttpClient http=new(){Timeout=TimeSpan.FromSeconds(12)};
    private static readonly string cache=Path.Combine(DesktopApp.Root,"Plateau");
    private static readonly Lazy<Dictionary<string,double[]>> wards=new(()=>{
        using var stream=typeof(CityTiles).Assembly.GetManifestResourceStream("Win_JapanMap.Data.wards.json")!;
        return JsonSerializer.Deserialize<Dictionary<string,double[]>>(stream)!;
    });
    private sealed record Tile(string Code,Uri Link,double Distance,double Longitude,double Latitude,string File,bool Cached);
    private static string CachePath(string code,Uri uri)
    {
        if(uri.Scheme!="https" || !(uri.Host=="api.plateauview.mlit.go.jp" || uri.Host.EndsWith(".reearth.io",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("PLATEAU host");
        var name=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(uri.AbsoluteUri)));
        return Path.Combine(cache,code+"-"+name);
    }
    private static async Task<byte[]> Fetch(string code,Uri uri,CancellationToken ct)
    {
        var file=CachePath(code,uri);
        if(File.Exists(file) && DateTime.UtcNow-File.GetLastWriteTimeUtc(file)<TimeSpan.FromDays(14))
            return await File.ReadAllBytesAsync(file,ct);
        var data=await http.GetByteArrayAsync(uri,ct);
        var tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            await File.WriteAllBytesAsync(tmp,data,ct);
            File.Move(tmp,file,true);
        }finally{File.Delete(tmp);}
        return data;
    }
    internal static async Task Load(TerrainView view,TerrainGrid terrain,CancellationToken ct,Func<SceneryMesh,int,Task> publish)
    {
        var config=DesktopApp.Scenery;
        bool maskHaneda=config.EnableBit || (config.HanedaDetailEnableBit && AirportAssets.NearHaneda(view));

        Directory.CreateDirectory(cache);
        double Range(double a,double b,double c,double d)=>Math.Sqrt(
            Math.Pow((Math.Clamp(view.Longitude,a,c)-view.Longitude)*90000,2)+
            Math.Pow((Math.Clamp(view.Latitude,b,d)-view.Latitude)*111000,2));
        var lod=PlateauLodSettings.Load(Path.Combine(DesktopApp.Root,"plateau-lod.json"));
        var candidates=new List<Tile>();
        await LoadLocalAirports(view,terrain,ct,publish,config);
        foreach(var (code,box) in wards.Value.OrderBy(p=>Range(p.Value[0],p.Value[1],p.Value[2],p.Value[3])).Take(32))
        {
            if(Range(box[0],box[1],box[2],box[3])>40000)break;
            bool enabled = code switch
            {
                "13111" => config.OtaEnableBit,
                "13109" => config.ShinagawaEnableBit,
                "12206" => config.KisarazuEnableBit,
                _ => code.StartsWith("14") ? config.KawasakiEnableBit : config.TokyoEnableBit
            };
            if (!enabled) continue;
            try{
                var baseUrl=$"https://api.plateauview.mlit.go.jp/datacatalog/3dtiles/{code}-bldg-";
                Uri? link=null;
                var levels=lod.PlateauLod3EnableBit?new[]{"maxlod3","maxlod2","lod1"}:lod.PlateauLod2EnableBit?new[]{"maxlod2","lod1"}:new[]{"lod1"};
                foreach(var level in levels)
                {
                    try{
                        var responseData=await Fetch(code,new Uri(baseUrl+level+"-latest/tileset.json"),ct);
                        using var probe=JsonDocument.Parse(responseData);
                        if(!probe.RootElement.TryGetProperty("root",out var root))continue;
                        link=new Uri(root.GetProperty("children")[0].GetProperty("content").GetProperty("uri").GetString()!);
                        break;
                    }catch(Exception ex) when(!ct.IsCancellationRequested && ex is HttpRequestException or JsonException){}
                }
                if(link==null)continue;
                using var tiles=JsonDocument.Parse(await Fetch(code,link,ct));
                void Visit(JsonElement node,int depth){
                    var b=node.GetProperty("boundingVolume").GetProperty("region");
                    const double deg=180/Math.PI;
                    double west=b[0].GetDouble(),south=b[1].GetDouble(),east=b[2].GetDouble(),north=b[3].GetDouble();
                    var dist=Range(west*deg,south*deg,east*deg,north*deg);
                    if(dist>42000)return;
                    int start=candidates.Count;
                    Uri? url=null;
                    if(node.TryGetProperty("content",out var content) && content.TryGetProperty("uri",out var uri))
                        url=new Uri(link,uri.GetString()!);
                    bool supported=url!=null && (url.AbsolutePath.EndsWith(".b3dm") || url.AbsolutePath.EndsWith(".glb"));
                    if(node.TryGetProperty("children",out var children) && children.GetArrayLength()>0)
                    {
                        foreach(var child in children.EnumerateArray())Visit(child,depth+(supported?1:0));
                        // On a cold cache a REPLACE parent can cover its entire
                        // subtree with a single request. Never draw both levels.
                        if(!supported || depth<2 || dist<3000 || !node.TryGetProperty("refine",out var refine)
                            || refine.GetString()!="REPLACE")return;
                        for(int i=start;i<candidates.Count;i++)if(candidates[i].Cached)return;
                        candidates.RemoveRange(start,candidates.Count-start);
                    }
                    if(!supported)return;
                    var file=CachePath(code,url!);
                    candidates.Add(new(code,url!,dist,(west+east)*deg/2,(south+north)*deg/2,file,File.Exists(file)));
                }
                Visit(tiles.RootElement.GetProperty("root"),0);
            }catch(Exception ex) when(!ct.IsCancellationRequested){DesktopApp.Log($"PLATEAU {code} {ex.GetType().Name}");}
        }
        // A fixed number of whole leaf tiles left isolated patches across
        // Tokyo. Share the same GPU budget between all districts instead.
        var distinct=candidates.DistinctBy(t=>t.Link).ToArray();
        if(distinct.Length==0)return;
        // Publish a first pass across the skyline early, even on the first
        // visit. Cached tiles must not wait for a distant network request.
        var selected=distinct.GroupBy(t=>(Math.Floor(t.Longitude/.02),Math.Floor(t.Latitude/.016)))
            .SelectMany(cell=>cell.OrderByDescending(t=>t.Cached).ThenBy(t=>t.Distance)
                .Select((tile,index)=>(tile,index)))
            .OrderByDescending(x=>x.tile.Cached)
            .ThenBy(x=>x.tile.Distance<3000 ? -1 : x.index)
            .ThenBy(x=>x.tile.Distance)
            .Select(x=>x.tile).ToArray();
        const long totalBudget=256L*1024*1024;
        const int batchSize=4*1024*1024;
        long budget=totalBudget;
        var batch=new List<SceneryMesh>();
        long bytes=0;
        int group=0;
        var directory=Path.Combine(cache,"skyline-v1");
        Directory.CreateDirectory(directory);
        static double Weight(Tile tile)=>tile.Distance<3000 ? 8 : 1.8/(1+tile.Distance/18000);
        double remaining=selected.Sum(Weight);
        int[] loadedBands=new int[9];
        int cached=0;
        bool doubleHeight=config.DoubleHeightEnableBit, jonan=config.JonanEnableBit;
        bool ota=config.OtaEnableBit, keepDecoded=config.WardCacheEnableBit;
        async Task<SceneryMesh?> Read(Tile tile,int limit)
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                string id=tile.Link.AbsolutePath;
                bool masked=tile.Code=="13111" && maskHaneda;
                int flags=(doubleHeight?1:0)|(masked?2:0)|(masked && jonan?4:0);
                string file=Path.Combine(directory,Path.GetFileName(tile.File));
                long stamp=File.GetLastWriteTimeUtc(tile.File).Ticks;
                bool fresh=tile.Cached && DateTime.UtcNow.Ticks-stamp<TimeSpan.TicksPerDay*14;
                if(limit<=PreviewBytes && fresh)
                {
                    var preview=ReadSkyline(file,stamp,flags,limit);
                    if(preview!=null)
                    {
                        Interlocked.Increment(ref cached);
                        return preview.Select(id,limit);
                    }
                }
                var raw=fresh && id.EndsWith(".b3dm") ? ReadBatchedMesh(tile.File)
                    : await Fetch(tile.Code,tile.Link,ct);
                ct.ThrowIfCancellationRequested();
                var part=DecodeCached(raw,id,doubleHeight,keepDecoded);
                if(part==null)return null;
                if(masked)part=MaskHanedaCity(part,ota,!jonan);
                ct.ThrowIfCancellationRequested();
                if(limit>PreviewBytes && Size(part)<=limit)return part;
                var reduced=Reduce(part,Math.Max(limit,PreviewBytes));
                ct.ThrowIfCancellationRequested();
                if(limit<=PreviewBytes)
                    WriteSkyline(file,File.GetLastWriteTimeUtc(tile.File).Ticks,flags,reduced);
                return reduced.Select(id,limit);
            }
            catch(Exception e) when(!ct.IsCancellationRequested)
            {
                DesktopApp.Log($"PLATEAU {tile.Code} {e.GetType().Name} {e.Message}");
                return null;
            }
        }
        static long Size(SceneryMesh m)=>m.Vertices.Length*16L+m.Indices.Length*4L;
        async Task Send()
        {
            if(batch.Count==0)return;
            var merged=Combine(view,terrain,batch,group++);
            int n=batch.Count;
            batch.Clear();
            budget-=Size(merged)-bytes;
            bytes=0;
            await publish(merged,n);
        }
        DesktopApp.Log($"PLATEAU coverage candidates={distinct.Length} local={selected.Count(t=>t.Cached)} farthest={selected.Max(t=>t.Distance)/1000:F1}km");
        foreach(var chunk in selected.Chunk(config.SceneryStaggerEnableBit?3:6))
        {
            ct.ThrowIfCancellationRequested();
            // Leave space for final texture row alignment. Reallocate unused
            // bytes from small tiles to later ones without growing the budget.
            if(budget<=32768)break;
            double share=(budget-32768)/Math.Max(remaining,0.01);
            var parts=await Task.WhenAll(chunk.Select(t=>Task.Run(()=>Read(t,
                (int)Math.Clamp(share*Weight(t),0,batchSize)),ct)));
            for(int i=0;i<chunk.Length;i++)
            {
                ct.ThrowIfCancellationRequested();
                remaining-=Weight(chunk[i]);
                if(parts[i] is not {} part || part.Indices.Length==0)continue;
                long size=Size(part);
                if(bytes+size>batchSize)await Send();
                if(size+16384>budget)continue;
                budget-=size;
                loadedBands[Math.Min(8,(int)(chunk[i].Distance/5000))]++;
                bytes+=size;
                batch.Add(part);
                if(group==0 && bytes>=1024*1024)await Send();
            }
        }
        await Send();
        DesktopApp.Log($"PLATEAU uploaded bytes={totalBudget-budget} previews={cached} per 5km band: "+string.Join(",",loadedBands));
    }

    private static Dictionary<string,CityPolygon[]> ReadMasks(string name)
    {
        using var stream=typeof(CityTiles).Assembly.GetManifestResourceStream("Win_JapanMap.Data."+name+".json")!;
        return JsonSerializer.Deserialize<Dictionary<string,double[][]>>(stream)!
            .ToDictionary(p=>p.Key,p=>p.Value.Select(points=>new CityPolygon(points)).ToArray());
    }

    // A single terminal can have hundreds of edges. Most nearby buildings
    // are outside its bounds and need no point-in-polygon test.
    private sealed class CityPolygon
    {
        private readonly double[] polygon;
        private readonly double west=double.PositiveInfinity,south=double.PositiveInfinity;
        private readonly double east=double.NegativeInfinity,north=double.NegativeInfinity;

        internal CityPolygon(double[] points)
        {
            polygon=points;
            for(int i=0;i<points.Length;i+=2)
            {
                west=Math.Min(west,points[i]);east=Math.Max(east,points[i]);
                south=Math.Min(south,points[i+1]);north=Math.Max(north,points[i+1]);
            }
        }

        internal bool Contains(double lon,double lat)
        {
            if(lon<west||lon>east||lat<south||lat>north)return false;
            bool inside=false;
            for(int i=0,j=polygon.Length-2;i<polygon.Length;j=i,i+=2)
                if((polygon[i+1]>lat)!=(polygon[j+1]>lat) &&
                   lon<(polygon[j]-polygon[i])*(lat-polygon[i+1])/(polygon[j+1]-polygon[i+1])+polygon[i])
                    inside=!inside;
            return inside;
        }
    }

    // Reuse the old Ota municipal polygons which exclude the dedicated airport scenery.
    private static readonly Lazy<Dictionary<string,CityPolygon[]>> hanedaMask=new(()=>ReadMasks("haneda-city-mask"));

    private static SceneryMesh MaskHanedaCity(SceneryMesh mesh,bool ota,bool includeJonan)
    {
        var polygons=(ota?hanedaMask.Value["ota"]:Array.Empty<CityPolygon>())
            .Concat(includeJonan?hanedaMask.Value["jonan"]:Array.Empty<CityPolygon>()).ToArray();
        double lonScale=111319.49*Math.Cos(mesh.Lat*Math.PI/180);
        var allowed=new Dictionary<int,bool>();
        var indices=new List<uint>(mesh.Indices.Length);
        for(int i=0;i+2<mesh.Indices.Length;i+=3)
        {
            int a=(int)mesh.Indices[i]*2,b=(int)mesh.Indices[i+1]*2,c=(int)mesh.Indices[i+2]*2;
            int id=(int)mesh.Vertices[a+1].Y;
            if(!allowed.TryGetValue(id,out bool keep))
            {
                var center=(mesh.Vertices[a]+mesh.Vertices[b]+mesh.Vertices[c])/3;
                double lon=mesh.Lon+center.X/lonScale,lat=mesh.Lat+center.Y/111319.49;
                foreach(var polygon in polygons)
                    if(polygon.Contains(lon,lat)){keep=true;break;}
                allowed[id]=keep;
            }
            if(keep){indices.Add(mesh.Indices[i]);indices.Add(mesh.Indices[i+1]);indices.Add(mesh.Indices[i+2]);}
        }
        return mesh with {Indices=indices.ToArray(),Groups=[new(-1,0,indices.Count)]};
    }

    // Translate RTC tile origins into one ENU frame per draw, retaining curvature.
    private static SceneryMesh Combine(TerrainView view,TerrainGrid terrain,List<SceneryMesh> batch,int group,bool ownLocal=false)
    {
        // A local airport tile is newly decoded, already aligned and never cached.
        // Only this path can transform the sole mesh in place.
        var local=ownLocal ? batch.Single() : null;
        var vertices=local?.Vertices ?? new Vector4[(batch.Sum(m=>m.Vertices.Length)+1023)/1024*1024];
        var indices=local?.Indices ?? GC.AllocateUninitializedArray<uint>(batch.Sum(m=>m.Indices.Length));
        var center=TileRenderer.Ecef(view.Camera,0);
        var (sl,cl)=Math.SinCos(view.Longitude*Math.PI/180);
        var (sp,cp)=Math.SinCos(view.Latitude*Math.PI/180);
        // All vertices of a building share the same foundation. Use the DEM near
        // its first vertex, rather than the elevation of the camera target.
        const int width=TerrainExtent.Width;
        float centerGround=terrain.Elevation(width/2*(width+1));
        float Ground(float east,float north)=>terrain.NearestElevation(east,north)-centerGround;
        int v=0,j=0;
        // Local buildings are emitted contiguously. PLATEAU may revisit an ID
        // later in the tile, so it also needs a per-tile foundation lookup.
        var foundations=ownLocal ? null : new Dictionary<int,(float Height,float Seed)>();
        foreach(var m in batch){
            var p=TileRenderer.Ecef(new(m.Lon,m.Lat,view.Level),0);
            double x=p.X-center.X,y=p.Y-center.Y,z=p.Z-center.Z,r=cl*x+sl*y;
            var delta=new Vector4((float)(cl*y-sl*x),(float)(cp*z-sp*r),(float)(cp*r+sp*z),0);
            if(!ownLocal)
                foreach(var index in m.Indices)indices[j++]=index+(uint)(v/2);
            foundations?.Clear();
            int previousId=-1;
            (float Height,float Seed) foundation=default;
            uint seed=unchecked((uint)Math.Round(m.Lon*100000)*73856093u + (uint)Math.Round(m.Lat*100000)*19349663u);
            for(int i=0;i<m.Vertices.Length;i+=2){
                var pt=m.Vertices[i]+delta;
                var meta=m.Vertices[i+1];
                if(meta.Y>0){
                    int id=(int)meta.Y;
                    if(id!=previousId && (foundations==null || !foundations.TryGetValue(id,out foundation)))
                    {
                        // Deterministic seed based on the source tile origin and feature ID.
                        uint hash=unchecked(seed+(uint)id*83492791u);
                        hash^=hash>>16; hash*=0x7feb352d; hash^=hash>>15;
                        foundation=(Ground(pt.X,pt.Y),hash%65521+1);
                        if(foundations!=null)foundations[id]=foundation;
                    }
                    previousId=id;
                    meta.Y=foundation.Height;
                    meta.W=foundation.Seed;
                    pt.Z+=foundation.Height-(meta.X<.05f?.6f:0);
                }
                vertices[v++]=pt;
                vertices[v++]=meta;
            }
        }
        return new("city/"+group,view.Longitude,view.Latitude,vertices,indices,[],[new(-1,0,indices.Length)]);
    }
    private static readonly Dictionary<(string Id,bool DoubleHeight),(SceneryMesh Mesh,DateTime Time,long Bytes)> decodedCache=[];
    private static readonly Timer cacheExpiry=new(_=>{
        lock(decodedCache)
            foreach(var expired in decodedCache.Where(x=>(DateTime.UtcNow-x.Value.Time).TotalSeconds>60).Select(x=>x.Key).ToArray())
                decodedCache.Remove(expired);
    },null,TimeSpan.FromSeconds(60),TimeSpan.FromSeconds(15));
    private static SceneryMesh? DecodeCached(byte[] data,string id,bool doubleHeight,bool enabled)
    {
        var key=(id,doubleHeight);
        var now=DateTime.UtcNow;
        lock(decodedCache)
        {
            foreach(var expired in decodedCache.Where(x=>!enabled || (now-x.Value.Time).TotalSeconds>60).Select(x=>x.Key).ToArray())
                decodedCache.Remove(expired);
            if(enabled && decodedCache.TryGetValue(key,out var hit))return hit.Mesh;
        }
        var mesh=Decode(data,id,doubleHeight);
        if(!enabled || mesh==null)return mesh;
        long bytes=mesh.Vertices.Length*16L+mesh.Indices.Length*4L;
        const long limit=24L*1024*1024;
        if(bytes>limit)return mesh;
        lock(decodedCache)
        {
            while(decodedCache.Count>0 && decodedCache.Values.Sum(x=>x.Bytes)+bytes>limit)
                decodedCache.Remove(decodedCache.MinBy(x=>x.Value.Time).Key);
            decodedCache[key]=(mesh,now,bytes);
        }
        return mesh;
    }

    // Most of a municipal B3DM file is a descriptive batch table. Only the
    // embedded GLB is needed for geometry. Skip that table on local reads.
    private static byte[] ReadBatchedMesh(string file)
    {
        using var stream=File.OpenRead(file);
        Span<byte> header=stackalloc byte[28];
        stream.ReadExactly(header);
        if(!header[..4].SequenceEqual("b3dm"u8))throw new InvalidDataException("B3DM header");
        long offset=28;
        for(int i=12;i<28;i+=4)offset+=BitConverter.ToUInt32(header[i..]);
        if(offset+20>stream.Length)throw new InvalidDataException("B3DM table length");
        stream.Position=offset;
        var data=new byte[checked((int)(stream.Length-offset)+28)];
        header[..12].CopyTo(data);
        stream.ReadExactly(data.AsSpan(28));
        return data;
    }

    private static SceneryMesh? Decode(byte[] data,string id,bool doubleHeight)
    {
        if(data.AsSpan().StartsWith("glTF"u8))return DecodeGlb(data,id,doubleHeight);
        if(data.Length<28 || !data.AsSpan().StartsWith("b3dm"u8))throw new InvalidDataException("B3DM header");
        int Int(int o)=>BitConverter.ToInt32(data,o);
        int glb=checked(28+Int(12)+Int(16)+Int(20)+Int(24));
        using var doc=JsonDocument.Parse(data.AsMemory(glb+20,Int(glb+12)));
        var root=doc.RootElement;
        var center=root.GetProperty("extensions").GetProperty("CESIUM_RTC").GetProperty("center");
        double x=center[0].GetDouble(),y=center[1].GetDouble(),z=center[2].GetDouble();
        return DecodeDraco(data,id,doubleHeight,glb,root,x,y,z,"_BATCHID");
    }

    private static SceneryMesh? DecodeDraco(byte[] data,string id,bool doubleHeight,int glb,JsonElement root,
        double x,double y,double z,string featureAttribute)
    {
        double lon=Math.Atan2(y,x),lat=Math.Atan2(z,Math.Sqrt(x*x+y*y)*.99330562);
        var (sl,cl)=Math.SinCos(lon);var (sp,cp)=Math.SinCos(lat);
        var prim=root.GetProperty("meshes")[0].GetProperty("primitives")[0];
        var compressed=prim.GetProperty("extensions").GetProperty("KHR_draco_mesh_compression");
        var buf=root.GetProperty("bufferViews")[compressed.GetProperty("bufferView").GetInt32()];
        int offset=glb+28+BitConverter.ToInt32(data,glb+12)+(buf.TryGetProperty("byteOffset",out var start)?start.GetInt32():0);
        int length=buf.GetProperty("byteLength").GetInt32();
        if(offset<0||length<=0||length>data.Length-offset)return null;
        var handle=GCHandle.Alloc(data,GCHandleType.Pinned);
        Draco.Mesh mesh;
        try{mesh=Draco.Decompress(handle.AddrOfPinnedObject()+offset,(nuint)length);}
        finally{handle.Free();}
        if(mesh.meshPtr==IntPtr.Zero)throw new InvalidDataException("empty mesh");
        try{
            int n=checked((int)mesh.numVertices);
            if(n==0||n>500000)throw new InvalidDataException($"vertices={n}");
            var points=GC.AllocateUninitializedArray<float>(n*3);
            var attr=mesh.GetAttributeByUniqueId(compressed.GetProperty("attributes").GetProperty("POSITION").GetUInt32());
            if(attr.numComponents!=3||attr.dataType!=Draco.DataType.DT_FLOAT32)throw new InvalidDataException($"attr={attr.dataType}");
            var positions=Draco.GetData(mesh,attr);
            try{Marshal.Copy(positions.data,points,0,points.Length);}finally{Draco.Release(positions);}
            var triangles=GC.AllocateUninitializedArray<int>(checked((int)mesh.numFaces*3));
            var faces=mesh.GetIndices();
            try{
                if(faces.dataType is Draco.DataType.DT_UINT32 or Draco.DataType.DT_INT32)Marshal.Copy(faces.data,triangles,0,triangles.Length);
                else if(faces.dataType==Draco.DataType.DT_UINT16){
                    var shorts=GC.AllocateUninitializedArray<short>(triangles.Length);Marshal.Copy(faces.data,shorts,0,shorts.Length);
                    for(int i=0;i<shorts.Length;i++)triangles[i]=(ushort)shorts[i];
                }else throw new InvalidDataException($"indices={faces.dataType} bytes={faces.dataSize} faces={mesh.numFaces}");
            }finally{Draco.Release(faces);}
            var vertices=new Vector4[((n*2+1023)/1024)*1024];

            for(int i=0;i<n;i++){
                double a=points[3*i],b=-points[3*i+2],c=points[3*i+1],r=cl*a+sl*b;
                var v=new Vector4((float)(cl*b-sl*a),(float)(cp*c-sp*r),(float)(cp*r+sp*c),0x95979a);
                vertices[i*2]=v;
            }
            // Positions are already transformed. Reuse their staging memory
            // for per-vertex feature IDs, including zero when none are present.
            var ids=MemoryMarshal.Cast<float,int>(points.AsSpan(0,n));
            int maxId=0;
            if(compressed.GetProperty("attributes").TryGetProperty(featureAttribute,out var key)){
                var batchAttr=mesh.GetAttributeByUniqueId(key.GetUInt32());
                var values=Draco.GetData(mesh,batchAttr);
                try{
                    for(int i=0;i<n;i++){
                        int feature=batchAttr.dataType switch{
                            Draco.DataType.DT_UINT8=>Marshal.ReadByte(values.data,i),
                            Draco.DataType.DT_INT16=>Marshal.ReadInt16(values.data,2*i),
                            Draco.DataType.DT_UINT16=>(ushort)Marshal.ReadInt16(values.data,2*i),
                            Draco.DataType.DT_UINT32 or Draco.DataType.DT_INT32=>Marshal.ReadInt32(values.data,4*i),
                            _=>0};
                        if((uint)feature>500000)throw new InvalidDataException("invalid building id");
                        ids[i]=feature;
                        maxId=Math.Max(maxId,feature);
                    }
                }finally{Draco.Release(values);}
            }
            else ids.Clear();
            // Scale each building from its own base, never from the tile's lowest point.
            var floor=GC.AllocateUninitializedArray<float>(maxId+1);
            Array.Fill(floor,float.MaxValue);
            for(int i=0;i<n;i++)floor[ids[i]]=Math.Min(floor[ids[i]],vertices[2*i].Z);
            for(int i=0;i<n;i++){
                ref var v=ref vertices[2*i];
                float h=v.Z-floor[ids[i]];
                v.Z=doubleHeight?h*2:h;
                v.W=0xbcc0c3;
                vertices[2*i+1]=new(h,ids[i]+1,-1,0);
            }
            return new(id,lon*180/Math.PI,lat*180/Math.PI,vertices,(uint[])(object)triangles,[],[new(-1,0,triangles.Length)]);
        }finally{Draco.Release(mesh);}
    }
}
