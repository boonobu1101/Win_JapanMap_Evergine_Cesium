using System.Numerics;
using System.Text.Json;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;

namespace Win_JapanMap;

// Read the single mesh, indexed triangle GLBs bundled with the airport scenery.
internal static class AirportAssets
{
    private static readonly Lazy<Dictionary<string,double[]>> Sites=new(()=>{
        using var stream=typeof(AirportAssets).Assembly.GetManifestResourceStream("Win_JapanMap.Data.sites.json")!;
        return JsonSerializer.Deserialize<Dictionary<string,double[]>>(stream)!;
    });
    internal static SceneryMesh[] For(TerrainView view,CancellationToken token,IReadOnlySet<string>? resident)
    {
        if(view.Level<10)return [];
        var path=Path.Combine(DesktopApp.Root,"haneda-scenery.json");
        var flags=File.Exists(path)?JsonSerializer.Deserialize<Dictionary<string,bool>>(File.ReadAllText(path)):null;
        bool On(string key)=>flags?.GetValueOrDefault(key,true)??true;

        var output=new List<SceneryMesh>();
        foreach(var (file,xy) in Sites.Value)
        {
            token.ThrowIfCancellationRequested();
            string id=file.Split('-')[1].Split('.')[0];
            string setting=id switch{"narita"=>"NaritaEnableBit","kansai"=>"KansaiEnableBit","jonan"=>"JonanEnableBit",
                "sodegaura" or "kimitsu"=>"KisarazuEnableBit","aquabridge" or "umihotaru" or "kazenoto"=>"AquaLineEnableBit",
                _=>char.ToUpperInvariant(id[0])+id[1..]};
            if(file.StartsWith("haneda-",StringComparison.Ordinal) && id is not ("jonan" or "sodegaura" or "kimitsu" or "aquabridge" or "umihotaru" or "kazenoto") && !On("EnableBit"))continue;
            if(!On(setting))continue;
            if(id is "narita" or "kansai"){
                if(file.Contains("bridges")&&!On("Bridges"))continue;
                if(file.Contains("tower")&&!On("Towers"))continue;
                if(file.Contains("-t")&&!file.Contains("tower")&&!On("Terminals"))continue;
            }
            var (e,n)=TerrainExtent.Offset(view,new(xy[0],xy[1],view.Level));
            if(Math.Max(Math.Abs(e),Math.Abs(n))>1500)continue;
            string local=Path.Combine(AppContext.BaseDirectory,"JapanMap",file);
            if(!File.Exists(local))continue;
            float scale=On("DoubleHeightEnableBit")?2:1;
            string key=local+"#"+scale+"#"+On("Lighting");
            // Reuse immutable GPU buffers. Only the terrain-relative anchor changes.
            var part=resident?.Contains(key)==true
                ? new SceneryMesh(key,xy[0],xy[1],[],[],[],[])
                : Read(local,xy,scale,On("Lighting")) with {Id=key};
            output.Add(part with {CastShadow=On("Shadows")});
        }
        return output.ToArray();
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
