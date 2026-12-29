using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Win_JapanMap.Settings;

namespace Win_JapanMap;

internal static class HanedaAirfield
{
    private static string Asset(string file) => Path.Combine(AppContext.BaseDirectory,"JapanMap","scenery","haneda-detail",file);

    private static readonly Func<CancellationToken,PavementLayer> PavementSource = ReadPavement;

    private static readonly object pavementGate = new();
    private static WeakReference<PavementLayer>? uploading;

    internal static PavementLayer LoadPavement(CancellationToken token, PavementLayer? cached = null)
    {
        // A device cache hit needs only metadata. Concurrent preloads can
        // borrow the same immutable decompressed mask until both uploads end.
        if (cached != null) return PavementLayer.Prepare(PavementSource, cached, token);
        lock (pavementGate)
        {
            token.ThrowIfCancellationRequested();
            if (uploading != null && uploading.TryGetTarget(out var current)) return current;
            var layer = PavementLayer.Prepare(PavementSource, null, token);
            uploading = new(layer);
            return layer;
        }
    }

    private static PavementLayer ReadPavement(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var stream = new GZipStream(File.OpenRead(Asset("pavement.bin.gz")),CompressionMode.Decompress);
        using var input = new BinaryReader(stream);
        if (input.ReadUInt32() != 0x31564150) throw new InvalidDataException("PAV1");
        int left=input.ReadInt32(), top=input.ReadInt32(), cols=input.ReadInt32(), rows=input.ReadInt32();
        int bytes=input.ReadInt32();
        if (cols!=400 || rows!=320 || bytes<cols*rows*16 || bytes>32*1024*1024 || bytes%16384!=0)
            throw new InvalidDataException("Haneda pavement grid");
        var mask = new byte[cols*rows*200];
        var lines = new Vector4[bytes/16];
        stream.ReadExactly(mask);
        token.ThrowIfCancellationRequested();
        stream.ReadExactly(MemoryMarshal.AsBytes(lines.AsSpan()));
        if (stream.ReadByte()!=-1) throw new InvalidDataException("Haneda pavement length");
        return new(139.78,35.55,left,top,cols,rows,mask,lines);
    }

    // Interpolate the actual mesh triangles, including the curved earth on a
    // flat DEM. A single building anchor can bury a low sign at the far end.
    internal static float GroundAt(TerrainMesh mesh,Vector2 point,out float elevation)
    {
        int side=mesh.Width;
        int Lower(bool horizontal)
        {
            int lo=0,hi=side-1;
            while (hi-lo>1)
            {
                int m=(lo+hi)/2;
                bool before=horizontal ? mesh.Points[side/2*side+m].X<point.X : mesh.Points[m*side+side/2].Y>point.Y;
                if(before)lo=m; else hi=m;
            }
            return lo;
        }
        int i=Lower(false)*side+Lower(true);
        Vector4 a=mesh.Points[i], b=mesh.Points[i+1], c=mesh.Points[i+side], d=mesh.Points[i+side+1];
        float x=Math.Clamp((point.X-a.X)/(b.X-a.X),0,1);
        float y=Math.Clamp((point.Y-a.Y)/(c.Y-a.Y),0,1);
        var hit=x+y<=1 ? (1-x-y)*a+x*b+y*c : (x+y-1)*d+(1-y)*b+(1-x)*c;
        elevation=hit.W;
        return hit.Z+hit.W;
    }

    internal static SceneryMesh BuildSigns(TerrainMesh mesh, HanedaScenerySettings options, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var transform=mesh.Pavement!.LocalTransform(mesh.View);
        using var stream=File.OpenRead(Asset("signs.png"));
        var frame=BitmapFrame.Create(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);
        var bitmap=new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0);
        var pixels=new byte[bitmap.PixelWidth*bitmap.PixelHeight*4];
        bitmap.CopyPixels(pixels,bitmap.PixelWidth*4,0);
        using var rows=JsonDocument.Parse(File.ReadAllBytes(Asset("signs.json")));
        int count=rows.RootElement.GetArrayLength();
        if (count*64!=bitmap.PixelHeight) throw new InvalidDataException("Haneda sign atlas");
        List<Vector4> vertices=[];
        List<uint> indices=[];
        var hash=new HashCode();
        for(int i=0;i<count;i++)
        {
            token.ThrowIfCancellationRequested();
            var row=rows.RootElement[i];
            var location=new Vector2(row[0].GetSingle(),row[1].GetSingle());
            var xy=new Vector2(transform.X,transform.Y)+Rotate(location);
            var origin=new Vector3(xy,GroundAt(mesh,xy,out var elevation));
            hash.Add(origin);
            hash.Add(elevation);
            Vector2 Rotate(Vector2 v)=>new(v.X*transform.Z-v.Y*transform.W,v.Y*transform.Z+v.X*transform.W);
            float azimuth=row[2].GetSingle()*MathF.PI/180;
            var normal=Rotate(new(MathF.Sin(azimuth),MathF.Cos(azimuth)));
            var tangent=new Vector2(-normal.Y,normal.X);
            float pixelWidth=row[4].GetSingle();
            float height=options.DoubleHeightEnableBit ? 1.45f : .85f;
            float half=height*pixelWidth/128;
            Vector3 Point(float x,float y,float z)=>origin+new Vector3(x*tangent+y*normal,z);

            void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 d,int rgb,bool panel=false)
            {
                uint n=(uint)vertices.Count/2;
                void Add(Vector3 p,float u,float v)
                {
                    vertices.Add(new(p,rgb));
                    // Sign modes in BuildingShader use W for the DEM height.
                    // The shader can then rescale terrain without stretching the sign.
                    vertices.Add(panel ? new(u*pixelWidth/bitmap.PixelWidth,(i+v)/count,options.Lighting?3:5,elevation)
                                       : new(0,0,4,elevation));
                }
                Add(a,.005f,.98f); Add(b,.995f,.98f); Add(c,.995f,.02f); Add(d,.005f,.02f);
                indices.AddRange([n,n+1,n+2,n,n+2,n+3]);
            }
            void Box(float x,float w,float depth,float bottom,float top,int color)
            {
                var a=Point(x-w,depth,bottom); var b=Point(x+w,depth,bottom);
                var c=Point(x+w,-depth,bottom); var d=Point(x-w,-depth,bottom);
                var h=Vector3.UnitZ*(top-bottom);
                Face(a,b,b+h,a+h,color); Face(b,c,c+h,b+h,color);
                Face(c,d,d+h,c+h,color); Face(d,a,a+h,d+h,color);
                Face(a+h,b+h,c+h,d+h,0x858781);
            }
            Box(0,half+.28f,.55f,-.26f,.09f,0x696962);
            int legs=(int)MathF.Ceiling(half);
            for(int j=0;j<=legs;j++) Box((half-.25f)*(2f*j/legs-1),.09f,.09f,.09f,.56f,0x464944);
            Box(0,half+.055f,.18f,.5f,.61f+height,0x282C2A);
            Face(Point(-half,.19f,.55f),Point(half,.19f,.55f),
                 Point(half,.19f,.55f+height),Point(-half,.19f,.55f+height),0xFFFFFF,true);
        }
        var buffer=new Vector4[(vertices.Count+1023)/1024*1024];
        vertices.CopyTo(buffer);
        return new($"haneda-signs#{options.Lighting}#{options.DoubleHeightEnableBit}#{hash.ToHashCode()}",
            mesh.View.Longitude,mesh.View.Latitude,buffer,indices.ToArray(),
            [new(bitmap.PixelWidth,bitmap.PixelHeight,pixels)],[new(0,0,indices.Count)])
            { CastShadow=options.Shadows, SceneLocal=true };
    }
}
