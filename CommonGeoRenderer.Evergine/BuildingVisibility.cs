using System.Numerics;
using System.Runtime.CompilerServices;

namespace CommonGeoRenderer.Native;

internal sealed partial class TerrainPass
{
    // Retain only ranges and their local bounds, never the source vertex/index
    // arrays. A large airport model can span many kilometres in a single draw.
    internal readonly record struct BuildingBatch(int Texture, int First, int Count, Vector4 Min, Vector4 Max)
    {
        internal const int Limit = 4096 * 3;

        internal static BuildingBatch[] Capture(SceneryMesh mesh, Vector4[] vertices)
        {
            int count = 0;
            foreach (var g in mesh.Groups)
                if (g.Count > 0) count += 1 + (g.Count - 1) / Limit;
            var batches = new BuildingBatch[count];
            int next = 0;
            foreach (var g in mesh.Groups)
            {
                if (g.Count == 0) continue;
                var indices = mesh.Indices.AsSpan(g.First, g.Count);
                for (int first = 0; first < indices.Length; first += Limit)
                {
                    int length = Math.Min(indices.Length - first, Limit);
                    Vector4 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
                    foreach (uint index in indices.Slice(first, length))
                    {
                        var point = vertices[index * 2];
                        var props = vertices[index * 2 + 1];
                        // Same foundation adjustment as the building VS. Heights
                        // may vary per feature and scale can change after upload.
                        point.W = props.Z < -.5f ? props.Y : props.Z > 2.5f ? props.W : 0;
                        min = Vector4.Min(min, point);
                        max = Vector4.Max(max, point);
                    }
                    batches[next++] = new(g.Texture, g.First + first, length, min, max);
                }
            }
            return batches;
        }
    }

    internal readonly struct BuildingView
    {
        [InlineArray(4)]
        private struct Planes { private SidePlane first; }
        private readonly Planes planes;
        private readonly float heightDelta;
        private readonly bool cull;

        internal BuildingView(Matrix4x4 projection, float scale, Vector4 orbit)
        {
            // Match ProjectOrbit in the vertex shader, including a non-zero pan
            // centre. Culling against the integer yaw alone clips rotating edges.
            var pivot = new Vector3(orbit.X, orbit.Y, 0);
            projection = Matrix4x4.CreateRotationZ(orbit.Z, pivot) * projection;
            cull = true;
            heightDelta = scale - 1;
            Planes sides = default;
            SidePlanes(projection, sides);
            planes = sides;
        }

        internal bool Visible(in BuildingBatch batch, Vector4 origin) =>
            !cull || new PatchBounds(batch.Min + origin, batch.Max + origin).Visible(planes, heightDelta);

        // Keep triangle order and material boundaries intact. Recombine visible
        // adjacent runs so a fully visible mesh incurs no extra draw calls.
        internal bool Next(ReadOnlySpan<BuildingBatch> batches, Vector4 origin, ref int index,
            out int first, out int count, out int texture)
        {
            while (index < batches.Length && !Visible(in batches[index], origin)) ++index;
            if (index == batches.Length)
            {
                first = count = texture = 0;
                return false;
            }
            ref readonly var start = ref batches[index++];
            first = start.First;
            count = start.Count;
            texture = start.Texture;
            while (index < batches.Length)
            {
                ref readonly var next = ref batches[index];
                if (next.First != first + count || next.Texture != texture || count % 3 != 0) break;
                ++index;
                if (!Visible(in next, origin)) break;
                count += next.Count;
            }
            return true;
        }
    }
    private readonly record struct PatchBounds(Vector4 Min, Vector4 Max)
    {
        public bool Visible(ReadOnlySpan<SidePlane> planes, float scale)
        {
            var low = new Vector4(Min.X, Min.Y, Min.Z + MathF.Min(Min.W * scale, Max.W * scale), 1);
            var high = new Vector4(Max.X, Max.Y, Max.Z + MathF.Max(Min.W * scale, Max.W * scale), 1);
            foreach (var plane in planes)
            {
                var p = Vector4.ConditionalSelect(plane.Negative, low, high);
                if (Vector4.Dot(p, plane.Normal) < -1) return false;
            }
            return true;
        }
    }

    // The support corner depends only on the signs of the clip plane.
    // Resolve those once per frame instead of per terrain patch.
    private readonly struct SidePlane(Vector4 normal)
    {
        internal readonly Vector4 Normal = normal;
        internal readonly Vector4 Negative = Vector4.LessThan(normal, Vector4.Zero);
    }

    private static void SidePlanes(Matrix4x4 m, Span<SidePlane> planes)
    {
        // Clip inequalities -w <= x,y <= w. No near/far test, so reversed
        // depth and terrain crossing the horizon are safe.
        Vector4 x = new(m.M11,m.M21,m.M31,m.M41), y = new(m.M12,m.M22,m.M32,m.M42);
        Vector4 w = new(m.M14,m.M24,m.M34,m.M44);
        planes[0] = new(w+x); planes[1] = new(w-x); planes[2] = new(w+y); planes[3] = new(w-y);
    }
}
