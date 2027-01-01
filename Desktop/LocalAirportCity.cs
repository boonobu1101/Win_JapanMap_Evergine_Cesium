using System.Buffers;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;

namespace Win_JapanMap;

internal static partial class CityTiles
{
    private sealed record LocalTile(string file,string airport,double lon,double lat,int buildings);
    private static readonly string LocalCityRoot=Path.Combine(AppContext.BaseDirectory,"JapanMap","local-city");
    private static readonly Lazy<LocalTile[]> localTiles=new(()=> {
        var file=Path.Combine(LocalCityRoot,"catalog.json");
        return File.Exists(file)?JsonSerializer.Deserialize<LocalTile[]>(File.ReadAllText(file))??[]:[];
    });

    private static readonly Lazy<Dictionary<string,CityPolygon[]>> airportMasks=new(()=>ReadMasks("airport-model-masks"));

    private static async Task LoadLocalAirports(TerrainView view,TerrainGrid terrain,CancellationToken ct,
        Func<SceneryMesh,int,Task> publish,Settings.HanedaScenerySettings config)
    {
        double Distance(LocalTile tile)=>Math.Sqrt(Math.Pow((tile.lon+.01-view.Longitude)*90000,2)+Math.Pow((tile.lat+.01-view.Latitude)*111000,2));
        var candidates=localTiles.Value.Where(t=>Distance(t)<42000 &&
            (t.airport=="RJAA"?config.NaritaEnableBit:config.KansaiEnableBit)).OrderBy(Distance);
        int group=1000,loadedBuildings=0;
        long totalBytes=0;
        foreach(var tile in candidates)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var prefix=tile.airport=="RJAA"?"narita-":"kansai-";
                var masks=airportMasks.Value.Where(p=>p.Key.StartsWith(prefix,StringComparison.Ordinal) &&
                    (p.Key.EndsWith("tower",StringComparison.Ordinal)?config.Towers:config.Terminals))
                    .SelectMany(p=>p.Value).ToArray();
                var mesh=ReadLocalCity(tile,config.DoubleHeightEnableBit,masks,out int loaded);
                if(mesh.Indices.Length==0)continue;
                totalBytes+=mesh.Vertices.Length*16L+mesh.Indices.Length*4L;
                if(totalBytes>64L*1024*1024)break;
                await publish(Combine(view,terrain,[mesh],group++,ownLocal:true),1);
                loadedBuildings+=loaded;
            }
            catch(Exception ex) when(!ct.IsCancellationRequested){DesktopApp.Log($"Local city {tile.file} {ex.Message}");}
        }
        if(loadedBuildings>0)DesktopApp.Log($"Local airport city buildings={loadedBuildings} tiles={group-1000}");
    }

    private readonly record struct LocalBuilding(int Id, int Points, int RoofIndices, float Height);

    private static SceneryMesh ReadLocalCity(LocalTile tile,bool doubleHeight,CityPolygon[] masks,out int loaded)
    {
        using var file=File.OpenRead(Path.Combine(LocalCityRoot,tile.file));
        using var reader=new BinaryReader(new BufferedStream(new GZipStream(file,CompressionMode.Decompress),32768));
        if(reader.ReadUInt32()!=0x3143594c)throw new InvalidDataException("Local city header");
        double lon=reader.ReadDouble(),lat=reader.ReadDouble();
        int count=reader.ReadInt32();
        if(count<0||count>100000)throw new InvalidDataException("Local city count");
        loaded=0;
        // Keep only the compact footprints until the exact GPU buffer sizes
        // are known. Reuse the uncommitted space for masked buildings.
        var buildings=GC.AllocateUninitializedArray<LocalBuilding>(count);
        var footprints=new ArrayBufferWriter<Vector2>(Math.Max(1,count*8));
        var roofs=new ArrayBufferWriter<ushort>(Math.Max(1,count*18));
        double lonScale=111319.49*Math.Cos(lat*Math.PI/180);
        for(int building=0;building<count;building++)
        {
            int n=reader.ReadUInt16(),triangles=reader.ReadUInt16();
            float height=reader.ReadSingle();
            if(n<3||n>512||triangles%3!=0||triangles>3*n)throw new InvalidDataException("Local city polygon");
            var points=footprints.GetSpan(n)[..n];
            var roof=roofs.GetSpan(triangles)[..triangles];
            // Local city assets store little-endian XY float pairs and UInt16 indices.
            reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(points));
            reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(roof));
            if(masks.Length!=0)
            {
                // As in Average(float), accumulate in double and round the mean to float.
                double x=0,y=0;
                foreach(var point in points){x+=point.X;y+=point.Y;}
                double buildingLon=lon+(float)(x/n)/lonScale;
                double buildingLat=lat+(float)(y/n)/111319.49;
                bool masked=false;
                foreach(var mask in masks)
                    if(mask.Contains(buildingLon,buildingLat)){masked=true;break;}
                if(masked)continue;
            }
            foreach(var index in roof)if(index>=n)throw new InvalidDataException("Local city roof");
            footprints.Advance(n);
            roofs.Advance(triangles);
            buildings[loaded++]=new(building+1,n,triangles,height);
        }

        var vertices=new Vector4[((footprints.WrittenCount*4+1023)/1024)*1024];
        var indices=GC.AllocateUninitializedArray<uint>(roofs.WrittenCount+6*footprints.WrittenCount);
        int v=0,j=0,roofOffset=0;
        foreach(var building in buildings.AsSpan(0,loaded))
        {
            int n=building.Points;
            var start=(uint)(v/2);
            var points=footprints.WrittenSpan.Slice(v/4,n);
            float scaled=building.Height*(doubleHeight?2:1);
            for(int layer=0;layer<2;layer++)
            foreach(var point in points)
            {
                vertices[v++]=new(point,layer==0?0:scaled,layer==0?0xa7a7a7:0xc3c3c3);
                vertices[v++]=new(layer==0?0:building.Height,building.Id,-1,0);
            }
            foreach(var index in roofs.WrittenSpan.Slice(roofOffset,building.RoofIndices))
                indices[j++]=start+(uint)n+index;
            roofOffset+=building.RoofIndices;
            for(uint i=0;i<n;i++)
            {
                uint a=start+i,b=start+(i+1)%(uint)n;
                indices[j++]=a;indices[j++]=b;indices[j++]=a+(uint)n;
                indices[j++]=b;indices[j++]=b+(uint)n;indices[j++]=a+(uint)n;
            }
        }
        return new(tile.file,lon,lat,vertices,indices,[],[new(-1,0,indices.Length)]);
    }
}
