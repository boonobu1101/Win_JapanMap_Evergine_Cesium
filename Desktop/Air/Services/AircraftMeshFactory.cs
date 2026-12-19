using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Win_AirMap.Models;

namespace Win_AirMap.Services;

public enum AircraftMeshLevel
{
    Detailed,
    Simple
}

public static class AircraftMeshFactory
{
    private static readonly ConcurrentDictionary<string, AircraftVisualProfile> ProfileCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, string> ModelUriCache = new(StringComparer.OrdinalIgnoreCase);

    public static string GetModelKey(AirlineType airlineType, bool isGround)
    {
        return (isGround ? AirlineType.Ground : airlineType).ToString();
    }

    public static AircraftVisualProfile GetProfile(AirlineType airlineType, bool isGround)
    {
        var key = GetModelKey(airlineType, isGround);
        return ProfileCache.GetOrAdd(key, _ => AircraftVisualProfileFactory.Create(isGround ? AirlineType.Ground : airlineType));
    }

    public static string GetCesiumGltfDataUri(AirlineType airlineType, bool isGround)
        => GetCesiumGltfDataUri(airlineType, isGround, AircraftMeshLevel.Detailed);

    public static string GetCesiumGltfDataUri(AirlineType airlineType, bool isGround, AircraftMeshLevel level)
    {
        var profile = GetProfile(airlineType, isGround);
        var key = string.Join('|',
            GetModelKey(airlineType, isGround),
            level,
            profile.FuselageColor,
            profile.WingColor,
            profile.TailColor,
            profile.AccentColor,
            profile.LightColor);

        return ModelUriCache.GetOrAdd(key, _ => BuildCesiumGltfDataUri(profile, isGround, level));
    }

    private static string BuildCesiumGltfDataUri(AircraftVisualProfile profile, bool isGround, AircraftMeshLevel level)
    {
        var positions = new List<float>();
        var indices = new List<ushort>();
        var primitives = new List<MeshPrimitive>();

        if (isGround)
        {
            BuildGroundModel(positions, indices, primitives, level);
        }
        else
        {
            BuildAirModel(positions, indices, primitives, level);
        }

        var positionBytes = ToBytes(positions);
        var indexBytes = ToBytes(indices);
        var indexOffset = Align4(positionBytes.Length);
        var combined = new byte[indexOffset + indexBytes.Length];
        Buffer.BlockCopy(positionBytes, 0, combined, 0, positionBytes.Length);
        Buffer.BlockCopy(indexBytes, 0, combined, indexOffset, indexBytes.Length);
        var bounds = BoundsForPositions(positions);

        var bufferViews = new List<object>
        {
            new { buffer = 0, byteOffset = 0, byteLength = positionBytes.Length, target = 34962 }
        };
        var accessors = new List<object>
        {
            new
            {
                bufferView = 0,
                byteOffset = 0,
                componentType = 5126,
                count = positions.Count / 3,
                type = "VEC3",
                min = bounds.Min,
                max = bounds.Max
            }
        };

        foreach (var primitive in primitives)
        {
            bufferViews.Add(new
            {
                buffer = 0,
                byteOffset = indexOffset + primitive.StartIndex * 2,
                byteLength = primitive.IndexCount * 2,
                target = 34963
            });
            accessors.Add(new
            {
                bufferView = bufferViews.Count - 1,
                byteOffset = 0,
                componentType = 5123,
                count = primitive.IndexCount,
                type = "SCALAR"
            });
            primitive.AccessorIndex = accessors.Count - 1;
        }

        var colors = new[]
        {
            profile.FuselageColor,
            profile.WingColor,
            profile.TailColor,
            profile.AccentColor,
            profile.LightColor
        };

        var gltf = new
        {
            asset = new { version = "2.0" },
            extensionsUsed = new[] { "KHR_materials_unlit" },
            scene = 0,
            scenes = new[] { new { nodes = new[] { 0 } } },
            nodes = new[] { new { mesh = 0 } },
            meshes = new[]
            {
                new
                {
                    primitives = primitives.Select(primitive => new
                    {
                        attributes = new { POSITION = 0 },
                        indices = primitive.AccessorIndex,
                        material = primitive.MaterialIndex,
                        mode = 4
                    }).ToArray()
                }
            },
            materials = colors.Select(color => new
            {
                doubleSided = true,
                pbrMetallicRoughness = new
                {
                    baseColorFactor = ColorToFactor(color),
                    metallicFactor = 0,
                    roughnessFactor = 0.58
                },
                extensions = new Dictionary<string, object> { ["KHR_materials_unlit"] = new { } }
            }).ToArray(),
            buffers = new[]
            {
                new
                {
                    byteLength = combined.Length,
                    uri = "data:application/octet-stream;base64," + Convert.ToBase64String(combined)
                }
            },
            bufferViews,
            accessors
        };

        var json = JsonSerializer.Serialize(gltf);
        return "data:model/gltf+json;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
    }

    private static void BuildGroundModel(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        AircraftMeshLevel level)
    {
        var segments = level == AircraftMeshLevel.Detailed ? 12 : 8;
        AddEllipticPrism(positions, indices, primitives, 0, 0.28f, -1.16f, 1.28f, 0.42f, 0.40f, 0, segments);
        AddCone(positions, indices, primitives, 0, 0.28f, 1.28f, 1.88f, 0.42f, 0.40f, 0, segments);
        AddCone(positions, indices, primitives, 0, 0.28f, -1.16f, -1.56f, 0.34f, 0.32f, 0, segments);
        AddQuadPrism(positions, indices, primitives, 0.16f, 0.54f, 1.20f, 0.02f, 0.96f, -0.26f, 0.16f, -0.72f, 0.24f, 0.05f, 1);
        AddQuadPrism(positions, indices, primitives, -0.16f, 0.54f, -1.20f, 0.02f, -0.96f, -0.26f, -0.16f, -0.72f, 0.24f, 0.05f, 1);
        AddQuadPrism(positions, indices, primitives, 0.12f, -1.02f, 0.76f, -1.30f, 0.54f, -1.48f, 0.12f, -1.48f, 0.34f, 0.05f, 1);
        AddQuadPrism(positions, indices, primitives, -0.12f, -1.02f, -0.76f, -1.30f, -0.54f, -1.48f, -0.12f, -1.48f, 0.34f, 0.05f, 1);
        AddVerticalTriPrism(positions, indices, primitives, 0, 0.10f, 0.42f, -1.04f, 1.02f, -1.30f, 0.42f, -1.54f, 2);

        if (level == AircraftMeshLevel.Detailed)
        {
            AddBox(positions, indices, primitives, -0.24f, 0.47f, 0.14f, 0.04f, 0.05f, 1.96f, 3);
            AddBox(positions, indices, primitives, 0.24f, 0.47f, 0.14f, 0.04f, 0.05f, 1.96f, 3);
            AddBox(positions, indices, primitives, 0, 0.58f, 1.78f, 0.14f, 0.12f, 0.14f, 4);
        }
    }

    private static void BuildAirModel(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        AircraftMeshLevel level)
    {
        if (level == AircraftMeshLevel.Simple)
        {
            AddEllipticPrism(positions, indices, primitives, 0, 0.34f, -2.80f, 2.88f, 0.52f, 0.58f, 0, 10);
            AddCone(positions, indices, primitives, 0, 0.34f, 2.88f, 4.02f, 0.52f, 0.58f, 0, 10);
            AddCone(positions, indices, primitives, 0, 0.34f, -2.80f, -3.68f, 0.42f, 0.48f, 0, 10);
            AddQuadPrism(positions, indices, primitives, 0.18f, 0.92f, 3.86f, -0.12f, 3.06f, -0.78f, 0.18f, -1.10f, 0.24f, 0.07f, 1);
            AddQuadPrism(positions, indices, primitives, -0.18f, 0.92f, -3.86f, -0.12f, -3.06f, -0.78f, -0.18f, -1.10f, 0.24f, 0.07f, 1);
            AddQuadPrism(positions, indices, primitives, 0.14f, -2.74f, 1.36f, -3.16f, 1.10f, -3.48f, 0.14f, -3.54f, 0.38f, 0.05f, 1);
            AddQuadPrism(positions, indices, primitives, -0.14f, -2.74f, -1.36f, -3.16f, -1.10f, -3.48f, -0.14f, -3.54f, 0.38f, 0.05f, 1);
            AddVerticalTriPrism(positions, indices, primitives, 0, 0.13f, 0.58f, -2.78f, 1.58f, -3.20f, 0.54f, -3.76f, 2);
            AddBox(positions, indices, primitives, 0, 0.64f, 2.16f, 0.18f, 0.05f, 1.10f, 3);
            return;
        }

        AddEllipticPrism(positions, indices, primitives, 0, 0.34f, -2.96f, 3.05f, 0.58f, 0.64f, 0, 16);
        AddCone(positions, indices, primitives, 0, 0.34f, 3.05f, 4.28f, 0.58f, 0.64f, 0, 16);
        AddCone(positions, indices, primitives, 0, 0.34f, -2.96f, -3.92f, 0.46f, 0.52f, 0, 14);
        AddBox(positions, indices, primitives, -0.32f, 0.48f, 0.10f, 0.05f, 0.06f, 4.85f, 3);
        AddBox(positions, indices, primitives, 0.32f, 0.48f, 0.10f, 0.05f, 0.06f, 4.85f, 3);
        AddBox(positions, indices, primitives, 0, 0.64f, 2.42f, 0.22f, 0.06f, 1.26f, 3);
        AddQuadPrism(positions, indices, primitives, 0.22f, 1.04f, 4.42f, -0.18f, 3.24f, -0.84f, 0.22f, -1.14f, 0.24f, 0.08f, 1);
        AddQuadPrism(positions, indices, primitives, -0.22f, 1.04f, -4.42f, -0.18f, -3.24f, -0.84f, -0.22f, -1.14f, 0.24f, 0.08f, 1);
        AddEllipticPrism(positions, indices, primitives, -1.30f, -0.04f, -0.50f, 0.42f, 0.34f, 0.32f, 3, 12);
        AddEllipticPrism(positions, indices, primitives, 1.30f, -0.04f, -0.50f, 0.42f, 0.34f, 0.32f, 3, 12);
        AddBox(positions, indices, primitives, -1.30f, 0.14f, -0.04f, 0.18f, 0.06f, 0.32f, 4);
        AddBox(positions, indices, primitives, 1.30f, 0.14f, -0.04f, 0.18f, 0.06f, 0.32f, 4);
        AddQuadPrism(positions, indices, primitives, 0.16f, -2.82f, 1.72f, -3.24f, 1.34f, -3.62f, 0.16f, -3.70f, 0.39f, 0.06f, 1);
        AddQuadPrism(positions, indices, primitives, -0.16f, -2.82f, -1.72f, -3.24f, -1.34f, -3.62f, -0.16f, -3.70f, 0.39f, 0.06f, 1);
        AddVerticalTriPrism(positions, indices, primitives, 0, 0.14f, 0.58f, -2.82f, 1.78f, -3.28f, 0.54f, -3.88f, 2);
        AddBox(positions, indices, primitives, 0, 0.75f, 4.14f, 0.16f, 0.14f, 0.16f, 4);
    }

    private static void AddBox(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        float cx,
        float cy,
        float cz,
        float sx,
        float sy,
        float sz,
        int materialIndex)
    {
        var primitive = BeginPrimitive(indices, primitives, materialIndex);
        var startVertex = checked((ushort)(positions.Count / 3));
        var x0 = cx - sx / 2;
        var x1 = cx + sx / 2;
        var y0 = cy - sy / 2;
        var y1 = cy + sy / 2;
        var z0 = cz - sz / 2;
        var z1 = cz + sz / 2;

        positions.AddRange([
            x0, y0, z0, x1, y0, z0, x1, y1, z0, x0, y1, z0,
            x0, y0, z1, x1, y0, z1, x1, y1, z1, x0, y1, z1
        ]);

        ushort[] faces = [
            0, 1, 2, 0, 2, 3,
            4, 6, 5, 4, 7, 6,
            0, 4, 5, 0, 5, 1,
            3, 2, 6, 3, 6, 7,
            1, 5, 6, 1, 6, 2,
            0, 3, 7, 0, 7, 4
        ];

        foreach (var face in faces)
        {
            indices.Add((ushort)(startVertex + face));
        }

        primitive.IndexCount = indices.Count - primitive.StartIndex;
    }

    private static void AddWedge(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        float cx,
        float cy,
        float cz,
        float sx,
        float sy,
        float sz,
        int materialIndex,
        bool forward)
    {
        var primitive = BeginPrimitive(indices, primitives, materialIndex);
        var startVertex = checked((ushort)(positions.Count / 3));
        var x0 = cx - sx / 2;
        var x1 = cx + sx / 2;
        var y0 = cy - sy / 2;
        var y1 = cy + sy / 2;
        var z0 = cz - sz / 2;
        var z1 = cz + sz / 2;
        var tipZ = forward ? z1 : z0;
        var baseZ = forward ? z0 : z1;

        positions.AddRange([
            x0, y0, baseZ,
            x1, y0, baseZ,
            x1, y1, baseZ,
            x0, y1, baseZ,
            0, cy, tipZ
        ]);

        ushort[] faces = [
            0, 1, 2, 0, 2, 3,
            0, 4, 1,
            1, 4, 2,
            2, 4, 3,
            3, 4, 0
        ];

        foreach (var face in faces)
        {
            indices.Add((ushort)(startVertex + face));
        }

        primitive.IndexCount = indices.Count - primitive.StartIndex;
    }

    private static void AddEllipticPrism(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        float cx,
        float cy,
        float z0,
        float z1,
        float sx,
        float sy,
        int materialIndex,
        int segmentCount = 16)
    {
        var primitive = BeginPrimitive(indices, primitives, materialIndex);
        var startVertex = checked((ushort)(positions.Count / 3));
        var rx = sx / 2;
        var ry = sy / 2;

        for (var ring = 0; ring < 2; ring++)
        {
            var z = ring == 0 ? z0 : z1;
            for (var i = 0; i < segmentCount; i++)
            {
                var angle = Math.Tau * i / segmentCount;
                positions.Add(cx + (float)Math.Cos(angle) * rx);
                positions.Add(cy + (float)Math.Sin(angle) * ry);
                positions.Add(z);
            }
        }

        var backCenter = checked((ushort)(startVertex + segmentCount * 2));
        var frontCenter = checked((ushort)(backCenter + 1));
        positions.AddRange([cx, cy, z0, cx, cy, z1]);

        for (var i = 0; i < segmentCount; i++)
        {
            var next = (i + 1) % segmentCount;
            var b0 = checked((ushort)(startVertex + i));
            var b1 = checked((ushort)(startVertex + next));
            var f0 = checked((ushort)(startVertex + segmentCount + i));
            var f1 = checked((ushort)(startVertex + segmentCount + next));

            indices.AddRange([b0, b1, f1, b0, f1, f0]);
            indices.AddRange([backCenter, b0, b1]);
            indices.AddRange([frontCenter, f1, f0]);
        }

        primitive.IndexCount = indices.Count - primitive.StartIndex;
    }

    private static void AddCone(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        float cx,
        float cy,
        float baseZ,
        float tipZ,
        float sx,
        float sy,
        int materialIndex,
        int segmentCount = 16)
    {
        var primitive = BeginPrimitive(indices, primitives, materialIndex);
        var startVertex = checked((ushort)(positions.Count / 3));
        var rx = sx / 2;
        var ry = sy / 2;

        for (var i = 0; i < segmentCount; i++)
        {
            var angle = Math.Tau * i / segmentCount;
            positions.Add(cx + (float)Math.Cos(angle) * rx);
            positions.Add(cy + (float)Math.Sin(angle) * ry);
            positions.Add(baseZ);
        }

        var tip = checked((ushort)(startVertex + segmentCount));
        var baseCenter = checked((ushort)(tip + 1));
        positions.AddRange([cx, cy, tipZ, cx, cy, baseZ]);

        for (var i = 0; i < segmentCount; i++)
        {
            var next = (i + 1) % segmentCount;
            var v0 = checked((ushort)(startVertex + i));
            var v1 = checked((ushort)(startVertex + next));
            indices.AddRange([v0, v1, tip]);
            indices.AddRange([baseCenter, v1, v0]);
        }

        primitive.IndexCount = indices.Count - primitive.StartIndex;
    }

    private static void AddQuadPrism(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        float x0,
        float z0,
        float x1,
        float z1,
        float x2,
        float z2,
        float x3,
        float z3,
        float cy,
        float sy,
        int materialIndex)
    {
        var primitive = BeginPrimitive(indices, primitives, materialIndex);
        var startVertex = checked((ushort)(positions.Count / 3));
        var y0 = cy - sy / 2;
        var y1 = cy + sy / 2;

        positions.AddRange([
            x0, y0, z0,
            x1, y0, z1,
            x2, y0, z2,
            x3, y0, z3,
            x0, y1, z0,
            x1, y1, z1,
            x2, y1, z2,
            x3, y1, z3
        ]);

        ushort[] faces = [
            0, 1, 2, 0, 2, 3,
            4, 6, 5, 4, 7, 6,
            0, 4, 5, 0, 5, 1,
            1, 5, 6, 1, 6, 2,
            2, 6, 7, 2, 7, 3,
            3, 7, 4, 3, 4, 0
        ];

        foreach (var face in faces)
        {
            indices.Add((ushort)(startVertex + face));
        }

        primitive.IndexCount = indices.Count - primitive.StartIndex;
    }

    private static void AddTriPrism(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        float x0,
        float z0,
        float x1,
        float z1,
        float x2,
        float z2,
        float cy,
        float sy,
        int materialIndex)
    {
        var primitive = BeginPrimitive(indices, primitives, materialIndex);
        var startVertex = checked((ushort)(positions.Count / 3));
        var y0 = cy - sy / 2;
        var y1 = cy + sy / 2;

        positions.AddRange([
            x0, y0, z0,
            x1, y0, z1,
            x2, y0, z2,
            x0, y1, z0,
            x1, y1, z1,
            x2, y1, z2
        ]);

        ushort[] faces = [
            0, 1, 2,
            3, 5, 4,
            0, 3, 4, 0, 4, 1,
            1, 4, 5, 1, 5, 2,
            2, 5, 3, 2, 3, 0
        ];

        foreach (var face in faces)
        {
            indices.Add((ushort)(startVertex + face));
        }

        primitive.IndexCount = indices.Count - primitive.StartIndex;
    }

    private static void AddVerticalTriPrism(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        float cx,
        float sx,
        float y0,
        float z0,
        float y1,
        float z1,
        float y2,
        float z2,
        int materialIndex)
    {
        var primitive = BeginPrimitive(indices, primitives, materialIndex);
        var startVertex = checked((ushort)(positions.Count / 3));
        var x0 = cx - sx / 2;
        var x1 = cx + sx / 2;

        positions.AddRange([
            x0, y0, z0,
            x0, y1, z1,
            x0, y2, z2,
            x1, y0, z0,
            x1, y1, z1,
            x1, y2, z2
        ]);

        ushort[] faces = [
            0, 1, 2,
            3, 5, 4,
            0, 3, 4, 0, 4, 1,
            1, 4, 5, 1, 5, 2,
            2, 5, 3, 2, 3, 0
        ];

        foreach (var face in faces)
        {
            indices.Add((ushort)(startVertex + face));
        }

        primitive.IndexCount = indices.Count - primitive.StartIndex;
    }

    private static MeshPrimitive BeginPrimitive(List<ushort> indices, List<MeshPrimitive> primitives, int materialIndex)
    {
        var primitive = new MeshPrimitive(indices.Count, 0, materialIndex);
        primitives.Add(primitive);
        return primitive;
    }

    private static int Align4(int value)
    {
        return (value + 3) & ~3;
    }

    private static byte[] ToBytes(List<float> values)
    {
        var bytes = new byte[values.Count * sizeof(float)];
        Buffer.BlockCopy(values.ToArray(), 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private static byte[] ToBytes(List<ushort> values)
    {
        var bytes = new byte[values.Count * sizeof(ushort)];
        Buffer.BlockCopy(values.ToArray(), 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private static (float[] Min, float[] Max) BoundsForPositions(List<float> positions)
    {
        var min = new[] { float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity };
        var max = new[] { float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity };

        for (var i = 0; i < positions.Count; i += 3)
        {
            min[0] = Math.Min(min[0], positions[i]);
            min[1] = Math.Min(min[1], positions[i + 1]);
            min[2] = Math.Min(min[2], positions[i + 2]);
            max[0] = Math.Max(max[0], positions[i]);
            max[1] = Math.Max(max[1], positions[i + 1]);
            max[2] = Math.Max(max[2], positions[i + 2]);
        }

        return (min, max);
    }

    private static double[] ColorToFactor(string color)
    {
        var text = (color ?? "").Trim().TrimStart('#');
        if (text.Length != 6)
        {
            return [1, 1, 1, 1];
        }

        return [
            Convert.ToInt32(text[..2], 16) / 255.0,
            Convert.ToInt32(text.Substring(2, 2), 16) / 255.0,
            Convert.ToInt32(text.Substring(4, 2), 16) / 255.0,
            1
        ];
    }

    private sealed class MeshPrimitive
    {
        public MeshPrimitive(int startIndex, int indexCount, int materialIndex)
        {
            StartIndex = startIndex;
            IndexCount = indexCount;
            MaterialIndex = materialIndex;
        }

        public int StartIndex { get; }

        public int IndexCount { get; set; }

        public int MaterialIndex { get; }

        public int AccessorIndex { get; set; }
    }
}
