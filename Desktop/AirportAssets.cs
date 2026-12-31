using System.Numerics;
using System.Text.Json;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Win_JapanMap.Settings;

namespace Win_JapanMap;

// Read the single mesh, indexed triangle GLBs bundled with the airport scenery.
internal static class AirportAssets
{
    private static readonly Lazy<Dictionary<string,double[]>> Sites=new(()=>{
        using var stream=typeof(AirportAssets).Assembly.GetManifestResourceStream("Win_JapanMap.Data.sites.json")!;
        return JsonSerializer.Deserialize<Dictionary<string,double[]>>(stream)!;
    });
    // The two overlays are independent. Keep their large assets out of other
    // airports and the nationwide overview, including during tour preloading.
    internal static bool NearHaneda(TerrainView view)
    {
        if (view.Level < 10) return false;
        var (east, north) = TerrainExtent.Offset(view, new(139.78, 35.55, view.Level));
        return Math.Max(Math.Abs(east), Math.Abs(north)) <= Math.Min(1500, 30000 / view.Resolution);
    }

    internal static TerrainMesh Attach(TerrainMesh mesh, HanedaScenerySettings options, CancellationToken token,
        IReadOnlySet<string>? resident = null, PavementLayer? cachedPavement = null)
    {
        if (mesh.View.Level < 10) return mesh;
        bool near = NearHaneda(mesh.View);
        bool detail = near && options.HanedaDetailEnableBit;
        var output = new List<SceneryMesh>();
        foreach (var (file,xy) in Sites.Value)
        {
            token.ThrowIfCancellationRequested();
            string id = file.Split('-')[1].Split('.')[0];
            bool enabled = id switch
            {
                "narita" => options.NaritaEnableBit,
                "kansai" => options.KansaiEnableBit,
                "jonan" => options.JonanEnableBit,
                "sodegaura" or "kimitsu" => options.KisarazuEnableBit,
                "aquabridge" or "umihotaru" or "kazenoto" => options.AquaLineEnableBit,
                "terminals" => (options.EnableBit || detail) && options.Terminals,
                "service" => (options.EnableBit || detail) && options.Service,
                "tanks" => (options.EnableBit || detail) && options.Tanks,
                // Detailed scenery supplies its own bridges, towers and central district.
                "bridges" => options.EnableBit && !detail && options.Bridges,
                "towers" => options.EnableBit && !detail && options.Towers,
                "central" => options.EnableBit && !detail && options.Central,
                _ => options.EnableBit
            };
            if (!enabled) continue;
            if (id is "narita" or "kansai")
            {
                if (file.Contains("bridges") && !options.Bridges) continue;
                if (file.Contains("tower") && !options.Towers) continue;
                if (file.Contains("-t") && !file.Contains("tower") && !options.Terminals) continue;
            }
            var (e,n) = TerrainExtent.Offset(mesh.View,new(xy[0],xy[1],mesh.View.Level));
            if (Math.Max(Math.Abs(e),Math.Abs(n)) > 1500) continue;
            string local = Path.Combine(AppContext.BaseDirectory,"JapanMap",file);
            if (!File.Exists(local)) continue;
            float scale = options.DoubleHeightEnableBit ? 2 : 1;
            bool replaceNorth = detail && id == "service" && options.Terminals;
            bool fitService = detail && id == "service" && options.Central;
            bool garden = detail && id == "terminals";
            bool fitRoads = garden && options.Central;
            string key = local+"#"+scale+"#"+options.Lighting+(replaceNorth?"#north-2025":"")
                +(fitService?"#bayshore":"")+(garden?"#garden":"")+(fitRoads?"#forecourts":"");
            SceneryMesh part;
            if (resident?.Contains(key) == true)
                part = new(key,xy[0],xy[1],[],[],[],[]);
            else
            {
                part = Read(local,xy,scale,options.Lighting) with { Id=key };
                if (replaceNorth) part = HanedaTerminalDetail.RemoveFormerSatellite(part);
                if (fitService) HanedaTerminalDetail.AlignServiceBuildings(part);
                if (garden) part = HanedaTerminalDetail.FitGardenParking(part);
                if (fitRoads) part = HanedaTerminalDetail.FitTerminalForecourts(part,scale);
            }
            output.Add(part with { CastShadow=options.Shadows });
        }
        if (detail) output.AddRange(HanedaTerminalDetail.Build(options,token,resident));
        if (near && options.HanedaPavementEnableBit)
        {
            // Only airport buildings participate. Exclude the city and ground signs.
            for (int i=0;i<output.Count;i++)
                output[i]=output[i] with { ReflectInPuddles=true };
            mesh = mesh with { Pavement=HanedaAirfield.LoadPavement(token,cachedPavement) };
            output.Add(HanedaAirfield.BuildSigns(mesh,options,token));
        }
        return mesh with { Scenery=output.ToArray() };
    }

    private static SceneryMesh Read(string path,double[] origin,float heightScale,bool OnLights)
    {
        var bytes=File.ReadAllBytes(path);
        int size=BitConverter.ToInt32(bytes,12);
        using var doc=JsonDocument.Parse(bytes.AsMemory(20,size));
        var root=doc.RootElement;
        int bin=28+size;
        int Number(JsonElement node,string prop)=>node.TryGetProperty(prop,out var n)?n.GetInt32():0;
        int Offset(int accessor){
            var a=root.GetProperty("accessors")[accessor];
            return bin+Number(root.GetProperty("bufferViews")[Number(a,"bufferView")],"byteOffset")+Number(a,"byteOffset");
        }
        int Count(int accessor)=>Number(root.GetProperty("accessors")[accessor],"count");
        float F(int p)=>BitConverter.ToSingle(bytes,p);
        var images=new List<SceneryImage>();
        foreach(var image in root.GetProperty("images").EnumerateArray()){
            var view=root.GetProperty("bufferViews")[Number(image,"bufferView")];
            using var stream=new MemoryStream(bytes,bin+Number(view,"byteOffset"),Number(view,"byteLength"),false);
            var frame=BitmapFrame.Create(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);
            var converted=new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0);
            var rgba=new byte[frame.PixelWidth*frame.PixelHeight*4];
            converted.CopyPixels(rgba,frame.PixelWidth*4,0);
            images.Add(new(frame.PixelWidth,frame.PixelHeight,rgba));
        }
        var primitives=root.GetProperty("meshes")[0].GetProperty("primitives").EnumerateArray().ToArray();
        int count=primitives.Sum(p=>Count(Number(p.GetProperty("attributes"),"POSITION")));
        var vertices=new Vector4[((count*2+1023)/1024)*1024];
        var indices=new uint[primitives.Sum(p=>Count(Number(p,"indices")))];
        var groups=new List<SceneryGroup>();
        int vertex=0,index=0;
        foreach(var p in primitives.OrderBy(p=>Number(p,"material"))){
            var attr=p.GetProperty("attributes");
            int pos=Number(attr,"POSITION"),normal=Offset(Number(attr,"NORMAL"));
            var material=root.GetProperty("materials")[Number(p,"material")];
            var pbr=material.GetProperty("pbrMetallicRoughness");
            var col=pbr.GetProperty("baseColorFactor");
            int emission=0;
            if(OnLights && material.TryGetProperty("emissiveFactor",out var light)){
                int Channel(int i)=>(int)(255*Math.Clamp(light[i].GetSingle(),0,1));
                emission=Channel(0)*65536+Channel(1)*256+Channel(2);
            }
            int tex=-1,uv=0;
            if(attr.TryGetProperty("TEXCOORD_0",out var t)&&pbr.TryGetProperty("baseColorTexture",out var texInfo)){
                tex=Number(root.GetProperty("textures")[Number(texInfo,"index")],"source");
                uv=Offset(t.GetInt32());
            }
            int first=index,ia=Number(p,"indices"),start=Offset(ia);
            for(int j=0;j<Count(ia);j++)indices[index++]=(uint)vertex+BitConverter.ToUInt32(bytes,start+j*4);
            groups.Add(new(tex,first,index-first));
            int xyz=Offset(pos);
            for(int j=0;j<Count(pos);j++,vertex++,xyz+=12,normal+=12,uv+=8){
                float shade=.58f+.42f*Math.Clamp(F(normal+4)*.8f-F(normal)*.36f+F(normal+8)*.45f,0,1);
                int Channel(int c)=>(int)(255*shade*MathF.Sqrt(Math.Clamp(col[c].GetSingle(),0,1)));
                int rgb=Channel(0)*65536+Channel(1)*256+Channel(2);
                vertices[2*vertex]=new(F(xyz),-F(xyz+8),F(xyz+4)*heightScale,rgb);
                vertices[2*vertex+1]=new(tex<0?0:F(uv),tex<0?0:F(uv+4),tex<0?0:1,emission);
            }
        }
        return new(path,origin[0],origin[1],vertices,indices,images.ToArray(),groups.ToArray());
    }
}
