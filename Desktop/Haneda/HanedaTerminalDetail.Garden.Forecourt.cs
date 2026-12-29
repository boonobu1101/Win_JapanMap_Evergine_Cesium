using System.Numerics;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        private void GardenKerbs()
        {
            // T3 taxis and buses use 1F; the gallery between T3 and P5 runs
            // above the vehicle lanes, unlike the departure roads at T1/T2.
            ReadOnlySpan<Vector2> busLoop = [
                new(-1364, 288), new(-1308, 286), new(-1286, 271), new(-1275, 250),
                new(-1275, 70), new(-1275, -58), new(-1262, -101), new(-1257, -133),
                new(-1264, -160), new(-1274, -178), new(-1291, -189), new(-1324, -191),
                new(-1345, -180), new(-1373, -136), new(-1399, -98)];
            ReadOnlySpan<Vector2> taxis = [
                new(-1364, 299), new(-1298, 300), new(-1266, 294), new(-1246, 283), new(-1234, 264),
                new(-1228, 243), new(-1223, 216), new(-1220, 51), new(-1221, -50), new(-1225, -107),
                new(-1228, -191), new(-1236, -228), new(-1248, -251), new(-1267, -266), new(-1292, -270),
                new(-1313, -261), new(-1324, -250), new(-1361, -193), new(-1381, -152),
                new(-1399, -98), new(-1410, -57), new(-1418, -21), new(-1422, 26), new(-1423, 193)];
            ReadOnlySpan<Vector2> p5Exit = [
                new(-1315, -28), new(-1327, -2), new(-1330, 9), new(-1330, 54), new(-1338, 66),
                new(-1348, 72), new(-1379, 74), new(-1423, 75)];
            ReadOnlySpan<Vector2> inner = [
                new(-1300, 297), new(-1279, 282), new(-1265, 260), new(-1257, 226), new(-1254, 136),
                new(-1256, 18), new(-1257, -47), new(-1240, -84), new(-1226, -136)];
            GardenRoad(busLoop, 7.55f, .17f);
            GardenRoad(taxis, 8.91f, .19f);
            GardenRoad(p5Exit, 5.71f, .21f);
            GardenRoad(inner, 6.4f, .18f);
            Box(-1237, 102, 25.5f, 177, -.35f, .49f, GardenCurb, 0x1e1812, roof: Panel.Blocks);
            Box(-1264, 100, 9.5f, 177, -.32f, .61f, GardenCurb, 0x1e1812, roof: Panel.Blocks);
            Box(-1226, 100, 4.31f, 177, .14f, .2f, Zinc);
            Box(-1234, 100, 11.03f, 177, .14f, .06f, GardenPaving, 0x0e0d0c, roof: Panel.Tarmac);
            // The original two glazed galleries have windows from 7 to 13 m.
            // Add their outside mullions, edge beams and lit soffits.
            foreach (float x in new[] { -1265f, -1226f })
            {
                Box(x, 99, 12.22f, 158, 13.76f, .16f, Silver, roof: Panel.Roof);
                foreach (int side in new[] { -1, 1 })
                {
                    float edge = x + 5.6f * side;
                    Box(edge, 99, .6f, 158, 6.84f, .56f, Silver);
                    Box(edge, 99, .47f, 158, 12.7f, .38f, Pearl);
                    for (int n = 0; n <= 24; n++)
                    {
                        float y = 20.4f + n * 6.55f;
                        var face = new Vector2(edge + side * .13f, y);
                        Wall(face - Y * .11f, face + Y * .11f, 7.4f, 12.7f, Silver);
                        if (n % 3 == 1) Box(edge, y, .33f, 4.8f, 6.73f, .12f, Pearl, Warm);
                    }
                }
            }
            for (int i = 0; i < 11; i++)
            {
                float y = 25 + 14.3f * i;
                Box(-1266, y, 3.1f, 2.8f, .29f, 6.49f, Silver);
                Box(-1266, y, 8.3f, 2.92f, 6.33f, .44f, Silver);
                Box(-1266, y - 2.5f, 2.12f, 1.22f, .29f, .51f, Slate);
                Box(-1268.71f, y, .19f, 4.45f, 6.77f, .16f, Pearl, Warm);
                GardenPanel(new(-1267.78f, y), -X, (11 - i).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    3.47f, 1.49f, 0x27747e);
                if (i is 1 or 5 or 8) GardenCoach(new(-1271.24f, y), -Y, i == 1 ? 0x276cb4 : 0xea8132);
                GardenPaint(new(-1234, y - 3.2f), new(-1234, y + 3.2f), .15f, .24f, Pearl);
                GardenPaint(new(-1238.86f, y - 7), new(-1238.86f, y + 7), .16f, .24f, Silver);
                if (i == 2 || i == 9)
                {
                    Box(-1227.82f, y, .31f, .3f, .31f, 6.63f, Steel);
                    GardenPanel(new(-1228.16f, y), -X, "21", 3.79f, 1.42f, 0x244b75);
                    for (int j = 0; j < 8; ++j)
                    {
                        float x = -1238.02f + j * 1.22f;
                        GardenPaint(new(x, y + 4.71f), new(x, y + 7.29f), .66f, .25f, Pearl);
                    }
                }
            }
            // A short public ramp approaches P5's southeast end. Vertical
            // clearances remain below the existing passenger gallery.
            ReadOnlySpan<Vector3> ramp = [
                new(-1333, -186, .22f), new(-1315, -181, .6f), new(-1296, -172, 1.7f),
                new(-1284, -157, 2.62f), new(-1279, -141, 3.36f), new(-1281, -112, 4.5f),
                new(-1287, -87, 5.5f), new(-1294, -65, 6.14f), new(-1311, -39, 6.5f)];
            for (int i = 1; i < ramp.Length; i++)
            {
                var a = ramp[i - 1];
                var b = ramp[i];
                var dir = Vector2.Normalize(new Vector2(b.X - a.X, b.Y - a.Y));
                var n = new Vector3(Left(dir), 0);
                Beam(a - Up * .51f, b - Up * .51f, 6.15f, .51f, GardenPaving);
                Beam(a, b, .13f, .04f, Pearl);
                foreach (int sign in new[] { -1, 1 })
                {
                    var off = n * (sign * 3);
                    Beam(a + off, b + off, .31f, .98f, Zinc);
                }
                if (i > 2) Drum(new(b.X, b.Y), .89f, -.28f, b.Z, Silver, 8);
            }
        }

        private void GardenRoad(ReadOnlySpan<Vector2> points, float width, float z)
        {
            // Share corner points between adjacent segments. Flat paint can
            // then follow the turning radius without gaps or a second mesh.
            var edge = Left(Vector2.Normalize(points[1] - points[0]));
            var p = points[0];
            for (int i = 1; i < points.Length; i++)
            {
                var q = points[i];
                var n = Left(Vector2.Normalize(q - p));
                var next = i + 1 < points.Length ? Left(Vector2.Normalize(points[i + 1] - q)) : n;
                var join = (n + next) / (1 + Vector2.Dot(n, next));
                float radius = width / 2;
                Face(new(p - edge * radius, z), new(q - join * radius, z),
                    new(q + join * radius, z), new(p + edge * radius, z), GardenPaving, 0x0a0908, Panel.Tarmac);
                foreach (int side in new[] { -1, 1 })
                {
                    float offset = (radius - .34f) * side;
                    GardenPaint(p + edge * offset, q + join * offset, .14f, z + .04f, Pearl);
                }
                float length = Vector2.Distance(p, q);
                for (int k = 1; k * 8 < length; k++)
                    GardenPaint(Vector2.Lerp(p, q, (k * 8 - 4) / length), Vector2.Lerp(p, q, k * 8 / length),
                        .14f, z + .04f, Silver);
                p = q;
                edge = join;
            }
        }
    }
}
