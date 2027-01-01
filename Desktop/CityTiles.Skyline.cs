using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using CommonGeoRenderer.Native;

namespace Win_JapanMap;

internal static partial class CityTiles
{
    // Keep real triangles, including the roofs of tall buildings. PLATEAU
    // repeats vertex positions across faces; merge them only within a feature.
    private sealed class Feature
    {
        internal Vector2 Min = new(float.PositiveInfinity), Max = new(float.NegativeInfinity);
        internal float Height;
        internal int First = -1;
        internal float Priority => Height + MathF.Min(40, Vector2.Distance(Min, Max) * .16f);
    }

    private const int PreviewBytes = 128 * 1024;
    internal readonly record struct End(int Vertices, int Indices);
    private static int SelectedCount(ReadOnlySpan<End> ends,long limit)
    {
        // Even a complex landmark should survive a tight per-tile quota.
        // The caller enforces the hard combined allocation limit.
        int count=ends.Length;
        while(count>1 && (long)ends[count-1].Vertices*16 + (long)ends[count-1].Indices*4>limit)count--;
        return count;
    }

    internal sealed record Skyline(double Lon, double Lat, Vector4[] Vertices, uint[] Indices, End[] Ends)
    {
        internal SceneryMesh? Select(string id, long limit)
        {
            int count=SelectedCount(Ends,limit);
            if(count==0)return null;
            var end=Ends[count-1];
            return new(id,Lon,Lat,count==Ends.Length?Vertices:Vertices[..end.Vertices],
                count==Ends.Length?Indices:Indices[..end.Indices],[],[new(-1,0,end.Indices)]);
        }
    }

    internal static Skyline Reduce(SceneryMesh mesh, int limit)
    {
        var features=new Dictionary<int,Feature>();
        var next=GC.AllocateUninitializedArray<int>(mesh.Indices.Length/3);
        for(int i=0;i<mesh.Indices.Length;i+=3)
        {
            int id=(int)mesh.Vertices[2*mesh.Indices[i]+1].Y;
            if(!features.TryGetValue(id,out var f))features[id]=f=new();
            next[i/3]=f.First;
            f.First=i;
            for(int j=i;j<i+3;j++)
            {
                int v=checked((int)mesh.Indices[j]*2);
                var p=mesh.Vertices[v];
                var xy=new Vector2(p.X,p.Y);
                f.Min=Vector2.Min(f.Min,xy);
                f.Max=Vector2.Max(f.Max,xy);
                f.Height=MathF.Max(f.Height,mesh.Vertices[v+1].X);
            }
        }
        // Give each 100 m block a representative before filling in its
        // neighbours. Never cut a building in the middle of its triangles.
        var order=features.Values.OrderByDescending(f=>f.Priority)
            .GroupBy(f=>(MathF.Floor((f.Min.X+f.Max.X)/200),MathF.Floor((f.Min.Y+f.Max.Y)/200)))
            .SelectMany(g=>g.Select((f,i)=>(f,i)))
            .OrderByDescending(x=>x.f.Priority/(1+x.i)).Select(x=>x.f);
        // Reserve roughly two thirds of the quota for vertices and one third
        // for indices. The exact byte count below still governs selection.
        int capacity=Math.Max(0,limit);
        var vertices=new List<Vector4>(Math.Min(mesh.Vertices.Length,capacity/24));
        var indices=new List<uint>(Math.Min(mesh.Indices.Length,capacity/12));
        var ends=new List<End>(Math.Min(features.Count,capacity/128));
        var map=new Dictionary<Vector4,uint>();
        foreach(var f in order)
        {
            int v=vertices.Count, start=indices.Count;
            map.Clear();
            for(int i=f.First;i>=0;i=next[i/3])
            {
                for(int j=i;j<i+3;j++)
                {
                    int k=(int)mesh.Indices[j]*2;
                    var point=mesh.Vertices[k];
                    ref uint index=ref CollectionsMarshal.GetValueRefOrAddDefault(map,point,out bool found);
                    if(!found)
                    {
                        index=(uint)(vertices.Count/2);
                        vertices.Add(point);
                        vertices.Add(mesh.Vertices[k+1]);
                    }
                    indices.Add(index);
                }
                // Adding triangles can only grow a feature. Stop as soon as it
                // cannot fit, then try the next complete building as before.
                if(vertices.Count*16L+indices.Count*4L>limit)break;
            }
            if(vertices.Count*16L+indices.Count*4L>limit)
            {
                vertices.RemoveRange(v,vertices.Count-v);
                indices.RemoveRange(start,indices.Count-start);
                if(limit-v*16-start*4<512)break;
            }
            else ends.Add(new(vertices.Count,indices.Count));
        }
        return new(mesh.Lon,mesh.Lat,vertices.ToArray(),indices.ToArray(),ends.ToArray());
    }

    // Derived, view-independent geometry lives beside the HTTP cache. Check
    // source freshness and mask/height settings before reusing a preview.
    internal static Skyline? ReadSkyline(string file, long stamp, int flags, long limit=long.MaxValue)
    {
        if(!File.Exists(file))return null;
        try
        {
            using var input=File.OpenRead(file);
            using var reader=new BinaryReader(input);
            if(reader.ReadInt64()!=stamp || reader.ReadInt32()!=flags)return null;
            double lon=reader.ReadDouble(),lat=reader.ReadDouble();
            int v=reader.ReadInt32(),i=reader.ReadInt32(),n=reader.ReadInt32();
            if(!double.IsFinite(lon+lat)||v<0||i<0||n<0||n>i/3||v*16L+i*4L>PreviewBytes||
                input.Length-input.Position!=v*16L+i*4L+n*8L)return null;
            var ends=GC.AllocateUninitializedArray<End>(n);
            input.ReadExactly(MemoryMarshal.AsBytes(ends.AsSpan()));
            int prev=0;
            foreach(var end in ends)
            {
                if(end.Vertices<0 || end.Vertices>v || end.Vertices%2!=0 || end.Indices<=prev ||
                    end.Indices>i || end.Indices%3!=0)return null;
                prev=end.Indices;
            }
            if(prev!=i || (n>0 && ends[^1].Vertices!=v))return null;

            // Skip unused vertices. Verify every index, even in the discarded
            // suffix, so a corrupt cache falls back to decoding the original.
            int count=SelectedCount(ends,limit);
            var selected=count==0 ? new End(v,i) : ends[count-1];
            var vertices=GC.AllocateUninitializedArray<Vector4>(selected.Vertices);
            input.ReadExactly(MemoryMarshal.AsBytes(vertices.AsSpan()));
            if(selected.Vertices<v)input.Seek((v-selected.Vertices)*16L,SeekOrigin.Current);
            var indices=GC.AllocateUninitializedArray<uint>(selected.Indices);
            input.ReadExactly(MemoryMarshal.AsBytes(indices.AsSpan()));
            // Validate the retained prefix first, then stream the discarded
            // index tail in 4 KiB blocks, preserving each building boundary.
            Span<uint> scratch=stackalloc uint[1024];
            int read=0,feature=0;
            while(read<i)
            {
                Span<uint> block=read==0 ? indices : scratch[..Math.Min(i-read,scratch.Length)];
                if(read!=0)input.ReadExactly(MemoryMarshal.AsBytes(block));
                int start=0;
                while(start<block.Length)
                {
                    var end=ends[feature];
                    int stop=Math.Min(end.Indices-read,block.Length);
                    for(;start<stop;start++)if(block[start]>=end.Vertices/2)return null;
                    if(start+read==end.Indices)feature++;
                }
                read+=block.Length;
            }
            return new(lon,lat,vertices,indices,count==n?ends:ends[..count]);
        }
        catch(IOException){return null;}
        catch(UnauthorizedAccessException){return null;}
    }

    internal static void WriteSkyline(string file, long stamp, int flags, Skyline skyline)
    {
        string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var output=File.Create(tmp))
            using(var writer=new BinaryWriter(output))
            {
                writer.Write(stamp);writer.Write(flags);
                writer.Write(skyline.Lon);writer.Write(skyline.Lat);
                writer.Write(skyline.Vertices.Length);writer.Write(skyline.Indices.Length);writer.Write(skyline.Ends.Length);
                output.Write(MemoryMarshal.AsBytes(skyline.Ends.AsSpan()));
                output.Write(MemoryMarshal.AsBytes(skyline.Vertices.AsSpan()));
                output.Write(MemoryMarshal.AsBytes(skyline.Indices.AsSpan()));
            }
            File.Move(tmp,file,true);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            // A cache miss must not suppress a successfully decoded tile.
            try{File.Delete(tmp);}catch(Exception cleanup) when(cleanup is IOException or UnauthorizedAccessException){}
        }
    }
}
