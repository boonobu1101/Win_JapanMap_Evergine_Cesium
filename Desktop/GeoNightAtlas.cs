#if GEO_PREVIEW
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using System.IO;
using System.Numerics;

namespace Win_JapanMap;

// NL01 (JapanMap/night-lights.bin). Group by the original zoom-8 tile for repeated camera moves.
internal static class GeoNightAtlas
{
    private readonly record struct Lamp(float X, float Y, float Lon, float Lat, short Terrain, short Height, byte Kind, byte Energy, ushort Phase);
    private static readonly Lazy<Dictionary<(int,int),List<Lamp>>> Cells = new(Read);
    private static readonly Lazy<RegionalLightMap> Regional = new(BuildRegional);
    internal static RegionalLightMap RegionalLights => Regional.Value;

    // NL01 kind 0 is a raster sampled at cell centres, not individual street lamps.
    // Keep its native 9/256 degree spacing independent of the terrain's stretched margins.
    private static RegionalLightMap BuildRegional()
    {
        const int side = 1024;
        const float west = 117, south = 18, span = side * (9f / 256);
        var energy = new byte[side * side];
        foreach (var cell in Cells.Value.Values)
        foreach (var lamp in cell)
        {
            if (lamp.Kind != 0) continue;
            int x = (int)((lamp.Lon - west) * side / span);
            int y = (int)((lamp.Lat - south) * side / span);
            if (x <= 0 || x >= side - 1 || y <= 0 || y >= side - 1) continue;
            energy[y * side + x] = lamp.Energy;
        }
        // A small, energy-preserving tent reduces the square footprint of isolated samples.
        int Row(int p) => energy[p - 1] + 2 * energy[p] + energy[p + 1];
        var filtered = new byte[energy.Length];
        for (int y = 1; y < side - 1; y++)
        for (int i = y * side + 1; i < (y + 1) * side - 1; i++)
        {
            filtered[i] = (byte)((Row(i - side) + 2 * Row(i) + Row(i + side) + 8) / 16);
        }
        return new(filtered, side, side, new(1 / span, 1 / span, -west / span, -south / span));
    }
    private static readonly uint[] Colours = [0xd9ad68,0xcdb67c,0xddd8ce,0xd2bb85,0xddd8ce,0x6eaec8,
        0xed718f,0xfff8ee,0x69ff9d,0xff5347,0x245bff,0x38ef93,0xffdf9c,0xfff9ef,
        0x6eaec8,0xed718f,0xcdb67c,0xf0d5a3,0xfff8ee,0xfff8ee];

    private static Dictionary<(int,int),List<Lamp>> Read()
    {
        var result = new Dictionary<(int,int),List<Lamp>>();
        foreach(string name in new[]{"night-lights.bin","haneda-facades.bin"})
        {
        using var input = new BinaryReader(File.OpenRead(Path.Combine(AppContext.BaseDirectory,"JapanMap",name)));
        if(name=="night-lights.bin")
        if (input.ReadUInt32() != 0x31304c4e || (input.BaseStream.Length - 4) % 16 != 0)
            throw new InvalidDataException("NL01");
        while (input.BaseStream.Position < input.BaseStream.Length)
        {
            double lon = input.ReadSingle(), lat = input.ReadSingle();
            short terrain=input.ReadInt16(),height=input.ReadInt16();
            byte kind = input.ReadByte(), energy = input.ReadByte();
            ushort phase=input.ReadUInt16();
            if (kind >= 23) continue;
            float x = (float)((lon + 180)/360 * 256);
            float y = (float)((1-Math.Asinh(Math.Tan(lat*Math.PI/180))/Math.PI)*128);
            var cell = ((int)x,(int)y);
            if (!result.TryGetValue(cell,out var list)) result[cell] = list = [];
            list.Add(new(x,y,(float)lon,(float)lat,terrain,height,kind,energy,phase));
        }
        }
        return result;
    }

    // Keep original positions, including colocated directional lights. Pack a single
    // immutable texel per instance in the same local tangent frame as the terrain.
    internal static Vector4[] Lamps(TerrainView view,CancellationToken ct,out float[] terrainHeights)
    {
        terrainHeights=[];
        if(view.Level<9)return [];
        var bases=new List<float>(65536);
        var (left,top)=view.Origin();
        int extent=TerrainExtent.Sample(TerrainExtent.Width-1,view.Level)-384;
        int factor=1<<view.Level;
        var (sp,cp)=Math.SinCos(view.Latitude*Math.PI/180);
        const double ecc=.00669437999014;
        double radius=6378137/Math.Sqrt(1-ecc*sp*sp);
        var result=new List<Vector4>(65536);
        foreach(var ((x,y),items) in Cells.Value)
        {
            ct.ThrowIfCancellationRequested();
            if((x+1)*factor<left+384-extent || x*factor>left+384+extent ||
               (y+1)*factor<top+384-extent || y*factor>top+384+extent)continue;
            foreach(var lamp in items)
            {
                int k=lamp.Kind;
                if(k==0 || (view.Level<10 && k is not (>=14 and <=17)))continue;
                double dx=lamp.X*factor-left-384,dy=lamp.Y*factor-top-384;
                if(Math.Max(Math.Abs(dx),Math.Abs(dy))>extent)continue;
                double meters=Math.Sqrt(dx*dx+dy*dy)*view.Resolution;
                if(meters>(k>=20?48000:k is >=14 and <=17?200000:95000))continue;
                var (s,c)=Math.SinCos(lamp.Lat*Math.PI/180);
                var (sl,cl)=Math.SinCos((lamp.Lon-view.Longitude)*Math.PI/180);
                double r=6378137/Math.Sqrt(1-ecc*s*s);
                double a=r*c*cl-radius*cp,b=(r*s-radius*sp)*(1-ecc);
                double z=cp*a+sp*b+(k>=20?lamp.Height*.01:lamp.Height+lamp.Terrain)+.7;
                uint packed=(uint)(k | lamp.Energy<<8 | lamp.Phase<<16);
                bases.Add(lamp.Terrain);
                result.Add(new((float)(r*c*sl),(float)(cp*b-sp*a),(float)z,BitConverter.UInt32BitsToSingle(packed)));
            }
        }
        terrainHeights=bases.ToArray();
        return result.ToArray();
    }

    internal static byte[]? Build(TerrainView view, CancellationToken token)
    {
        // At z8 the local layer contains roads and buildings. At z9 and
        // above these are rendered as individual lamps by Lamps().
        bool local = view.Level == 8;
        if (!local && view.Level < 10) return null;
        const int width = TerrainExtent.Width, size = TerrainView.Size;
        var rgba = new byte[width*width*4];
        var (left,top) = view.Origin();
        int factor = 1 << view.Level;
        foreach (var (cell,lamps) in Cells.Value)
        {
            token.ThrowIfCancellationRequested();
            if ((cell.Item1+1)*factor < left || cell.Item1*factor >= left+size ||
                (cell.Item2+1)*factor < top || cell.Item2*factor >= top+size) continue;
            foreach (var lamp in lamps)
            {
                int k = lamp.Kind;
                if (local ? k is < 14 or > 17 : k != 0) continue;
                int x = (int)(lamp.X*factor)-left, y = (int)(lamp.Y*factor)-top;
                if ((uint)x >= size || (uint)y >= size) continue;
                int pos = ((y+TerrainExtent.Margin)*width+x+TerrainExtent.Margin)*4;
                uint color = Colours[k];
                float amount = lamp.Energy / 255f * (local ? .52f : 1);
                for (int c = 0;c < 3;c++)
                {
                    int value = (int)(((color >> (16-8*c)) & 255)*amount);
                    rgba[pos+c] = (byte)Math.Min(255, Math.Max(value,rgba[pos+c]) + Math.Min(value,rgba[pos+c])/5);
                }
            }
        }
        return rgba;
    }
}
#endif
