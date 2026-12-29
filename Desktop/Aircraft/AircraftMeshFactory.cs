// Ported from Win_AirMap 4a22780; maintained independently for Win_JapanMap.
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Win_AirMap.Models;
using Win_AirMap.Services;

namespace Win_JapanMap.Aircraft;

public enum AircraftMeshLevel
{
    Detailed,
    Simple,
    HighPrecision
}

public static partial class AircraftMeshFactory
{
    private static readonly ConcurrentDictionary<string, AircraftVisualProfile> ProfileCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, string> ModelUriCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly IReadOnlyDictionary<string, AircraftShapeProfile> TypeSpecificProfiles =
        new Dictionary<string, AircraftShapeProfile>(StringComparer.OrdinalIgnoreCase)
        {
            // Neutral visual fallback; these proportions do not identify a real aircraft type.
            [AircraftType3DModelResolver.GenericAirlinerShapeKey] = new(58f, 55f, 5.5f, 9f, -9f, -5f, -7f, 18f, 11f, 5f, 9f, 1.5f, 6f, WingtipStyle.Classic, CabinWindowCount: 42, NoseRoundness: 0.6f),
            ["b737-800"] = new(39.50f, 35.80f, 3.76f, 5.50f, -5.80f, -3.60f, -4.80f, 11.80f, 7.65f, 2.60f, 5.15f, 1.02f, 4.10f, WingtipStyle.Blended, CabinWindowCount: 34, CockpitWindows: CockpitWindowStyle.Boeing, NoseRoundness: 0.38f),
            ["b737-max8"] = new(39.47f, 35.92f, 3.76f, 5.60f, -5.80f, -3.50f, -4.70f, 11.80f, 7.65f, 2.90f, 5.20f, 1.12f, 4.25f, WingtipStyle.Split, CabinWindowCount: 34, CockpitWindows: CockpitWindowStyle.Boeing, NoseRoundness: 0.40f),
            ["a320ceo"] = new(37.57f, 34.10f, 3.95f, 5.35f, -5.45f, -3.00f, -4.10f, 12.45f, 7.35f, 1.80f, 5.05f, 0.86f, 3.45f, WingtipStyle.Fence, CabinWindowCount: 30, CockpitWindows: CockpitWindowStyle.Airbus, NoseRoundness: 0.55f),
            ["a320neo"] = new(37.57f, 35.80f, 3.95f, 5.50f, -5.50f, -3.25f, -4.45f, 12.45f, 7.35f, 2.00f, 5.25f, 1.06f, 4.15f, WingtipStyle.Sharklet, CabinWindowCount: 30, CockpitWindows: CockpitWindowStyle.Airbus, NoseRoundness: 0.55f),
            ["a321ceo"] = new(44.51f, 35.80f, 3.95f, 5.90f, -6.20f, -3.15f, -4.45f, 12.45f, 7.35f, 2.35f, 5.05f, 0.88f, 3.55f, WingtipStyle.Sharklet, CabinWindowCount: 38, CockpitWindows: CockpitWindowStyle.Airbus, NoseRoundness: 0.55f),
            ["a321neo"] = new(44.51f, 35.80f, 3.95f, 5.90f, -6.20f, -3.15f, -4.45f, 12.45f, 7.35f, 2.40f, 5.25f, 1.06f, 4.15f, WingtipStyle.Sharklet, CabinWindowCount: 38, CockpitWindows: CockpitWindowStyle.Airbus, NoseRoundness: 0.55f),
            ["e190"] = new(36.24f, 28.72f, 3.01f, 4.80f, -4.70f, -2.30f, -3.40f, 10.20f, 6.65f, 1.30f, 4.45f, 0.82f, 3.55f, WingtipStyle.SmallWinglet, CabinWindowCount: 27, CockpitWindows: CockpitWindowStyle.Embraer, NoseRoundness: 0.58f),
            ["b767-300er"] = new(54.90f, 47.60f, 5.03f, 8.20f, -9.00f, -4.20f, -6.00f, 16.90f, 10.30f, 3.80f, 7.75f, 1.32f, 5.30f, WingtipStyle.Classic, CabinWindowCount: 42, CockpitWindows: CockpitWindowStyle.Boeing, NoseRoundness: 0.48f),
            ["a330-300"] = new(63.66f, 60.30f, 5.64f, 10.50f, -10.00f, -5.60f, -7.30f, 19.40f, 11.70f, 5.80f, 10.00f, 1.56f, 5.90f, WingtipStyle.Fence, CabinWindowCount: 46, CockpitWindows: CockpitWindowStyle.Airbus, NoseRoundness: 0.58f),
            ["a350-900"] = new(66.80f, 64.75f, 5.96f, 11.20f, -11.00f, -5.40f, -7.20f, 19.00f, 11.55f, 6.20f, 10.80f, 1.90f, 6.30f, WingtipStyle.Curved, CabinWindowHeightRatio: 0.047f, CabinWindowCount: 50, CockpitWindows: CockpitWindowStyle.A350, NoseRoundness: 0.78f),
            ["b777-300er"] = new(73.90f, 64.80f, 6.19f, 13.00f, -12.00f, -5.80f, -8.70f, 21.50f, 12.35f, 7.00f, 11.40f, 2.08f, 7.40f, WingtipStyle.Raked, CabinWindowCount: 52, CockpitWindows: CockpitWindowStyle.Boeing, NoseRoundness: 0.68f),
            ["b787-8"] = new(56.72f, 60.12f, 5.77f, 11.20f, -8.00f, -8.40f, -9.20f, 21.60f, 12.48f, 7.25f, 9.905f, 1.65f, 6.65f, WingtipStyle.Raked, CabinWindowCount: 42, CockpitWindows: CockpitWindowStyle.Dreamliner, NoseRoundness: 0.95f),
            ["b787-9"] = new(62.81f, 60.12f, 5.77f, 11.20f, -8.00f, -8.40f, -9.20f, 21.60f, 12.48f, 7.25f, 9.905f, 1.65f, 6.65f, WingtipStyle.Raked, CabinWindowCount: 47, CockpitWindows: CockpitWindowStyle.Dreamliner, NoseRoundness: 0.95f),
            ["b787-10"] = new(68.28f, 60.12f, 5.77f, 11.20f, -8.00f, -8.40f, -9.20f, 21.60f, 12.48f, 7.25f, 9.905f, 1.65f, 6.65f, WingtipStyle.Raked, CabinWindowCount: 51, CockpitWindows: CockpitWindowStyle.Dreamliner, NoseRoundness: 0.95f),
            ["global-6000"] = new(30.30f, 28.70f, 2.69f, 4.40f, -4.00f, -4.80f, -5.80f, 10.40f, 5.95f, -8.90f, 2.48f, 0.74f, 3.75f, WingtipStyle.SmallWinglet, RearEngines: true, TTail: true, CabinWindowCount: 12, CockpitWindows: CockpitWindowStyle.BusinessJet, NoseRoundness: 0.82f)
        };
    private static readonly AircraftAviationLightLayout LegacyAviationLightLayout = new(
        AircraftType3DModelResolver.LegacyShapeKey,
        WingtipForwardRatio: -0.06,
        WingtipHalfSpanRatio: 0.44,
        BeaconForwardRatio: -0.02,
        FuselageHalfHeightRatio: 0.045);
    private static readonly IReadOnlyDictionary<string, AircraftAviationLightLayout> AviationLightLayouts =
        TypeSpecificProfiles.ToDictionary(
            entry => entry.Key,
            entry => CreateAviationLightLayout(entry.Key, entry.Value),
            StringComparer.OrdinalIgnoreCase);

    public static string GetModelKey(AirlineType airlineType, bool isGround)
    {
        return (isGround ? AirlineType.Ground : airlineType).ToString();
    }

    public static AircraftVisualProfile GetProfile(AirlineType airlineType, bool isGround)
    {
        var key = GetModelKey(airlineType, isGround);
        return ProfileCache.GetOrAdd(key, _ => AircraftVisualProfileFactory.Create(isGround ? AirlineType.Ground : airlineType));
    }

    public static AircraftAviationLightLayout GetAviationLightLayout(string? shapeKey)
    {
        var normalized = (shapeKey ?? "").Trim();
        return AviationLightLayouts.TryGetValue(normalized, out var layout)
            ? layout
            : LegacyAviationLightLayout;
    }

    private static AircraftAviationLightLayout CreateAviationLightLayout(
        string shapeKey,
        AircraftShapeProfile profile)
    {
        var length = Math.Max(profile.Length, 1f);

        return new AircraftAviationLightLayout(
            shapeKey,
            WingtipForwardRatio: ((profile.WingTipLead + profile.WingTipTrail) * 0.5f) / length,
            WingtipHalfSpanRatio: (profile.Span * 0.5f) / length,
            BeaconForwardRatio: profile.RearEngines ? -0.08f : -0.02f,
            FuselageHalfHeightRatio: Math.Clamp((profile.Diameter * 0.5f) / length, 0.035f, 0.065f));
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
            profile.LightColor,
            profile.HorizontalTailColor);

        return ModelUriCache.GetOrAdd(key, _ => BuildCesiumGltfDataUri(profile, isGround, level));
    }

    public static string GetTypeSpecificModelKey(AirlineType airlineType, string shapeKey)
        => $"{airlineType}|{shapeKey}";

    public static string GetTypeSpecificShadowCanvasPathData(string shapeKey)
    {
        return TypeSpecificProfiles.TryGetValue(shapeKey, out var profile)
            ? BuildTypeSpecificShadowCanvasPathData(profile)
            : "";
    }

    public static string GetCesiumGltfDataUri(
        AircraftVisualProfile profile,
        string modelKey,
        string shapeKey,
        AircraftMeshLevel level)
    {
        var key = string.Join('|',
            modelKey,
            shapeKey,
            level,
            profile.FuselageColor,
            profile.WingColor,
            profile.TailColor,
            profile.AccentColor,
            profile.LightColor,
            profile.HorizontalTailColor);

        return ModelUriCache.GetOrAdd(
            key,
            _ => BuildCesiumGltfDataUri(profile, isGround: false, level, shapeKey));
    }

    private static string BuildTypeSpecificShadowCanvasPathData(AircraftShapeProfile profile)
    {
        const float frontTip = 1.044f;
        const float rearTip = -0.956f;
        var bodyHalfWidth = profile.Diameter / profile.Length;
        var wingHalfSpan = profile.Span / profile.Length;
        var wingRootX = 0.76f * bodyHalfWidth;
        var wingRootLead = 2 * profile.WingRootLead / profile.Length;
        var wingRootTrail = 2 * profile.WingRootTrail / profile.Length;
        var wingTipLead = 2 * profile.WingTipLead / profile.Length;
        var wingTipTrail = 2 * profile.WingTipTrail / profile.Length;
        var wingKinkRatio = profile.Wingtip is WingtipStyle.Raked or WingtipStyle.Curved ? 0.52f : 0.46f;
        const float wingOuterRatio = 0.82f;
        var wingKinkX = Lerp(wingRootX, wingHalfSpan, wingKinkRatio);
        var wingOuterX = Lerp(wingRootX, wingHalfSpan, wingOuterRatio);
        var wingKinkLead = Lerp(wingRootLead, wingTipLead, wingKinkRatio) + 0.020f;
        var wingKinkTrail = Lerp(wingRootTrail, wingTipTrail, wingKinkRatio) - 0.016f;
        var wingOuterLead = Lerp(wingRootLead, wingTipLead, wingOuterRatio);
        var wingOuterTrail = Lerp(wingRootTrail, wingTipTrail, wingOuterRatio);
        if (profile.Wingtip is WingtipStyle.Curved or WingtipStyle.Raked)
        {
            wingOuterLead += 0.024f;
            wingOuterTrail -= 0.020f;
        }

        var tailHalfSpan = profile.TailSpan / profile.Length;
        const float noseShoulder = frontTip - 0.46f;
        const float rearShoulder = rearTip + 0.34f;
        const float tailRootLead = rearTip + 0.28f;
        const float tailRootTrail = rearTip + 0.09f;
        const float tailTipLead = rearTip + 0.19f;
        const float tailTipTrail = rearTip + 0.11f;
        var f = static (float value) => value.ToString("0.######", CultureInfo.InvariantCulture);

        return string.Join(' ', new[]
        {
            "M", f(frontTip), "0",
            "C", f(frontTip - 0.06f), f(-bodyHalfWidth * 0.20f),
                 f(frontTip - 0.20f), f(-bodyHalfWidth * 0.78f),
                 f(noseShoulder), f(-bodyHalfWidth),
            "L", f(wingRootLead), f(-bodyHalfWidth),
            "L", f(wingKinkLead), f(-wingKinkX),
            "L", f(wingOuterLead), f(-wingOuterX),
            "L", f(wingTipLead), f(-wingHalfSpan),
            "L", f(wingTipTrail), f(-wingHalfSpan),
            "L", f(wingOuterTrail), f(-wingOuterX),
            "L", f(wingKinkTrail), f(-wingKinkX),
            "L", f(wingRootTrail), f(-bodyHalfWidth),
            "L", f(rearShoulder), f(-bodyHalfWidth),
            "L", f(tailRootLead), f(-bodyHalfWidth * 0.90f),
            "L", f(tailTipLead), f(-tailHalfSpan),
            "L", f(tailTipTrail), f(-tailHalfSpan),
            "L", f(tailRootTrail), f(-bodyHalfWidth * 0.52f),
            "C", f(rearTip + 0.06f), f(-bodyHalfWidth * 0.30f),
                 f(rearTip + 0.02f), f(-bodyHalfWidth * 0.08f),
                 f(rearTip), "0",
            "C", f(rearTip + 0.02f), f(bodyHalfWidth * 0.08f),
                 f(rearTip + 0.06f), f(bodyHalfWidth * 0.30f),
                 f(tailRootTrail), f(bodyHalfWidth * 0.52f),
            "L", f(tailTipTrail), f(tailHalfSpan),
            "L", f(tailTipLead), f(tailHalfSpan),
            "L", f(tailRootLead), f(bodyHalfWidth * 0.90f),
            "L", f(rearShoulder), f(bodyHalfWidth),
            "L", f(wingRootTrail), f(bodyHalfWidth),
            "L", f(wingKinkTrail), f(wingKinkX),
            "L", f(wingOuterTrail), f(wingOuterX),
            "L", f(wingTipTrail), f(wingHalfSpan),
            "L", f(wingTipLead), f(wingHalfSpan),
            "L", f(wingOuterLead), f(wingOuterX),
            "L", f(wingKinkLead), f(wingKinkX),
            "L", f(wingRootLead), f(bodyHalfWidth),
            "L", f(noseShoulder), f(bodyHalfWidth),
            "C", f(frontTip - 0.20f), f(bodyHalfWidth * 0.78f),
                 f(frontTip - 0.06f), f(bodyHalfWidth * 0.20f),
                 f(frontTip), "0",
            "Z"
        });
    }

    private static float Lerp(float start, float end, float amount)
        => start + (end - start) * amount;

#if GEO_PREVIEW
    internal static CommonGeoRenderer.AircraftGeometry NativeGeometry(string shapeKey, bool ground,bool highPrecision=true)
    {
        var positions = new List<float>();
        var indices = new List<ushort>();
        var parts = new List<MeshPrimitive>();
        if (TypeSpecificProfiles.TryGetValue(shapeKey, out var shape))
            BuildTypeSpecificAirModel(positions, indices, parts, shape, highPrecision?AircraftMeshLevel.HighPrecision:AircraftMeshLevel.Detailed);
        else if (ground)
            BuildGroundModel(positions, indices, parts, highPrecision?AircraftMeshLevel.HighPrecision:AircraftMeshLevel.Detailed);
        else
            BuildAirModel(positions, indices, parts, highPrecision?AircraftMeshLevel.HighPrecision:AircraftMeshLevel.Detailed);

        var vertices = new System.Numerics.Vector4[indices.Count];
        foreach (var part in parts)
        for (int i = part.StartIndex; i < part.StartIndex + part.IndexCount; i++)
        {
            int v = indices[i] * 3;
            vertices[i] = new(positions[v], positions[v+1], positions[v+2], part.MaterialIndex);
        }
        var bounds = BoundsForPositions(positions);
        return new(vertices, bounds.Max[2] - bounds.Min[2], bounds.Min[1]);
    }
#endif

    private static string BuildCesiumGltfDataUri(
        AircraftVisualProfile profile,
        bool isGround,
        AircraftMeshLevel level,
        string shapeKey = AircraftType3DModelResolver.LegacyShapeKey)
    {
        var positions = new List<float>();
        var indices = new List<ushort>();
        var primitives = new List<MeshPrimitive>();

        if (TypeSpecificProfiles.TryGetValue(shapeKey, out var shapeProfile))
        {
            BuildTypeSpecificAirModel(positions, indices, primitives, shapeProfile, level);
        }
        else if (isGround)
        {
            BuildGroundModel(positions, indices, primitives, level);
        }
        else
        {
            BuildAirModel(positions, indices, primitives, level);
        }

        var isTypeSpecific = TypeSpecificProfiles.ContainsKey(shapeKey);
        var positionBytes = ToBytes(positions);
        var normalBytes = isTypeSpecific
            ? ToBytes(CalculateVertexNormals(positions, indices))
            : [];
        var indexBytes = ToBytes(indices);
        var normalOffset = Align4(positionBytes.Length);
        var indexOffset = Align4(normalOffset + normalBytes.Length);
        var combined = new byte[indexOffset + indexBytes.Length];
        Buffer.BlockCopy(positionBytes, 0, combined, 0, positionBytes.Length);
        if (normalBytes.Length > 0)
        {
            Buffer.BlockCopy(normalBytes, 0, combined, normalOffset, normalBytes.Length);
        }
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

        if (normalBytes.Length > 0)
        {
            bufferViews.Add(new
            {
                buffer = 0,
                byteOffset = normalOffset,
                byteLength = normalBytes.Length,
                target = 34962
            });
            accessors.Add(new
            {
                bufferView = bufferViews.Count - 1,
                byteOffset = 0,
                componentType = 5126,
                count = positions.Count / 3,
                type = "VEC3"
            });
        }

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

        var horizontalTailColor = string.IsNullOrWhiteSpace(profile.HorizontalTailColor)
            ? profile.WingColor
            : profile.HorizontalTailColor;
        var colors = isTypeSpecific
            ? new[]
            {
                profile.FuselageColor,
                profile.WingColor,
                profile.TailColor,
                profile.AccentColor,
                profile.LightColor,
                "#081018",
                horizontalTailColor
            }
            : new[]
            {
                profile.FuselageColor,
                profile.WingColor,
                profile.TailColor,
                profile.AccentColor,
                profile.LightColor
            };
        IReadOnlyDictionary<string, int> meshAttributes = isTypeSpecific
            ? new Dictionary<string, int> { ["POSITION"] = 0, ["NORMAL"] = 1 }
            : new Dictionary<string, int> { ["POSITION"] = 0 };

        var gltf = new
        {
            asset = new { version = "2.0" },
            extensionsUsed = isTypeSpecific ? null : new[] { "KHR_materials_unlit" },
            scene = 0,
            scenes = new[] { new { nodes = new[] { 0 } } },
            nodes = new[] { new { mesh = 0 } },
            meshes = new[]
            {
                new
                {
                    primitives = primitives.Select(primitive => new
                    {
                        attributes = meshAttributes,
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
                extensions = isTypeSpecific
                    ? null
                    : new Dictionary<string, object> { ["KHR_materials_unlit"] = new { } }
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

        var json = JsonSerializer.Serialize(
            gltf,
            new JsonSerializerOptions
            {
                DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
            });
        return "data:model/gltf+json;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
    }

    private static void BuildGroundModel(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        AircraftMeshLevel level)
    {
        if (level == AircraftMeshLevel.HighPrecision)
        {
            BuildHighPrecisionGroundModel(positions, indices, primitives);
            return;
        }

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
        if (level == AircraftMeshLevel.HighPrecision)
        {
            BuildHighPrecisionAirModel(positions, indices, primitives);
            return;
        }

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

    private static void BuildTypeSpecificAirModel(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        AircraftShapeProfile profile,
        AircraftMeshLevel level)
    {
        var modelLength = level == AircraftMeshLevel.HighPrecision ? 8.95f : 8.20f;
        var dimensionScale = modelLength / profile.Length;
        var frontTip = modelLength * 0.522f;
        var rearTip = frontTip - modelLength;
        var bodyWidth = profile.Diameter * dimensionScale;
        var bodyHeight = bodyWidth * (profile.RearEngines ? 1.02f : 1.08f);
        var bodyCenterY = bodyHeight * 0.52f;
        var segmentCount = level switch
        {
            AircraftMeshLevel.HighPrecision => 40,
            AircraftMeshLevel.Simple => 12,
            _ => 32
        };
        var noseRoundness = Math.Clamp(profile.NoseRoundness, 0, 1);
        var nearTipWidth = 0.28f + noseRoundness * 0.14f;
        var tipWidth = 0.035f + noseRoundness * 0.035f;
        var noseDroop = bodyHeight * (0.065f - noseRoundness * 0.025f);

        AddSectionedEllipticPrism(
            positions,
            indices,
            primitives,
            [
                new(0, bodyCenterY, rearTip, bodyWidth * 0.07f, bodyHeight * 0.10f),
                new(0, bodyCenterY, rearTip + modelLength * 0.025f, bodyWidth * 0.30f, bodyHeight * 0.38f),
                new(0, bodyCenterY, rearTip + modelLength * 0.060f, bodyWidth * 0.65f, bodyHeight * 0.70f),
                new(0, bodyCenterY, rearTip + modelLength * 0.115f, bodyWidth * 0.90f, bodyHeight * 0.92f),
                new(0, bodyCenterY, rearTip + modelLength * 0.170f, bodyWidth * 0.99f, bodyHeight * 0.99f),
                new(0, bodyCenterY, frontTip - modelLength * 0.23f, bodyWidth, bodyHeight),
                new(0, bodyCenterY + bodyHeight * 0.010f, frontTip - modelLength * 0.175f, bodyWidth * 0.995f, bodyHeight * 0.995f),
                new(0, bodyCenterY + bodyHeight * 0.018f, frontTip - modelLength * 0.125f, bodyWidth * (0.90f + noseRoundness * 0.04f), bodyHeight * 0.95f),
                new(0, bodyCenterY + bodyHeight * 0.012f, frontTip - modelLength * 0.085f, bodyWidth * (0.72f + noseRoundness * 0.07f), bodyHeight * 0.82f),
                new(0, bodyCenterY - noseDroop * 0.18f, frontTip - modelLength * 0.052f, bodyWidth * (0.50f + noseRoundness * 0.08f), bodyHeight * 0.64f),
                new(0, bodyCenterY - noseDroop * 0.48f, frontTip - modelLength * 0.027f, bodyWidth * nearTipWidth, bodyHeight * (0.38f + noseRoundness * 0.08f)),
                new(0, bodyCenterY - noseDroop * 0.76f, frontTip - modelLength * 0.011f, bodyWidth * (0.12f + noseRoundness * 0.06f), bodyHeight * (0.18f + noseRoundness * 0.04f)),
                new(0, bodyCenterY - noseDroop, frontTip, bodyWidth * tipWidth, bodyHeight * (0.055f + noseRoundness * 0.025f))
            ],
            0,
            segmentCount);

        var cabinStart = rearTip + modelLength * 0.19f;
        var cabinEnd = frontTip - modelLength * 0.22f;
        AddAircraftWindowDetails(
            positions,
            indices,
            primitives,
            profile,
            bodyWidth,
            bodyHeight,
            bodyCenterY,
            cabinStart,
            cabinEnd,
            frontTip,
            modelLength,
            level);

        var accentCenter = (rearTip + modelLength * 0.18f + frontTip - modelLength * 0.18f) / 2;
        var accentLength = modelLength * 0.64f;
        AddBox(positions, indices, primitives, -bodyWidth * 0.505f, bodyCenterY - bodyHeight * 0.05f, accentCenter, 0.026f, bodyHeight * 0.12f, accentLength, 3);
        AddBox(positions, indices, primitives, bodyWidth * 0.505f, bodyCenterY - bodyHeight * 0.05f, accentCenter, 0.026f, bodyHeight * 0.12f, accentLength, 3);

        var halfSpan = profile.Span * dimensionScale / 2;
        var wingY = bodyCenterY - bodyHeight * 0.42f;
        var wingThickness = level == AircraftMeshLevel.HighPrecision ? 0.075f : 0.065f;
        var wingRootX = bodyWidth * 0.38f;
        var wingRootLeadZ = profile.WingRootLead * dimensionScale;
        var wingRootTrailZ = profile.WingRootTrail * dimensionScale;
        var wingTipLeadZ = profile.WingTipLead * dimensionScale;
        var wingTipTrailZ = profile.WingTipTrail * dimensionScale;
        AddDetailedWing(positions, indices, primitives, 1, wingRootX, halfSpan, wingRootLeadZ, wingRootTrailZ, wingTipLeadZ, wingTipTrailZ, wingY, wingThickness, modelLength, profile.Wingtip);
        AddDetailedWing(positions, indices, primitives, -1, wingRootX, halfSpan, wingRootLeadZ, wingRootTrailZ, wingTipLeadZ, wingTipTrailZ, wingY, wingThickness, modelLength, profile.Wingtip);
        AddWingtipDetails(positions, indices, primitives, profile.Wingtip, halfSpan, wingY, wingTipLeadZ, wingTipTrailZ, modelLength);

        var tailHalfSpan = profile.TailSpan * dimensionScale / 2;
        var tailRootX = bodyWidth * 0.28f;
        var tailRootLeadZ = rearTip + modelLength * 0.14f;
        var tailRootTrailZ = rearTip + modelLength * 0.045f;
        var tailTipLeadZ = rearTip + modelLength * 0.095f;
        var tailTipTrailZ = rearTip + modelLength * 0.055f;
        var finHeight = Math.Clamp(profile.FinHeight * dimensionScale * 0.72f, bodyHeight * 1.15f, modelLength * 0.19f);
        var tailY = profile.TTail
            ? bodyCenterY + finHeight * 0.83f
            : bodyCenterY + bodyHeight * 0.08f;
        AddQuadPrism(positions, indices, primitives, tailRootX, tailRootLeadZ, tailHalfSpan, tailTipLeadZ, tailHalfSpan, tailTipTrailZ, tailRootX, tailRootTrailZ, tailY, wingThickness * 0.78f, 6);
        AddQuadPrism(positions, indices, primitives, -tailRootX, tailRootLeadZ, -tailHalfSpan, tailTipLeadZ, -tailHalfSpan, tailTipTrailZ, -tailRootX, tailRootTrailZ, tailY, wingThickness * 0.78f, 6);
        AddVerticalPolygonPrism(
            positions,
            indices,
            primitives,
            0,
            0.075f,
            [
                new(bodyCenterY + bodyHeight * 0.15f, rearTip + modelLength * 0.18f),
                new(bodyCenterY + finHeight * 0.48f, rearTip + modelLength * 0.145f),
                new(bodyCenterY + finHeight, rearTip + modelLength * 0.09f),
                new(bodyCenterY + finHeight * 0.88f, rearTip + modelLength * 0.025f),
                new(bodyCenterY + bodyHeight * 0.13f, rearTip + modelLength * 0.035f)
            ],
            2);

        if (profile.RearEngines)
        {
            AddRearEngines(positions, indices, primitives, profile, dimensionScale, bodyCenterY, bodyHeight, level);
        }
        else
        {
            AddUnderwingEngines(positions, indices, primitives, profile, dimensionScale, wingY, level);
        }

        AddBox(positions, indices, primitives, halfSpan, wingY + 0.04f, (wingTipLeadZ + wingTipTrailZ) / 2, 0.08f, 0.08f, 0.08f, 4);
        AddBox(positions, indices, primitives, -halfSpan, wingY + 0.04f, (wingTipLeadZ + wingTipTrailZ) / 2, 0.08f, 0.08f, 0.08f, 4);
        AddBox(positions, indices, primitives, 0, bodyCenterY - bodyHeight * 0.42f, frontTip - 0.08f, 0.08f, 0.08f, 0.08f, 4);
    }

    private static void AddAircraftWindowDetails(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        AircraftShapeProfile profile,
        float bodyWidth,
        float bodyHeight,
        float bodyCenterY,
        float cabinStart,
        float cabinEnd,
        float frontTip,
        float modelLength,
        AircraftMeshLevel level)
    {
        var primitive = BeginPrimitive(indices, primitives, 5);
        var windowCount = level == AircraftMeshLevel.Simple
            ? Math.Max((int)MathF.Ceiling(profile.CabinWindowCount / 2f), 1)
            : Math.Max(profile.CabinWindowCount, 1);
        var cabinLength = cabinEnd - cabinStart;
        var pitch = cabinLength / (windowCount + 1);
        var windowHeight = bodyHeight * profile.CabinWindowHeightRatio;
        var windowLength = Math.Clamp(pitch * 0.48f, modelLength * 0.0042f, modelLength * 0.0105f);
        var windowY = bodyCenterY + bodyHeight * 0.18f;
        var sideX = bodyWidth * 0.505f;
        var depth = Math.Max(bodyWidth * 0.008f, 0.004f);

        for (var i = 0; i < windowCount; i++)
        {
            if (ShouldLeaveCabinDoorGap(i, windowCount))
            {
                continue;
            }

            var z = cabinStart + pitch * (i + 1);
            AppendRoundedSideWindow(positions, indices, -sideX, windowY, z, depth, windowHeight, windowLength);
            AppendRoundedSideWindow(positions, indices, sideX, windowY, z, depth, windowHeight, windowLength);
        }

        AppendCockpitWindows(
            positions,
            indices,
            profile.CockpitWindows,
            bodyWidth,
            bodyHeight,
            bodyCenterY,
            frontTip,
            modelLength);

        primitive.IndexCount = indices.Count - primitive.StartIndex;
    }

    private static bool ShouldLeaveCabinDoorGap(int index, int count)
    {
        if (count < 24)
        {
            return false;
        }

        if (index == Math.Max(2, count / 3) || index == Math.Min(count - 3, count * 2 / 3))
        {
            return true;
        }

        return count >= 42 && index == count / 2;
    }

    private static void AppendCockpitWindows(
        List<float> positions,
        List<ushort> indices,
        CockpitWindowStyle style,
        float bodyWidth,
        float bodyHeight,
        float bodyCenterY,
        float frontTip,
        float modelLength)
    {
        var styleScale = style switch
        {
            CockpitWindowStyle.A350 => 1.14f,
            CockpitWindowStyle.Dreamliner => 1.06f,
            CockpitWindowStyle.BusinessJet => 0.90f,
            CockpitWindowStyle.Embraer => 0.94f,
            _ => 1
        };
        var forwardZ = frontTip - modelLength * 0.066f;
        var rearZ = frontTip - modelLength * (0.116f * styleScale);
        var rearY = bodyCenterY + bodyHeight * (style == CockpitWindowStyle.A350 ? 0.42f : 0.40f);
        var forwardY = bodyCenterY + bodyHeight * (style == CockpitWindowStyle.Dreamliner ? 0.29f : 0.31f);
        var centerGap = bodyWidth * 0.018f;
        var innerX = bodyWidth * 0.19f * styleScale;
        var outerX = bodyWidth * 0.42f * styleScale;
        var paneGap = bodyWidth * 0.014f;
        var sweep = modelLength * 0.010f;

        AppendSlopedCockpitWindowPanel(
            positions,
            indices,
            rearY,
            forwardY,
            rearZ,
            forwardZ,
            [
                new(-outerX, rearZ - sweep),
                new(-innerX - paneGap, rearZ),
                new(-innerX - paneGap, forwardZ + sweep * 0.20f),
                new(-outerX * 0.82f, forwardZ - sweep * 0.20f)
            ]);
        AppendSlopedCockpitWindowPanel(
            positions,
            indices,
            rearY,
            forwardY,
            rearZ,
            forwardZ,
            [
                new(-innerX, rearZ),
                new(-centerGap, rearZ + sweep),
                new(-centerGap, forwardZ),
                new(-innerX, forwardZ + sweep * 0.20f)
            ]);
        AppendSlopedCockpitWindowPanel(
            positions,
            indices,
            rearY,
            forwardY,
            rearZ,
            forwardZ,
            [
                new(centerGap, rearZ + sweep),
                new(innerX, rearZ),
                new(innerX, forwardZ + sweep * 0.20f),
                new(centerGap, forwardZ)
            ]);
        AppendSlopedCockpitWindowPanel(
            positions,
            indices,
            rearY,
            forwardY,
            rearZ,
            forwardZ,
            [
                new(innerX + paneGap, rearZ),
                new(outerX, rearZ - sweep),
                new(outerX * 0.82f, forwardZ - sweep * 0.20f),
                new(innerX + paneGap, forwardZ + sweep * 0.20f)
            ]);

        var sideWindowHeight = bodyHeight * (style == CockpitWindowStyle.BusinessJet ? 0.17f : 0.20f);
        var sideY = bodyCenterY + bodyHeight * 0.21f;
        var sideRearZ = rearZ - modelLength * 0.010f;
        var sideForwardZ = forwardZ - modelLength * 0.004f;
        var sideX = bodyWidth * 0.47f;
        foreach (var side in new[] { -1f, 1f })
        {
            AppendSideWindowPanel(
                positions,
                indices,
                side * sideX,
                [
                    new(sideY - sideWindowHeight * 0.45f, sideRearZ),
                    new(sideY + sideWindowHeight * 0.38f, sideRearZ + sweep * 0.25f),
                    new(sideY + sideWindowHeight * 0.50f, sideForwardZ),
                    new(sideY - sideWindowHeight * 0.30f, sideForwardZ + sweep * 0.18f)
                ]);
        }
    }

    private static void AppendRoundedSideWindow(
        List<float> positions,
        List<ushort> indices,
        float outerX,
        float centerY,
        float centerZ,
        float depth,
        float height,
        float length)
    {
        var startVertex = checked((ushort)(positions.Count / 3));
        var innerX = outerX - MathF.CopySign(depth, outerX);
        var y0 = centerY - height / 2;
        var y1 = centerY + height / 2;
        var z0 = centerZ - length / 2;
        var z1 = centerZ + length / 2;
        var corner = Math.Min(height, length) * 0.28f;
        Span<WindowPoint> points =
        [
            new(y0 + corner, z0),
            new(y1 - corner, z0),
            new(y1, z0 + corner),
            new(y1, z1 - corner),
            new(y1 - corner, z1),
            new(y0 + corner, z1),
            new(y0, z1 - corner),
            new(y0, z0 + corner)
        ];

        foreach (var x in new[] { outerX, innerX })
        {
            foreach (var point in points)
            {
                positions.AddRange([x, point.Y, point.Z]);
            }
        }

        for (var i = 1; i < points.Length - 1; i++)
        {
            indices.AddRange([
                startVertex,
                checked((ushort)(startVertex + i)),
                checked((ushort)(startVertex + i + 1))
            ]);
            indices.AddRange([
                checked((ushort)(startVertex + points.Length)),
                checked((ushort)(startVertex + points.Length + i + 1)),
                checked((ushort)(startVertex + points.Length + i))
            ]);
        }

        for (var i = 0; i < points.Length; i++)
        {
            var next = (i + 1) % points.Length;
            var outer0 = checked((ushort)(startVertex + i));
            var outer1 = checked((ushort)(startVertex + next));
            var inner0 = checked((ushort)(startVertex + points.Length + i));
            var inner1 = checked((ushort)(startVertex + points.Length + next));
            indices.AddRange([outer0, outer1, inner1, outer0, inner1, inner0]);
        }
    }

    private static void AppendSlopedCockpitWindowPanel(
        List<float> positions,
        List<ushort> indices,
        float rearY,
        float forwardY,
        float rearZ,
        float forwardZ,
        IReadOnlyList<HorizontalPoint> points)
    {
        var startVertex = checked((ushort)(positions.Count / 3));
        foreach (var point in points)
        {
            var t = Math.Clamp((point.Z - rearZ) / Math.Max(forwardZ - rearZ, 0.0001f), 0, 1);
            var y = rearY + (forwardY - rearY) * t;
            positions.AddRange([point.X, y, point.Z]);
        }

        for (var i = 1; i < points.Count - 1; i++)
        {
            indices.AddRange([
                startVertex,
                checked((ushort)(startVertex + i)),
                checked((ushort)(startVertex + i + 1))
            ]);
        }
    }

    private static void AppendSideWindowPanel(
        List<float> positions,
        List<ushort> indices,
        float x,
        IReadOnlyList<WindowPoint> points)
    {
        var startVertex = checked((ushort)(positions.Count / 3));
        foreach (var point in points)
        {
            positions.AddRange([x, point.Y, point.Z]);
        }

        for (var i = 1; i < points.Count - 1; i++)
        {
            indices.AddRange([
                startVertex,
                checked((ushort)(startVertex + i)),
                checked((ushort)(startVertex + i + 1))
            ]);
        }
    }

    private static void AddUnderwingEngines(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        AircraftShapeProfile profile,
        float dimensionScale,
        float wingY,
        AircraftMeshLevel level)
    {
        var engineX = profile.EngineLateral * dimensionScale;
        var engineCenterZ = profile.EngineLongitudinal * dimensionScale;
        var engineLength = profile.EngineLength * dimensionScale;
        var engineDiameter = profile.EngineRadius * 2 * dimensionScale;
        var engineY = wingY - engineDiameter * 0.48f;
        var rearZ = engineCenterZ - engineLength * 0.52f;
        var frontZ = engineCenterZ + engineLength * 0.48f;
        var segmentCount = level switch
        {
            AircraftMeshLevel.HighPrecision => 28,
            AircraftMeshLevel.Simple => 12,
            _ => 22
        };

        foreach (var side in new[] { -1f, 1f })
        {
            var x = side * engineX;
            AddEllipticPrism(positions, indices, primitives, x, engineY, rearZ, frontZ, engineDiameter, engineDiameter * 0.92f, 3, segmentCount);
            AddCone(positions, indices, primitives, x, engineY, rearZ, rearZ - engineLength * 0.12f, engineDiameter * 0.78f, engineDiameter * 0.72f, 3, segmentCount);
            AddCone(positions, indices, primitives, x, engineY, frontZ, frontZ + engineLength * 0.08f, engineDiameter * 0.86f, engineDiameter * 0.80f, 4, segmentCount);
            AddBox(positions, indices, primitives, x, wingY - engineDiameter * 0.10f, engineCenterZ, engineDiameter * 0.20f, engineDiameter * 0.55f, engineLength * 0.30f, 1);
        }
    }

    private static void AddRearEngines(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        AircraftShapeProfile profile,
        float dimensionScale,
        float bodyCenterY,
        float bodyHeight,
        AircraftMeshLevel level)
    {
        var engineX = profile.EngineLateral * dimensionScale;
        var engineCenterZ = profile.EngineLongitudinal * dimensionScale;
        var engineLength = profile.EngineLength * dimensionScale;
        var engineDiameter = profile.EngineRadius * 2 * dimensionScale;
        var engineY = bodyCenterY + bodyHeight * 0.02f;
        var rearZ = engineCenterZ - engineLength * 0.52f;
        var frontZ = engineCenterZ + engineLength * 0.48f;
        var segmentCount = level switch
        {
            AircraftMeshLevel.HighPrecision => 26,
            AircraftMeshLevel.Simple => 12,
            _ => 20
        };

        foreach (var side in new[] { -1f, 1f })
        {
            var x = side * engineX;
            AddEllipticPrism(positions, indices, primitives, x, engineY, rearZ, frontZ, engineDiameter, engineDiameter * 0.94f, 3, segmentCount);
            AddCone(positions, indices, primitives, x, engineY, rearZ, rearZ - engineLength * 0.10f, engineDiameter * 0.72f, engineDiameter * 0.68f, 3, segmentCount);
            AddBox(positions, indices, primitives, side * bodyHeight * 0.48f, engineY, engineCenterZ, Math.Abs(x - side * bodyHeight * 0.48f) * 1.8f, 0.08f, engineLength * 0.34f, 1);
        }
    }

    private static void AddDetailedWing(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        float side,
        float rootX,
        float halfSpan,
        float rootLeadZ,
        float rootTrailZ,
        float tipLeadZ,
        float tipTrailZ,
        float wingY,
        float wingThickness,
        float modelLength,
        WingtipStyle style)
    {
        var kinkRatio = style is WingtipStyle.Raked or WingtipStyle.Curved ? 0.52f : 0.46f;
        var outerRatio = 0.82f;
        var kinkX = rootX + (halfSpan - rootX) * kinkRatio;
        var outerX = rootX + (halfSpan - rootX) * outerRatio;
        var kinkLeadZ = rootLeadZ + (tipLeadZ - rootLeadZ) * kinkRatio + modelLength * 0.010f;
        var kinkTrailZ = rootTrailZ + (tipTrailZ - rootTrailZ) * kinkRatio - modelLength * 0.008f;
        var outerLeadZ = rootLeadZ + (tipLeadZ - rootLeadZ) * outerRatio;
        var outerTrailZ = rootTrailZ + (tipTrailZ - rootTrailZ) * outerRatio;
        if (style is WingtipStyle.Curved or WingtipStyle.Raked)
        {
            outerLeadZ += modelLength * 0.012f;
            outerTrailZ -= modelLength * 0.010f;
        }

        IReadOnlyList<HorizontalPoint> points = side > 0
            ? [
                new(rootX, rootLeadZ),
                new(kinkX, kinkLeadZ),
                new(outerX, outerLeadZ),
                new(halfSpan, tipLeadZ),
                new(halfSpan, tipTrailZ),
                new(outerX, outerTrailZ),
                new(kinkX, kinkTrailZ),
                new(rootX, rootTrailZ)
            ]
            : [
                new(-rootX, rootTrailZ),
                new(-kinkX, kinkTrailZ),
                new(-outerX, outerTrailZ),
                new(-halfSpan, tipTrailZ),
                new(-halfSpan, tipLeadZ),
                new(-outerX, outerLeadZ),
                new(-kinkX, kinkLeadZ),
                new(-rootX, rootLeadZ)
            ];

        AddHorizontalPolygonPrism(positions, indices, primitives, points, wingY, wingThickness, 1);
    }

    private static void AddWingtipDetails(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        WingtipStyle style,
        float halfSpan,
        float wingY,
        float tipLeadZ,
        float tipTrailZ,
        float modelLength)
    {
        if (style is WingtipStyle.Classic or WingtipStyle.Raked)
        {
            return;
        }

        var height = style switch
        {
            WingtipStyle.Fence => modelLength * 0.035f,
            WingtipStyle.Curved => modelLength * 0.060f,
            WingtipStyle.Split => modelLength * 0.070f,
            _ => modelLength * 0.052f
        };
        var centerZ = (tipLeadZ + tipTrailZ) / 2;
        foreach (var side in new[] { -1f, 1f })
        {
            AddVerticalTriPrism(
                positions,
                indices,
                primitives,
                side * halfSpan,
                0.055f,
                wingY,
                centerZ + modelLength * 0.025f,
                wingY + height,
                centerZ,
                wingY,
                centerZ - modelLength * 0.025f,
                1);
            if (style == WingtipStyle.Split)
            {
                AddVerticalTriPrism(
                    positions,
                    indices,
                    primitives,
                    side * halfSpan,
                    0.05f,
                    wingY,
                    centerZ + modelLength * 0.015f,
                    wingY - height * 0.55f,
                    centerZ,
                    wingY,
                    centerZ - modelLength * 0.018f,
                    1);
            }
        }
    }

    private static void BuildHighPrecisionGroundModel(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives)
    {
        const int bodySegments = 24;
        AddSectionedEllipticPrism(
            positions,
            indices,
            primitives,
            [
                new(0, 0.28f, -1.55f, 0.22f, 0.26f),
                new(0, 0.28f, -1.16f, 0.36f, 0.36f),
                new(0, 0.28f, 0.88f, 0.44f, 0.42f),
                new(0, 0.30f, 1.42f, 0.34f, 0.34f)
            ],
            0,
            bodySegments);
        AddCone(positions, indices, primitives, 0, 0.30f, 1.42f, 2.18f, 0.34f, 0.34f, 0, bodySegments);
        AddCone(positions, indices, primitives, 0, 0.28f, -1.55f, -1.82f, 0.22f, 0.26f, 0, 20);

        AddCabinWindows(positions, indices, primitives, 0.25f, 0.47f, -0.92f, 0.92f, 8, 0.035f, 0.04f, 0.10f, 3);
        AddBox(positions, indices, primitives, 0, 0.52f, 1.78f, 0.16f, 0.08f, 0.18f, 4);

        AddQuadPrism(positions, indices, primitives, 0.15f, 0.62f, 1.46f, 0.02f, 1.08f, -0.42f, 0.15f, -0.70f, 0.23f, 0.07f, 1);
        AddQuadPrism(positions, indices, primitives, -0.15f, 0.62f, -1.46f, 0.02f, -1.08f, -0.42f, -0.15f, -0.70f, 0.23f, 0.07f, 1);
        AddQuadPrism(positions, indices, primitives, 0.12f, -1.08f, 0.86f, -1.34f, 0.58f, -1.62f, 0.12f, -1.52f, 0.35f, 0.06f, 1);
        AddQuadPrism(positions, indices, primitives, -0.12f, -1.08f, -0.86f, -1.34f, -0.58f, -1.62f, -0.12f, -1.52f, 0.35f, 0.06f, 1);
        AddVerticalQuadPrism(positions, indices, primitives, 0, 0.10f, 0.42f, -1.10f, 1.12f, -1.34f, 0.95f, -1.70f, 0.44f, -1.58f, 2);

        AddBox(positions, indices, primitives, -0.38f, 0.03f, 0.78f, 0.12f, 0.08f, 0.14f, 3);
        AddBox(positions, indices, primitives, 0.38f, 0.03f, 0.78f, 0.12f, 0.08f, 0.14f, 3);
        AddBox(positions, indices, primitives, -0.18f, 0.03f, -1.18f, 0.10f, 0.08f, 0.12f, 3);
        AddBox(positions, indices, primitives, 0.18f, 0.03f, -1.18f, 0.10f, 0.08f, 0.12f, 3);
    }

    private static void BuildHighPrecisionAirModel(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives)
    {
        const int bodySegments = 32;
        AddSectionedEllipticPrism(
            positions,
            indices,
            primitives,
            [
                new(0, 0.35f, -3.84f, 0.28f, 0.34f),
                new(0, 0.35f, -3.40f, 0.44f, 0.50f),
                new(0, 0.34f, -2.50f, 0.58f, 0.63f),
                new(0, 0.34f, -0.50f, 0.64f, 0.70f),
                new(0, 0.34f, 1.85f, 0.62f, 0.68f),
                new(0, 0.37f, 2.95f, 0.54f, 0.60f),
                new(0, 0.40f, 3.45f, 0.38f, 0.42f)
            ],
            0,
            bodySegments);
        AddCone(positions, indices, primitives, 0, 0.40f, 3.45f, 4.58f, 0.38f, 0.42f, 0, bodySegments);
        AddCone(positions, indices, primitives, 0, 0.35f, -3.84f, -4.35f, 0.28f, 0.34f, 0, 28);

        AddCabinWindows(positions, indices, primitives, 0.36f, 0.55f, -2.62f, 2.32f, 18, 0.045f, 0.055f, 0.14f, 3);
        AddBox(positions, indices, primitives, -0.16f, 0.66f, 3.64f, 0.08f, 0.06f, 0.50f, 4);
        AddBox(positions, indices, primitives, 0.16f, 0.66f, 3.64f, 0.08f, 0.06f, 0.50f, 4);
        AddBox(positions, indices, primitives, 0, 0.72f, 3.92f, 0.20f, 0.07f, 0.34f, 4);

        AddQuadPrism(positions, indices, primitives, 0.28f, 0.92f, 5.55f, -0.48f, 4.14f, -1.18f, 0.34f, -0.72f, 0.22f, 0.075f, 1);
        AddQuadPrism(positions, indices, primitives, -0.28f, 0.92f, -5.55f, -0.48f, -4.14f, -1.18f, -0.34f, -0.72f, 0.22f, 0.075f, 1);
        AddQuadPrism(positions, indices, primitives, 0.24f, 0.72f, 3.18f, -0.02f, 3.02f, -0.48f, 0.24f, -0.48f, 0.27f, 0.045f, 4);
        AddQuadPrism(positions, indices, primitives, -0.24f, 0.72f, -3.18f, -0.02f, -3.02f, -0.48f, -0.24f, -0.48f, 0.27f, 0.045f, 4);
        AddVerticalTriPrism(positions, indices, primitives, 5.18f, 0.08f, 0.20f, -0.62f, 0.90f, -0.78f, 0.22f, -0.98f, 1);
        AddVerticalTriPrism(positions, indices, primitives, -5.18f, 0.08f, 0.20f, -0.62f, 0.90f, -0.78f, 0.22f, -0.98f, 1);

        AddEllipticPrism(positions, indices, primitives, -1.52f, -0.05f, -0.85f, 0.50f, 0.46f, 0.40f, 3, 20);
        AddEllipticPrism(positions, indices, primitives, 1.52f, -0.05f, -0.85f, 0.50f, 0.46f, 0.40f, 3, 20);
        AddCone(positions, indices, primitives, -1.52f, -0.05f, 0.50f, 0.66f, 0.40f, 0.34f, 4, 20);
        AddCone(positions, indices, primitives, 1.52f, -0.05f, 0.50f, 0.66f, 0.40f, 0.34f, 4, 20);
        AddCone(positions, indices, primitives, -1.52f, -0.05f, -0.85f, -1.00f, 0.34f, 0.30f, 3, 20);
        AddCone(positions, indices, primitives, 1.52f, -0.05f, -0.85f, -1.00f, 0.34f, 0.30f, 3, 20);
        AddBox(positions, indices, primitives, -1.52f, 0.18f, -0.24f, 0.16f, 0.20f, 0.46f, 1);
        AddBox(positions, indices, primitives, 1.52f, 0.18f, -0.24f, 0.16f, 0.20f, 0.46f, 1);

        AddQuadPrism(positions, indices, primitives, 0.16f, -3.10f, 1.88f, -3.46f, 1.36f, -3.92f, 0.16f, -3.72f, 0.43f, 0.07f, 1);
        AddQuadPrism(positions, indices, primitives, -0.16f, -3.10f, -1.88f, -3.46f, -1.36f, -3.92f, -0.16f, -3.72f, 0.43f, 0.07f, 1);
        AddVerticalQuadPrism(positions, indices, primitives, 0, 0.16f, 0.52f, -3.35f, 1.74f, -3.58f, 1.54f, -4.08f, 0.58f, -3.96f, 2);
        AddBox(positions, indices, primitives, 0, 0.60f, -3.56f, 0.08f, 0.08f, 1.06f, 3);

        AddBox(positions, indices, primitives, 0, 0.83f, 0.20f, 0.10f, 0.08f, 0.10f, 4);
        AddBox(positions, indices, primitives, 0, 0.17f, 4.50f, 0.08f, 0.08f, 0.08f, 4);
    }

    private static void AddCabinWindows(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        float sideX,
        float y,
        float zStart,
        float zEnd,
        int count,
        float sx,
        float sy,
        float sz,
        int materialIndex)
    {
        if (count <= 0)
        {
            return;
        }

        for (var i = 0; i < count; i++)
        {
            var t = count == 1 ? 0.5f : i / (float)(count - 1);
            var z = zStart + (zEnd - zStart) * t;
            AddBox(positions, indices, primitives, -sideX, y, z, sx, sy, sz, materialIndex);
            AddBox(positions, indices, primitives, sideX, y, z, sx, sy, sz, materialIndex);
        }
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

    private static void AddSectionedEllipticPrism(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        IReadOnlyList<FuselageSection> sections,
        int materialIndex,
        int segmentCount = 24)
    {
        if (sections.Count < 2)
        {
            return;
        }

        var primitive = BeginPrimitive(indices, primitives, materialIndex);
        var startVertex = checked((ushort)(positions.Count / 3));

        foreach (var section in sections)
        {
            var rx = section.Sx / 2;
            var ry = section.Sy / 2;
            for (var i = 0; i < segmentCount; i++)
            {
                var angle = Math.Tau * i / segmentCount;
                positions.Add(section.Cx + (float)Math.Cos(angle) * rx);
                positions.Add(section.Cy + (float)Math.Sin(angle) * ry);
                positions.Add(section.Z);
            }
        }

        for (var ring = 0; ring < sections.Count - 1; ring++)
        {
            var ringStart = checked((ushort)(startVertex + ring * segmentCount));
            var nextRingStart = checked((ushort)(startVertex + (ring + 1) * segmentCount));
            for (var i = 0; i < segmentCount; i++)
            {
                var next = (i + 1) % segmentCount;
                var b0 = checked((ushort)(ringStart + i));
                var b1 = checked((ushort)(ringStart + next));
                var f0 = checked((ushort)(nextRingStart + i));
                var f1 = checked((ushort)(nextRingStart + next));
                indices.AddRange([b0, b1, f1, b0, f1, f0]);
            }
        }

        var first = sections[0];
        var last = sections[^1];
        var firstCenter = checked((ushort)(startVertex + sections.Count * segmentCount));
        var lastCenter = checked((ushort)(firstCenter + 1));
        positions.AddRange([first.Cx, first.Cy, first.Z, last.Cx, last.Cy, last.Z]);

        var lastRingStart = checked((ushort)(startVertex + (sections.Count - 1) * segmentCount));
        for (var i = 0; i < segmentCount; i++)
        {
            var next = (i + 1) % segmentCount;
            var b0 = checked((ushort)(startVertex + i));
            var b1 = checked((ushort)(startVertex + next));
            var f0 = checked((ushort)(lastRingStart + i));
            var f1 = checked((ushort)(lastRingStart + next));
            indices.AddRange([firstCenter, b0, b1]);
            indices.AddRange([lastCenter, f1, f0]);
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

    private static void AddHorizontalPolygonPrism(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        IReadOnlyList<HorizontalPoint> points,
        float cy,
        float sy,
        int materialIndex)
    {
        if (points.Count < 3)
        {
            return;
        }

        var primitive = BeginPrimitive(indices, primitives, materialIndex);
        var startVertex = checked((ushort)(positions.Count / 3));
        var y0 = cy - sy / 2;
        var y1 = cy + sy / 2;

        foreach (var y in new[] { y0, y1 })
        {
            foreach (var point in points)
            {
                positions.AddRange([point.X, y, point.Z]);
            }
        }

        for (var i = 1; i < points.Count - 1; i++)
        {
            indices.AddRange([
                startVertex,
                checked((ushort)(startVertex + i)),
                checked((ushort)(startVertex + i + 1))
            ]);
            indices.AddRange([
                checked((ushort)(startVertex + points.Count)),
                checked((ushort)(startVertex + points.Count + i + 1)),
                checked((ushort)(startVertex + points.Count + i))
            ]);
        }

        for (var i = 0; i < points.Count; i++)
        {
            var next = (i + 1) % points.Count;
            var bottom0 = checked((ushort)(startVertex + i));
            var bottom1 = checked((ushort)(startVertex + next));
            var top0 = checked((ushort)(startVertex + points.Count + i));
            var top1 = checked((ushort)(startVertex + points.Count + next));
            indices.AddRange([bottom0, bottom1, top1, bottom0, top1, top0]);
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

    private static void AddVerticalQuadPrism(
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
        float y3,
        float z3,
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
            x0, y3, z3,
            x1, y0, z0,
            x1, y1, z1,
            x1, y2, z2,
            x1, y3, z3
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

    private static void AddVerticalPolygonPrism(
        List<float> positions,
        List<ushort> indices,
        List<MeshPrimitive> primitives,
        float cx,
        float sx,
        IReadOnlyList<WindowPoint> points,
        int materialIndex)
    {
        if (points.Count < 3)
        {
            return;
        }

        var primitive = BeginPrimitive(indices, primitives, materialIndex);
        var startVertex = checked((ushort)(positions.Count / 3));
        var x0 = cx - sx / 2;
        var x1 = cx + sx / 2;

        foreach (var x in new[] { x0, x1 })
        {
            foreach (var point in points)
            {
                positions.AddRange([x, point.Y, point.Z]);
            }
        }

        for (var i = 1; i < points.Count - 1; i++)
        {
            indices.AddRange([
                startVertex,
                checked((ushort)(startVertex + i)),
                checked((ushort)(startVertex + i + 1))
            ]);
            indices.AddRange([
                checked((ushort)(startVertex + points.Count)),
                checked((ushort)(startVertex + points.Count + i + 1)),
                checked((ushort)(startVertex + points.Count + i))
            ]);
        }

        for (var i = 0; i < points.Count; i++)
        {
            var next = (i + 1) % points.Count;
            var left0 = checked((ushort)(startVertex + i));
            var left1 = checked((ushort)(startVertex + next));
            var right0 = checked((ushort)(startVertex + points.Count + i));
            var right1 = checked((ushort)(startVertex + points.Count + next));
            indices.AddRange([left0, left1, right1, left0, right1, right0]);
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

    private static List<float> CalculateVertexNormals(List<float> positions, List<ushort> indices)
    {
        var normals = new float[positions.Count];
        for (var i = 0; i + 2 < indices.Count; i += 3)
        {
            var index0 = indices[i] * 3;
            var index1 = indices[i + 1] * 3;
            var index2 = indices[i + 2] * 3;
            var edge1X = positions[index1] - positions[index0];
            var edge1Y = positions[index1 + 1] - positions[index0 + 1];
            var edge1Z = positions[index1 + 2] - positions[index0 + 2];
            var edge2X = positions[index2] - positions[index0];
            var edge2Y = positions[index2 + 1] - positions[index0 + 1];
            var edge2Z = positions[index2 + 2] - positions[index0 + 2];
            var normalX = edge1Y * edge2Z - edge1Z * edge2Y;
            var normalY = edge1Z * edge2X - edge1X * edge2Z;
            var normalZ = edge1X * edge2Y - edge1Y * edge2X;

            foreach (var index in new[] { index0, index1, index2 })
            {
                normals[index] += normalX;
                normals[index + 1] += normalY;
                normals[index + 2] += normalZ;
            }
        }

        for (var i = 0; i < normals.Length; i += 3)
        {
            var length = MathF.Sqrt(
                normals[i] * normals[i]
                + normals[i + 1] * normals[i + 1]
                + normals[i + 2] * normals[i + 2]);
            if (length <= 0.000001f)
            {
                normals[i + 1] = 1;
                continue;
            }

            normals[i] /= length;
            normals[i + 1] /= length;
            normals[i + 2] /= length;
        }

        return [.. normals];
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

    private readonly record struct FuselageSection(float Cx, float Cy, float Z, float Sx, float Sy);

    private readonly record struct HorizontalPoint(float X, float Z);

    private readonly record struct WindowPoint(float Y, float Z);

    private readonly record struct AircraftShapeProfile(
        float Length,
        float Span,
        float Diameter,
        float WingRootLead,
        float WingRootTrail,
        float WingTipLead,
        float WingTipTrail,
        float TailSpan,
        float FinHeight,
        float EngineLongitudinal,
        float EngineLateral,
        float EngineRadius,
        float EngineLength,
        WingtipStyle Wingtip,
        bool RearEngines = false,
        bool TTail = false,
        float CabinWindowHeightRatio = 0.064f,
        int CabinWindowCount = 30,
        CockpitWindowStyle CockpitWindows = CockpitWindowStyle.Boeing,
        float NoseRoundness = 0.55f);

    private enum CockpitWindowStyle
    {
        Boeing,
        Dreamliner,
        Airbus,
        A350,
        Embraer,
        BusinessJet
    }

    private enum WingtipStyle
    {
        Classic,
        Blended,
        Split,
        Fence,
        Sharklet,
        SmallWinglet,
        Curved,
        Raked
    }
}

public sealed record AircraftAviationLightLayout(
    string ShapeKey,
    double WingtipForwardRatio,
    double WingtipHalfSpanRatio,
    double BeaconForwardRatio,
    double FuselageHalfHeightRatio);
