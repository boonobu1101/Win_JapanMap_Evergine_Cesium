using System.IO;
using System.IO.Compression;
using System.Numerics;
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

    private static readonly Lazy<Dictionary<string,double[][]>> airportMasks=new(()=>{
        using var stream=typeof(CityTiles).Assembly.GetManifestResourceStream("Win_JapanMap.Data.airport-model-masks.json")!;
        return JsonSerializer.Deserialize<Dictionary<string,double[][]>>(stream)!;
    });
    private static bool ContainsAirportFootprint(double lon,double lat,double[] polygon)
    {
        bool inside=false;
        for(int i=0,j=polygon.Length-2;i<polygon.Length;j=i,i+=2)
            if((polygon[i+1]>lat)!=(polygon[j+1]>lat) &&
               lon<(polygon[j]-polygon[i])*(lat-polygon[i+1])/(polygon[j+1]-polygon[i+1])+polygon[i])
                inside=!inside;
        return inside;
    }

    private static async Task LoadLocalAirports(TerrainView view,Vector4[] terrain,CancellationToken ct,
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
                await publish(Combine(view,terrain,[mesh],group++),1);
                loadedBuildings+=loaded;
            }
            catch(Exception ex) when(!ct.IsCancellationRequested){DesktopApp.Log($"Local city {tile.file} {ex.Message}");}
        }
        if(loadedBuildings>0)DesktopApp.Log($"Local airport city buildings={loadedBuildings} tiles={group-1000}");
    }

    private static SceneryMesh ReadLocalCity(LocalTile tile,bool doubleHeight,double[][] masks,out int loaded)
    {
        using var file=File.OpenRead(Path.Combine(LocalCityRoot,tile.file));
        using var reader=new BinaryReader(new GZipStream(file,CompressionMode.Decompress));
        if(reader.ReadUInt32()!=0x3143594c)throw new InvalidDataException("Local city header");
        double lon=reader.ReadDouble(),lat=reader.ReadDouble();
        int count=reader.ReadInt32();
        if(count<0||count>100000)throw new InvalidDataException("Local city count");
        loaded=0;
        var vertices=new List<Vector4>();
        var indices=new List<uint>();
        for(int building=0;building<count;building++)
        {
            int n=reader.ReadUInt16(),triangles=reader.ReadUInt16();
            float height=reader.ReadSingle();
            if(n<3||n>512||triangles%3!=0||triangles>3*n)throw new InvalidDataException("Local city polygon");
            var start=(uint)(vertices.Count/2);
            var footprint=new Vector2[n];
            for(int i=0;i<n;i++)footprint[i]=new(reader.ReadSingle(),reader.ReadSingle());
            double lonScale=111319.49*Math.Cos(lat*Math.PI/180);
            double buildingLon=lon+footprint.Average(v=>v.X)/lonScale;
            double buildingLat=lat+footprint.Average(v=>v.Y)/111319.49;
            if(masks.Any(mask=>ContainsAirportFootprint(buildingLon,buildingLat,mask)))
            {
                for(int i=0;i<triangles;i++)reader.ReadUInt16();
                continue;
            }
            loaded++;
            float scaled=height*(doubleHeight?2:1);
            for(int layer=0;layer<2;layer++)
            for(int i=0;i<n;i++)
            {
                float z=layer==0?0:scaled;
                vertices.Add(new(footprint[i],z,layer==0?0xa7a7a7:0xc3c3c3));
                vertices.Add(new(layer==0?0:height,building+1,-1,0));
            }
            for(int i=0;i<triangles;i++)
            {
                uint index=reader.ReadUInt16();
                if(index>=n)throw new InvalidDataException("Local city roof");
                indices.Add(start+(uint)n+index);
            }
            for(uint i=0;i<n;i++)
            {
                uint j=(i+1)%(uint)n;
                indices.AddRange([start+i,start+j,start+(uint)n+i,start+j,start+(uint)n+j,start+(uint)n+i]);
            }
        }
        var buffer=new Vector4[((vertices.Count+1023)/1024)*1024];
        vertices.CopyTo(buffer);
        return new(tile.file,lon,lat,buffer,indices.ToArray(),[],[new(-1,0,indices.Count)]);
    }
}
