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
    private async void LoadCity(TerrainView target,int version,Vector4[] terrain)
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
    private sealed record Tile(string Code,Uri Link,double Distance,double Longitude,double Latitude);
    private static async Task<byte[]> Fetch(string code,Uri uri,CancellationToken ct)
    {
        if(uri.Scheme!="https" || !(uri.Host=="api.plateauview.mlit.go.jp" || uri.Host.EndsWith(".reearth.io",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("PLATEAU host");
        var name=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(uri.AbsoluteUri)));
        var file=Path.Combine(cache,code+"-"+name);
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
    internal static async Task Load(TerrainView view,Vector4[] terrain,CancellationToken ct,Func<SceneryMesh,int,Task> publish)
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
                byte[]? catalogData=null;
                var levels=lod.PlateauLod3EnableBit?new[]{"maxlod3","maxlod2","lod1"}:lod.PlateauLod2EnableBit?new[]{"maxlod2","lod1"}:new[]{"lod1"};
                foreach(var level in levels)
                {
                    try{
                        var responseData=await Fetch(code,new Uri(baseUrl+level+"-latest/tileset.json"),ct);
                        using var probe=JsonDocument.Parse(responseData);
                        if(!probe.RootElement.TryGetProperty("root",out _))continue;
                        catalogData=responseData;break;
                    }catch(Exception ex) when(!ct.IsCancellationRequested && ex is HttpRequestException or JsonException){}
                }
                if(catalogData==null)continue;
                using var catalog=JsonDocument.Parse(catalogData);
                var link=new Uri(catalog.RootElement.GetProperty("root").GetProperty("children")[0].GetProperty("content").GetProperty("uri").GetString()!);
                using var tiles=JsonDocument.Parse(await Fetch(code,link,ct));
                void Visit(JsonElement node){
                    var b=node.GetProperty("boundingVolume").GetProperty("region");
                    const double deg=180/Math.PI;
                    var dist=Range(b[0].GetDouble()*deg,b[1].GetDouble()*deg,b[2].GetDouble()*deg,b[3].GetDouble()*deg);
                    if(dist>42000)return;
                    if(node.TryGetProperty("children",out var children)&&children.GetArrayLength()>0){
                        foreach(var child in children.EnumerateArray())Visit(child);
                    }else if(node.TryGetProperty("content",out var content)){
                        var url=new Uri(link,content.GetProperty("uri").GetString()!);
                        if(url.AbsolutePath.EndsWith(".b3dm"))candidates.Add(new(code,url,dist,(b[0].GetDouble()+b[2].GetDouble())*deg/2,(b[1].GetDouble()+b[3].GetDouble())*deg/2));
                    }
                }
                Visit(tiles.RootElement.GetProperty("root"));
            }catch(Exception ex) when(!ct.IsCancellationRequested){DesktopApp.Log($"PLATEAU {code} {ex.GetType().Name}");}
        }
        // Bound staging memory and HTTP concurrency independently from the GPU budget.
        long budget=256L*1024*1024;
        var batch=new List<SceneryMesh>();
        long bytes=0;
        int group=0;
        async Task<byte[]?> Read(Tile tile){
            try{return await Fetch(tile.Code,tile.Link,ct);}
            catch(Exception e) when(!ct.IsCancellationRequested){
                DesktopApp.Log($"PLATEAU {tile.Code} {e.GetType().Name}");
                return null;
            }
        }
        async Task Send(){
            if(batch.Count==0)return;
            var merged=Combine(view,terrain,batch,group++);
            int n=batch.Count;
            batch.Clear();
            bytes=0;
            await publish(merged,n);
        }
        // Reserve coverage for every distance band and direction before filling in dense areas.
        var distinct=candidates.DistinctBy(t=>t.Link).ToArray();
        var bands=distinct.GroupBy(t=>(int)(t.Distance/5000)).OrderBy(g=>g.Key)
            .Select(g=>new Queue<Tile>(g.GroupBy(t=>((int)Math.Floor(t.Longitude/.025),(int)Math.Floor(t.Latitude/.025)))
                .SelectMany(cell=>cell.OrderBy(t=>t.Distance).Select((tile,index)=>(tile,index)))
                .OrderBy(x=>x.index).ThenBy(x=>x.tile.Distance).Select(x=>x.tile))).ToArray();
        var selected=new List<Tile>();
        while(selected.Count<960 && bands.Any(q=>q.Count>0))
        {
            foreach(var band in bands)
            {
                if(band.Count>0 && selected.Count<960)selected.Add(band.Dequeue());
            }
        }
        DesktopApp.Log($"PLATEAU coverage candidates={distinct.Length} selected={selected.Count} farthest={selected.Select(t=>t.Distance).DefaultIfEmpty().Max()/1000:F1}km");
        int[] loadedBands=new int[9];
        foreach(var chunk in selected.Chunk(config.SceneryStaggerEnableBit?3:6)){
            ct.ThrowIfCancellationRequested();
            var data=await Task.WhenAll(chunk.Select(Read));
            for(int i=0;i<chunk.Length;i++){
                ct.ThrowIfCancellationRequested();
                if(data[i] is not {} raw)continue;
                SceneryMesh? part;
                try{part=DecodeCached(raw,chunk[i].Link.AbsolutePath,config.DoubleHeightEnableBit,config.WardCacheEnableBit);}
                catch(Exception ex) when(!ct.IsCancellationRequested){DesktopApp.Log("PLATEAU decode "+ex.Message);continue;}
                if(part==null)continue;
                if(chunk[i].Code=="13111" && maskHaneda)
                {
                    part=MaskHanedaCity(part,config.OtaEnableBit,!config.JonanEnableBit);
                    if(part.Indices.Length==0)continue;
                }
                long size=part.Vertices.Length*16L+part.Indices.Length*4L;
                if(size>budget)continue;
                if(bytes+size>6*1024*1024)await Send();
                budget-=size;
                loadedBands[Math.Min(8,(int)(chunk[i].Distance/5000))]++;
                bytes+=size;
                batch.Add(part);
                if(batch.Count>=(config.SceneryStaggerEnableBit?12:24))await Send();
            }
        }
        await Send();
        DesktopApp.Log("PLATEAU uploaded per 5km band: "+string.Join(",",loadedBands));
    }

    // Reuse the old Ota municipal polygons which exclude the dedicated airport scenery.
    private static readonly Lazy<Dictionary<string,double[][]>> hanedaMask=new(()=>{
        using var stream=typeof(CityTiles).Assembly.GetManifestResourceStream("Win_JapanMap.Data.haneda-city-mask.json")!;
        return JsonSerializer.Deserialize<Dictionary<string,double[][]>>(stream)!;
    });

    private static SceneryMesh MaskHanedaCity(SceneryMesh mesh,bool ota,bool includeJonan)
    {
        var polygons=(ota?hanedaMask.Value["ota"]:Array.Empty<double[]>())
            .Concat(includeJonan?hanedaMask.Value["jonan"]:Array.Empty<double[]>()).ToArray();
        bool Inside(double lon,double lat,double[] p)
        {
            bool inside=false;
            for(int i=0,j=p.Length-2;i<p.Length;j=i,i+=2)
                if((p[i+1]>lat)!=(p[j+1]>lat) && lon<(p[j]-p[i])*(lat-p[i+1])/(p[j+1]-p[i+1])+p[i])
                    inside=!inside;
            return inside;
        }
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
                allowed[id]=keep=polygons.Any(p=>Inside(lon,lat,p));
            }
            if(keep){indices.Add(mesh.Indices[i]);indices.Add(mesh.Indices[i+1]);indices.Add(mesh.Indices[i+2]);}
        }
        return mesh with {Indices=indices.ToArray(),Groups=[new(-1,0,indices.Count)]};
    }

    // Translate RTC tile origins into one ENU frame per draw, retaining curvature.
    private static SceneryMesh Combine(TerrainView view,Vector4[] terrain,List<SceneryMesh> batch,int group)
    {
        var vertices=new Vector4[batch.Sum(m=>m.Vertices.Length)];
        var indices=new uint[batch.Sum(m=>m.Indices.Length)];
        var center=TileRenderer.Ecef(view.Camera,0);
        var (sl,cl)=Math.SinCos(view.Longitude*Math.PI/180);
        var (sp,cp)=Math.SinCos(view.Latitude*Math.PI/180);
        // All vertices of a building share the same foundation. Use the DEM near
        // its first vertex, rather than the elevation of the camera target.
        const int width=TerrainExtent.Width;
        float Ground(float east,float north){
            int Closest(float target,bool eastAxis){
                int lo=0,hi=width-1;
                float Sample(int a)=>eastAxis?terrain[width/2*width+a].X:-terrain[a*width+width/2].Y;
                while(hi-lo>1){
                    int mid=(lo+hi)/2;
                    if(Sample(mid)<target)lo=mid;else hi=mid;
                }
                return target-Sample(lo)<Sample(hi)-target?lo:hi;
            }
            return terrain[Closest(-north,false)*width+Closest(east,true)].W-terrain[width/2*(width+1)].W;
        }
        int v=0,j=0;
        foreach(var m in batch){
            var p=TileRenderer.Ecef(new(m.Lon,m.Lat,view.Level),0);
            double x=p.X-center.X,y=p.Y-center.Y,z=p.Z-center.Z,r=cl*x+sl*y;
            var delta=new Vector4((float)(cl*y-sl*x),(float)(cp*z-sp*r),(float)(cp*r+sp*z),0);
            foreach(var index in m.Indices)indices[j++]=index+(uint)(v/2);
            var foundations=new Dictionary<int,(float Height,float Seed)>();
            for(int i=0;i<m.Vertices.Length;i+=2){
                var pt=m.Vertices[i]+delta;
                var meta=m.Vertices[i+1];
                if(meta.Y>0){
                    int id=(int)meta.Y;
                    if(!foundations.TryGetValue(id,out var foundation))
                    {
                        // Deterministic seed based on the source tile origin and feature ID.
                        uint hash=unchecked((uint)Math.Round(m.Lon*100000)*73856093u + (uint)Math.Round(m.Lat*100000)*19349663u + (uint)id*83492791u);
                        hash^=hash>>16; hash*=0x7feb352d; hash^=hash>>15;
                        foundations[id]=foundation=(Ground(pt.X,pt.Y),hash%65521+1);
                    }
                    meta.Y=foundation.Height;
                    meta.W=foundation.Seed;
                    pt.Z+=foundation.Height-(meta.X<.05f?.6f:0);
                }
                vertices[v++]=pt;
                vertices[v++]=meta;
            }
        }
        return new("city/"+group,view.Longitude,view.Latitude,vertices,indices,[],[new(-1,0,j)]);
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

    private static SceneryMesh? Decode(byte[] data,string id,bool doubleHeight)
    {
        int Int(int o)=>BitConverter.ToInt32(data,o);
        int glb=checked(28+Int(12)+Int(16)+Int(20)+Int(24));
        using var doc=JsonDocument.Parse(data.AsMemory(glb+20,Int(glb+12)));
        var root=doc.RootElement;
        var center=root.GetProperty("extensions").GetProperty("CESIUM_RTC").GetProperty("center");
        double x=center[0].GetDouble(),y=center[1].GetDouble(),z=center[2].GetDouble();
        double lon=Math.Atan2(y,x),lat=Math.Atan2(z,Math.Sqrt(x*x+y*y)*.99330562);
        var (sl,cl)=Math.SinCos(lon);var (sp,cp)=Math.SinCos(lat);
        var prim=root.GetProperty("meshes")[0].GetProperty("primitives")[0];
        var compressed=prim.GetProperty("extensions").GetProperty("KHR_draco_mesh_compression");
        var buf=root.GetProperty("bufferViews")[compressed.GetProperty("bufferView").GetInt32()];
        int offset=glb+28+Int(glb+12)+(buf.TryGetProperty("byteOffset",out var start)?start.GetInt32():0);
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
            var points=new float[n*3];
            var attr=mesh.GetAttributeByUniqueId(compressed.GetProperty("attributes").GetProperty("POSITION").GetUInt32());
            if(attr.numComponents!=3||attr.dataType!=Draco.DataType.DT_FLOAT32)throw new InvalidDataException($"attr={attr.dataType}");
            var positions=Draco.GetData(mesh,attr);
            try{Marshal.Copy(positions.data,points,0,points.Length);}finally{Draco.Release(positions);}
            var triangles=new int[checked((int)mesh.numFaces*3)];
            var faces=mesh.GetIndices();
            try{
                if(faces.dataType is Draco.DataType.DT_UINT32 or Draco.DataType.DT_INT32)Marshal.Copy(faces.data,triangles,0,triangles.Length);
                else if(faces.dataType==Draco.DataType.DT_UINT16){
                    var shorts=new short[triangles.Length];Marshal.Copy(faces.data,shorts,0,shorts.Length);
                    for(int i=0;i<shorts.Length;i++)triangles[i]=(ushort)shorts[i];
                }else throw new InvalidDataException($"indices={faces.dataType} bytes={faces.dataSize} faces={mesh.numFaces}");
            }finally{Draco.Release(faces);}
            var vertices=new Vector4[((n*2+1023)/1024)*1024];

            for(int i=0;i<n;i++){
                double a=points[3*i],b=-points[3*i+2],c=points[3*i+1],r=cl*a+sl*b;
                var v=new Vector4((float)(cl*b-sl*a),(float)(cp*c-sp*r),(float)(cp*r+sp*c),0x95979a);
                vertices[i*2]=v;
            }
            // Scale each building from its own base, never from the tile's lowest point.
            var ids=new int[n];
            if(compressed.GetProperty("attributes").TryGetProperty("_BATCHID",out var key)){
                var batchAttr=mesh.GetAttributeByUniqueId(key.GetUInt32());
                var values=Draco.GetData(mesh,batchAttr);
                try{
                    for(int i=0;i<n;i++)ids[i]=batchAttr.dataType switch{
                        Draco.DataType.DT_UINT8=>Marshal.ReadByte(values.data,i),
                        Draco.DataType.DT_UINT16=>(ushort)Marshal.ReadInt16(values.data,2*i),
                        Draco.DataType.DT_UINT32 or Draco.DataType.DT_INT32=>Marshal.ReadInt32(values.data,4*i),
                        _=>0};
                }finally{Draco.Release(values);}
            }
            if(ids.Min()<0 || ids.Max()>500000)throw new InvalidDataException("invalid building id");
            var floor=new float[ids.Max()+1];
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
