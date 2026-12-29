using System.Text.Json;
using CommonGeoRenderer.Native;

namespace Win_JapanMap;

internal static partial class CityTiles
{
    // PLATEAU 3D Tiles 1.1 (Taito LOD1) uses a single translated Draco mesh
    // instead of the B3DM wrapper, CESIUM_RTC center and _BATCHID attribute.
    private static SceneryMesh? DecodeGlb(byte[] data, string id, bool doubleHeight)
    {
        if (data.Length < 28 || !data.AsSpan(0, 4).SequenceEqual("glTF"u8)
            || BitConverter.ToInt32(data, 4) != 2 || BitConverter.ToInt32(data, 8) != data.Length
            || !data.AsSpan(16, 4).SequenceEqual("JSON"u8)) return null;
        int jsonLength = BitConverter.ToInt32(data, 12);
        if (jsonLength <= 0 || jsonLength > data.Length - 28
            || !data.AsSpan(24 + jsonLength, 4).SequenceEqual("BIN\0"u8)
            || BitConverter.ToInt32(data, 20 + jsonLength) != data.Length - 28 - jsonLength) return null;

        using var doc = JsonDocument.Parse(data.AsMemory(20, jsonLength));
        var root = doc.RootElement;
        var nodes = root.GetProperty("nodes");
        var meshes = root.GetProperty("meshes");
        if (nodes.GetArrayLength() != 1 || meshes.GetArrayLength() != 1) return null;
        var node = nodes[0];
        if (node.GetProperty("mesh").GetInt32() != 0 || node.TryGetProperty("matrix", out _)
            || node.TryGetProperty("rotation", out _) || node.TryGetProperty("scale", out _)
            || !node.TryGetProperty("translation", out var translation) || translation.GetArrayLength() != 3)
            return null;

        var primitives = meshes[0].GetProperty("primitives");
        if (primitives.GetArrayLength() != 1) return null;
        var primitive = primitives[0];
        if ((primitive.TryGetProperty("mode", out var mode) && mode.GetInt32() != 4)
            || !primitive.TryGetProperty("extensions", out var extensions)
            || !extensions.TryGetProperty("KHR_draco_mesh_compression", out var draco)
            || !draco.GetProperty("attributes").TryGetProperty("_FEATURE_ID_0", out _)) return null;

        // The node translation is in glTF Y-up coordinates, just like the
        // Draco positions. Convert it to ECEF before constructing the ENU frame.
        double x = translation[0].GetDouble(), y = -translation[2].GetDouble(), z = translation[1].GetDouble();
        return DecodeDraco(data, id, doubleHeight, 0, root, x, y, z, "_FEATURE_ID_0");
    }
}
