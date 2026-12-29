using System.Numerics;
using CommonGeoRenderer.Native;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    // The previous T3 GLB used a rectangular parking block and five dark
    // bands. Only the eight x/y corner combinations of these shells qualify.
    // In particular, preserve the bridge to P5 which projects into this box.
    internal static SceneryMesh FitGardenParking(SceneryMesh mesh)
    {
        bool OldCorner(uint index)
        {
            var v = mesh.Vertices[2 * index];
            float x = MathF.Abs(C * v.X + S * v.Y + 1336);
            if (x is < 48.96f or > 50.04f) return false;
            float y = MathF.Abs(C * v.Y - S * v.X + 83);
            return (MathF.Abs(x - 49) < .04f && MathF.Abs(y - 81.5f) < .04f)
                || (MathF.Abs(x - 50) < .04f && MathF.Abs(y - 82.5f) < .04f);
        }
        var indices = new uint[mesh.Indices.Length];
        var groups = new SceneryGroup[mesh.Groups.Length];
        int at = 0;
        for (int group = 0; group < groups.Length; group++)
        {
            var src = mesh.Groups[group];
            int start = at;
            for (int j = src.First; j < src.First + src.Count; j += 3)
            {
                uint a = mesh.Indices[j], b = mesh.Indices[j + 1], c = mesh.Indices[j + 2];
                if (OldCorner(a) && OldCorner(b) && OldCorner(c)) continue;
                indices[at++] = a;
                indices[at++] = b;
                indices[at++] = c;
            }
            groups[group] = src with { First = start, Count = at - start };
        }
        Array.Resize(ref indices, at);
        return mesh with { Indices = indices, Groups = groups };
    }

    private sealed partial class Model
    {
        private const float P5Deck = 30.4f;

        private void GardenParking()
        {
            // P5. The long radius and the rounded end lobes are distinct.
            // Every level follows the edge, even around the oblique end bays.
            ReadOnlySpan<Vector2> edge = [
                new(-1388,-29), new(-1387,-18), new(-1383,-9), new(-1376,-1), new(-1365,3),
                new(-1353,2), new(-1344,-2), new(-1336,-9), new(-1327,-19), new(-1318,-32),
                new(-1308,-51), new(-1294,-82), new(-1289,-105), new(-1286,-126),
                new(-1286,-139), new(-1288,-148), new(-1292,-156), new(-1298,-162),
                new(-1309,-165), new(-1319,-165), new(-1331,-160), new(-1340,-153),
                new(-1356,-129), new(-1371,-102), new(-1383,-72), new(-1387,-43)];
            Vector2 center = new(-1337, -81);
            GardenSlab(center, edge, -.42f, P5Deck, 0x272e35, 0x777e80);
            var a = edge[^1];
            for (int i = 0; i < edge.Length; i++)
            {
                var b = edge[i];
                var normal = Left(Vector2.Normalize(b - a));
                var p = a + normal * .12f;
                var q = b + normal * .12f;
                for (int deck = 0; deck < 9; deck++)
                {
                    float z = deck * P5Deck / 9;
                    Wall(q, p, z, z + 1.48f, deck == 0 ? Steel : Limestone);
                    Wall(q + .025f * normal, p + .025f * normal, z + 1.48f, z + 1.62f, Silver);
                    int bulbs = (i + deck * 3) % 5 == 0 ? 0x46443c : 0x262e32;
                    Wall(q, p, z + 1.62f, z + 3.35f, 0x5b737e, bulbs, Panel.Glass);
                }
                int count = (int)MathF.Ceiling(Vector2.Distance(a, b) / 5.6f);
                for (int j = 0; j < count; ++j)
                {
                    var pier = Vector2.Lerp(p, q, (float)j / count);
                    Box(pier.X, pier.Y, .48f, .48f, 0, P5Deck, Silver);
                }
                Strip(a, b, .69f, P5Deck, .84f, Pearl);
                Wall(b, a, P5Deck + .84f, 32.98f, Steel, panel: Panel.Vent);
                Strip(a, b, .71f, 32.98f, .16f, Pearl);
                a = b;
            }
            var up = Vector2.Normalize(new Vector2(-.38f, .92f));
            var across = -Left(up);
            Vector2 At(float x, float y) => center + across * x + up * y;
            // Roof parking and parallel covered walkways, aligned to the oval.
            foreach (int y in new[] { -36, -26, -11, 3, 15, 29, 39, 53, 63 })
            {
                int n = Math.Abs(y) > 50 ? 8 : Math.Abs(y) > 30 ? 10 : 11;
                for (int i = -n; i <= n; ++i)
                {
                    float x = i * 2.62f;
                    var p = At(x, y);
                    var q = At(x, y + (y < 0 || y is 15 or 29 ? -5.12f : 5.12f));
                    GardenPaint(p, q, .14f, P5Deck + .04f, Pearl);
                    if (i == n || (i * i + y * 5 + i * 3) % 7 is not (0 or 1 or -1)) continue;
                    var m = (p + q) / 2 + across * 1.31f;
                    GardenCar(m, i % 2 == 0 ? up : -up, P5Deck, i + y);
                }
            }
            foreach (int y in new[] { -20, 20 })
            {
                Strip(At(-23, y), At(23, y), 4.95f, P5Deck, .34f, Pearl, roof: Panel.Roof);
                Strip(At(-23, y), At(23, y), 1.8f, P5Deck + .34f, .11f, Steel);
            }
            Strip(At(-19, -57), At(19, -57), 19.4f, P5Deck, 2.41f, Silver, walls: Panel.Steel, roof: Panel.Roof);
            Strip(At(36, -12), At(36, 37), 6.16f, P5Deck, 3.24f, Silver, walls: Panel.Glass);
            Strip(At(36, 2), At(36, 16), 7.75f, 33.64f, 2.86f, Zinc, walls: Panel.Vent);
            // A recessed lift hall joins the end of the original 2F walkway.
            Strip(new(-1303, -32), new(-1314, -49), 11.2f, 6.68f, 7.94f, Zinc, walls: Panel.Curtain);
            GardenPanel(new(-1313, -40), across, "P5", 27.2f, 3.65f, 0x16487f);
            GardenPanel(new(-1369.6f, -103.8f), -across, "P5", 27.2f, 3.65f, 0x16487f);
            GardenKerbs();
        }
    }
}
