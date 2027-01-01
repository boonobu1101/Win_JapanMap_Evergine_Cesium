#if GEO_PREVIEW
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Win_JapanMap;

// NL01 (JapanMap/night-lights.bin). Group by the original zoom-8 tile for repeated camera moves.
internal static class GeoNightAtlas
{
    private readonly record struct Lamp(float X, float Y, float Lon, float Lat, short Terrain, short Height, byte Kind, byte Energy, ushort Phase);

    // The two bundled Windows assets share a little-endian, 16-byte record.
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly struct RawLamp
    {
        internal readonly float Lon, Lat;
        internal readonly short Terrain, Height;
        internal readonly byte Kind, Energy;
        internal readonly ushort Phase;
    }

    private sealed class Cell
    {
        internal int LampCount, RasterCount;
        internal Lamp[] Lamps = [];
        internal Lamp[] Raster = [];
    }

    private static readonly Lazy<Dictionary<(int,int),Cell>> Cells = new(Read);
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
        foreach (var lamp in cell.Raster)
        {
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

    private static Dictionary<(int,int),Cell> Read()
    {
        const int recordSize = 16;
        string root = Path.Combine(AppContext.BaseDirectory,"JapanMap");
        using var night = File.OpenRead(Path.Combine(root,"night-lights.bin"));
        using var facades = File.OpenRead(Path.Combine(root,"haneda-facades.bin"));
        Span<byte> header = stackalloc byte[4];
        night.ReadExactly(header);
        if (!header.SequenceEqual("NL01"u8) || (night.Length - 4) % recordSize != 0 || facades.Length % recordSize != 0)
            throw new InvalidDataException("NL01");

        // Count per cell and keep only XY between passes. Reading the files in
        // blocks avoids retaining spare List capacity or a second full atlas.
        var cells = new Dictionary<(int,int),Cell>();
        var buffer = new RawLamp[4096];
        int size = checked((int)((night.Length - 4 + facades.Length) / recordSize));
        var pixels = GC.AllocateUninitializedArray<Vector2>(size);
        int index = 0;
        Scan(night, fill:false);
        Scan(facades, fill:false);
        foreach (var cell in cells.Values)
        {
            cell.Lamps = GC.AllocateUninitializedArray<Lamp>(cell.LampCount);
            cell.Raster = GC.AllocateUninitializedArray<Lamp>(cell.RasterCount);
            cell.LampCount = cell.RasterCount = 0;
        }
        index = 0;
        night.Position = 4;
        facades.Position = 0;
        Scan(night, fill:true);
        Scan(facades, fill:true);
        return cells;

        void Scan(Stream input, bool fill)
        {
            long remaining = (input.Length - input.Position) / recordSize;
            while (remaining > 0)
            {
                var chunk = buffer.AsSpan(0, (int)Math.Min(buffer.Length, remaining));
                input.ReadExactly(MemoryMarshal.AsBytes(chunk));
                remaining -= chunk.Length;
                foreach (var r in chunk)
                {
                    if (r.Kind >= 23) continue;
                    if (!fill)
                    {
                        double lon = r.Lon, lat = r.Lat;
                        float x = (float)((lon + 180)/360 * 256);
                        float y = (float)((1-Math.Asinh(Math.Tan(lat*Math.PI/180))/Math.PI)*128);
                        var key = ((int)x,(int)y);
                        if (!cells.TryGetValue(key,out var group)) cells[key] = group = new();
                        if (r.Kind == 0) group.RasterCount++; else group.LampCount++;
                        pixels[index++] = new(x,y);
                        continue;
                    }
                    var p = pixels[index++];
                    var cell = cells[((int)p.X,(int)p.Y)];
                    var lamp = new Lamp(p.X,p.Y,r.Lon,r.Lat,r.Terrain,r.Height,r.Kind,r.Energy,r.Phase);
                    if (r.Kind == 0) cell.Raster[cell.RasterCount++] = lamp;
                    else cell.Lamps[cell.LampCount++] = lamp;
                }
            }
        }
    }

    // Keep original positions, including colocated directional lights. Pack a single
    // immutable texel per instance in the same local tangent frame as the terrain.
    internal static Vector4[] Lamps(TerrainView view,CancellationToken ct,out float[] terrainHeights)
    {
        terrainHeights=[];
        if(view.Level<9)return [];
        var (left,top)=view.Origin();
        int extent=TerrainExtent.Sample(TerrainExtent.Width-1,view.Level)-384;
        int factor=1<<view.Level;
        var (sp,cp)=Math.SinCos(view.Latitude*Math.PI/180);
        const double ecc=.00669437999014;
        double radius=6378137/Math.Sqrt(1-ecc*sp*sp);
        double resolution=view.Resolution;
        bool local = view.Level < 10;

        // One bit per candidate lets us allocate both upload arrays exactly
        // once while evaluating the distance test only once per lamp.
        int count=0;
        var nearby=new List<(Lamp[] Items,uint[] Mask)>();
        foreach(var ((x,y),cell) in Cells.Value)
        {
            ct.ThrowIfCancellationRequested();
            if((x+1)*factor<left+384-extent || x*factor>left+384+extent ||
               (y+1)*factor<top+384-extent || y*factor>top+384+extent)continue;
            var items=cell.Lamps;
            if (items.Length == 0) continue;
            var visible = new uint[(items.Length+31)/32];
            for(int index=0;index<items.Length;index++)
            {
                ref readonly var lamp = ref items[index];
                int k=lamp.Kind;
                if(local && k is not (>=14 and <=17))continue;
                double dx=lamp.X*factor-left-384,dy=lamp.Y*factor-top-384;
                if(Math.Max(Math.Abs(dx),Math.Abs(dy))>extent)continue;
                double meters=Math.Sqrt(dx*dx+dy*dy)*resolution;
                if(meters>(k>=20?48000:k is >=14 and <=17?200000:95000))continue;
                visible[index >> 5] |= 1u << (index & 31);
                count++;
            }
            nearby.Add((items,visible));
        }
        if(count==0)return [];
        terrainHeights=GC.AllocateUninitializedArray<float>(count);
        var result=GC.AllocateUninitializedArray<Vector4>(count);
        int i=0;
        foreach(var (items,visible) in nearby)
        {
            ct.ThrowIfCancellationRequested();
            // Consume set bits from low to high to preserve draw order.
            for(int word=0; word<visible.Length; word++)
            for(uint bits = visible[word]; bits!=0; bits &= bits-1)
            {
                int index = word*32 + BitOperations.TrailingZeroCount(bits);
                ref readonly var lamp=ref items[index];
                int k=lamp.Kind;
                var (s,c)=Math.SinCos(lamp.Lat*Math.PI/180);
                var (sl,cl)=Math.SinCos((lamp.Lon-view.Longitude)*Math.PI/180);
                double r=6378137/Math.Sqrt(1-ecc*s*s);
                double a=r*c*cl-radius*cp,b=(r*s-radius*sp)*(1-ecc);
                double z=cp*a+sp*b+(k>=20?lamp.Height*.01:lamp.Height+lamp.Terrain)+.7;
                uint packed=(uint)(k | lamp.Energy<<8 | lamp.Phase<<16);
                terrainHeights[i]=lamp.Terrain;
                result[i++]=new((float)(r*c*sl),(float)(cp*b-sp*a),(float)z,BitConverter.UInt32BitsToSingle(packed));
            }
        }
        return result;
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
        foreach (var (cell,group) in Cells.Value)
        {
            token.ThrowIfCancellationRequested();
            if ((cell.Item1+1)*factor < left || cell.Item1*factor >= left+size ||
                (cell.Item2+1)*factor < top || cell.Item2*factor >= top+size) continue;
            foreach (var lamp in local ? group.Lamps : group.Raster)
            {
                int k = lamp.Kind;
                if (local && k is < 14 or > 17) continue;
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
