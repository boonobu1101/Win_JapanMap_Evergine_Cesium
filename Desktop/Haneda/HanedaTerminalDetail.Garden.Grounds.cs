using System.Numerics;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        private void GardenGrounds()
        {
            // River embankment, roadside planting and the taxi/bus forecourt
            // cover the old imagery only inside the developed precinct.
            GardenSlab(new(-1360, 28), [new(-1323, -240), new(-1269, -269), new(-1214, -195),
                new(-1207, 233), new(-1289, 295), new(-1394, 289), new(-1500, 213),
                new(-1571, 169), new(-1496, 16), new(-1422, -129)], -.49f, .06f, Steel, 0x92948c);
            GardenSlab(new(-1342, 54), [new(-1390, -17), new(-1380, 11), new(-1351, 17),
                new(-1317, 6), new(-1304, 45), new(-1337, 88), new(-1373, 81), new(-1414, 61)],
                -.35f, .1f, 0x627a48, 0x718553);
            GardenSlab(new(-1491, 24), [new(-1588, 198), new(-1627, 175), new(-1532, 26),
                new(-1463, -109), new(-1358, -274), new(-1311, -254), new(-1429, -44),
                new(-1478, 48), new(-1564, 182)], -.52f, .09f, Steel, 0x7c875b);
            // A row of stopping bays and a turning circle in front of the hotel.
            var n = Left(Vector2.Normalize(RiverKnee - PremierTip));
            Strip(PremierTip + 4.2f * n, RiverKnee + 4.2f * n, 9.18f, -.32f, .47f,
                GardenCurb, 0x141210, roof: Panel.Blocks);
            Strip(PremierTip + 15 * n, RiverKnee + 15 * n, 12.4f, -.31f, .49f,
                GardenPaving, 0x0a0908, roof: Panel.Tarmac);
            for (int i = 0; i < 15; i++)
            {
                float t = .06f + i * .033f;
                var p = Vector2.Lerp(PremierTip, RiverKnee, t) + n * 2.41f;
                GardenPaint(p, p + n * 5.15f, .14f, .19f, Pearl);
                if (i % 4 == 2)
                    GardenCar(Vector2.Lerp(PremierTip, RiverKnee, t + .0165f) + n * 4.86f, n, .15f, i);
            }
            ReadOnlySpan<Vector2> service = [new(-1410, -58), new(-1416, -67), new(-1428, -73),
                new(-1442, -71), new(-1451, -60), new(-1471, -17), new(-1483, 8), new(-1495, 39),
                new(-1561, 136), new(-1584, 172), new(-1591, 189), new(-1585, 202), new(-1573, 205)];
            GardenRoad(service, 6.73f, .23f);
            GardenRoad([new(-1573, 205), new(-1556, 215), new(-1501, 220), new(-1489, 218),
                new(-1436, 177), new(-1423, 154)], 6.7f, .22f);
            GardenSlab(new(-1542, 244), [new(-1622, 216), new(-1592, 186), new(-1523, 148),
                new(-1479, 204), new(-1421, 149), new(-1409, 270), new(-1548, 305), new(-1621, 298)],
                -.6f, .095f, Steel, 0x93968a);
            GardenSlab(new(-1569, 251), [new(-1608, 232), new(-1556, 215), new(-1509, 217),
                new(-1512, 231), new(-1576, 286), new(-1616, 286)], -.48f, .14f, Steel, GardenPaving);
            for (int row = 0; row < 3; row++)
            {
                float y = 232 + 18 * row;
                for (int i = 0; i < 31 - 7 * row; i++)
                {
                    float x = -1607 + 2.64f * i;
                    GardenPaint(new(x, y), new(x, y + 5.2f), .12f, .18f, Silver);
                    GardenPaint(new(x, y + 6), new(x, y + 11.2f), .12f, .18f, Silver);
                    if (i % 5 == 3) GardenCar(new(x + 1.32f, y + 2.6f), Y, .14f, i);
                }
                GardenLamp(new(-1611, y), X);
            }
            GardenRoad([new(-1423, 193), new(-1423, 204), new(-1414, 212), new(-1398, 216),
                new(-1380, 212), new(-1275, 212)], 7.8f, .215f);
            GardenShore();
            GardenLandscape();
        }

        private void GardenShore()
        {
            ReadOnlySpan<Vector2> seaward = [
                new(-1352, -270), new(-1412, -172), new(-1459, -96), new(-1491, -39),
                new(-1521, 19), new(-1545, 61), new(-1579, 113), new(-1630, 192), new(-1664, 243),
                new(-1682, 273), new(-1751, 379)];
            ReadOnlySpan<Vector2> landward = [
                new(-1339, -259), new(-1393, -187), new(-1433, -117), new(-1459, -77),
                new(-1486, -3), new(-1522, 54), new(-1597, 179), new(-1623, 222), new(-1640, 257),
                new(-1663, 282), new(-1667, 287), new(-1727, 380)];
            GardenRoad(seaward, 8.1f, .2f);
            GardenRoad(landward, 8.2f, .21f);
            GardenRoad([new(-1682, 273), new(-1667, 287), new(-1621, 318), new(-1577, 346),
                new(-1534, 361), new(-1473, 364), new(-1318, 365)], 8.21f, .24f);
            GardenRoad([new(-1663, 282), new(-1606, 318), new(-1564, 342),
                new(-1495, 356), new(-1335, 356), new(-1228, 354)], 7.64f, .23f);

            // Soramunade Haneda: terracotta cycle path, pavement and river wall.
            for (int i = 1; i < seaward.Length; i++)
            {
                var p = seaward[i - 1];
                var q = seaward[i];
                var dir = Vector2.Normalize(q - p);
                var outwards = Left(dir);
                void Ribbon(float offset, float width, float z, float h, int color) =>
                    Strip(p - .74f * dir + outwards * offset, q + .74f * dir + outwards * offset, width, z, h, color);
                Ribbon(13.4f, 18.4f, -.37f, .48f, 0x80885b);
                Ribbon(7.77f, 2.96f, -.43f, .61f, 0xa4695c);
                Ribbon(11.85f, 4.8f, -.47f, .67f, 0xbfb7a8);
                Ribbon(20.15f, 7.3f, -.68f, .9f, 0x9c9c97);
                Ribbon(23.14f, .68f, .22f, .79f, Silver);
                Ribbon(17.49f, .34f, .22f, .43f, Slate);
                Ribbon(4.69f, .6f, .09f, .24f, Silver);
                Ribbon(4.69f, .21f, .83f, .14f, Zinc);
                for (float t = 1; t < Vector2.Distance(p, q); t += 7.2f)
                {
                    var post = p + dir * t + outwards * 4.69f;
                    Box(post.X, post.Y, .22f, .22f, .33f, .5f, Slate);
                }
                var lamp = (p + q) / 2 + outwards * 5.32f;
                GardenLamp(lamp, -outwards);
                GardenCar((p + q) / 2 + outwards * 1.86f, dir, .2f, i);
            }

            // The Haneda Link Road climbs in the median between the two
            // ground-level lanes of Kanpachi before the Sky Bridge junction.
            ReadOnlySpan<Vector3> link = [
                new(-1459, -96, .23f), new(-1467, -75, .4f), new(-1482, -41, 1.58f),
                new(-1498, -3, 3.69f), new(-1535, 63, 6.16f), new(-1561, 103, 7.07f),
                new(-1589, 146, 7.32f), new(-1624, 200, 6.75f), new(-1630, 209, 6.37f),
                new(-1651, 241, 6.46f), new(-1676, 280, 6.74f),
                new(-1696, 311, 5.15f), new(-1716, 342, 3.11f), new(-1740, 379, .23f)];
            for (int i = 1; i < link.Length; i++)
            {
                var a = link[i - 1];
                var b = link[i];
                var dir = Vector2.Normalize(new Vector2(b.X - a.X, b.Y - a.Y));
                var s = new Vector3(Left(dir), 0);
                Beam(a - Up * .87f, b - Up * .87f, 8.94f, .87f, GardenPaving);
                Beam(a, b, .15f, .04f, 0xe6b65b);
                for (int side = -1; side <= 1; side += 2)
                {
                    var curb = s * (4.37f * side);
                    Beam(a + curb, b + curb, .25f, .72f, Silver);
                    Beam(a + .84f * curb, b + .84f * curb, .17f, .04f, Pearl);
                    Beam(a + curb + Up * .72f, b + curb + Up * .72f, .28f, .14f, Slate);
                }
                if (i < 3 || b.Z < 1.66f) continue;
                var foot = new Vector2(b.X, b.Y);
                Drum(foot, 1.27f, -.46f, b.Z - .5f, Silver, 8);
                Strip(foot - 3.8f * Left(dir), foot + 3.8f * Left(dir), 1.92f, b.Z - 1.61f, .76f, Steel);
            }
        }

        private void GardenLandscape()
        {
            var river = Vector2.Normalize(RiverEnd - RiverKnee);
            var normal = Left(river);
            GardenPlanting(RiverKnee + normal * 17, RiverEnd + normal * 17, 1.47f);
            GardenPlanting(new(-1436, 138), new(-1437, 169), 1.27f);
            GardenPlanting(new(-1437, 185), new(-1485, 222), 3.27f);
            GardenPlanting(new(-1536, 207), new(-1567, 197), 2.41f);
            GardenPlanting(new(-1413, 97), new(-1412, 187), 4.18f);
            GardenPlanting(new(-1350, 17), new(-1382, 19), 2.4f);
            GardenPlanting(new(-1284, 97), new(-1284, 168), 3.11f);
            GardenPlanting(new(-1400, 95), new(-1398, 159), 2.15f);
            GardenPlanting(new(-1408, -24), new(-1397, -72), 1.46f);

            // A low mechanical enclosure off the south end and a paved plaza
            // below the skywalk, with an island planted along the access loop.
            Strip(new(-1430, -56), new(-1445, -62), 8.21f, -.2f, 4.4f, Graphite);
            for (int i = 0; i < 3; i++)
                Drum(new(-1432.5f - i * 5, -57.1f - i * 2), 1.83f, 4.2f, .46f, Steel, 8, cap: Panel.Fan);
            Drum(new(-1400, 46), 16.51f, -.37f, .55f, GardenPaving, 20);
            Drum(new(-1400, 46), 11.32f, .18f, .21f, Silver, 20);
            Drum(new(-1400, 46), 10.94f, .39f, .16f, 0x6b804b, 20);
            for (int i = 0; i < 7; ++i)
                GardenTree(new Vector2(-1400, 46) + Polar(i * MathF.Tau / 7) * 7.68f, 2.94f + i % 3 * .61f, .55f);
            GardenRoad([new(-1410, -53), new(-1414, -6), new(-1413, 43)], 5.83f, .23f);
            GardenRoad([new(-1387, 44), new(-1387, 28), new(-1396, -9), new(-1397, -43)], 5.83f, .24f);

            // Mark the bus holding area north of the covered passage.
            Box(-1340, 147, 96, 77, -.29f, .42f, GardenPaving, 0x0a0908, roof: Panel.Tarmac);
            Box(-1340, 195, 96, 19, -.33f, .47f, GardenPaving, 0x0a0908, roof: Panel.Tarmac);
            GardenPlanting(new(-1385, 206), new(-1298, 206), 2.16f);
            for (int i = 0; i < 18; i++)
            {
                float x = -1381 + i * 4.61f;
                GardenPaint(new(x, 113), new(x + 13, 139), .16f, .17f, Silver);
                GardenPaint(new(x + 2, 181), new(x + 10, 159), .16f, .17f, Silver);
                GardenPaint(new(x, 203), new(x + 3, 189), .16f, .18f, Silver);
                if (i is 2 or 6 or 13) GardenCoach(new(x + 6.18f, 170), Vector2.Normalize(new(8, -22)), 0x246d98);
            }
            for (int i = 0; i < 4; i++)
                GardenLamp(new(-1390, 118 + i * 20), X);
            for (int i = 0; i < 9; ++i)
                GardenCar(new(-1230.6f, 42 + i * 13.7f), -Y, .2f, i);
        }

        private void GardenLamp(Vector2 p, Vector2 n)
        {
            Drum(p, .15f, -.12f, 7.8f, Steel, 6);
            Strip(p, p + n * 2.25f, .19f, 7.58f, .14f, Steel);
            Strip(p + n * 1.38f, p + n * 2.48f, .48f, 7.44f, .21f, Pearl, 0xd2a86a);
        }

        private void GardenPlanting(Vector2 p, Vector2 q, float width)
        {
            Strip(p, q, width + .31f, -.33f, .72f, Silver);
            Strip(p, q, width, .39f, .54f, 0x536543);
            int count = (int)(Vector2.Distance(p, q) / 9);
            for (int i = 0; i < count; ++i)
                GardenTree(Vector2.Lerp(p, q, (i + .5f) / count), 2.87f + i % 4 * .47f, .93f);
        }

        private void GardenTree(Vector2 p, float h, float z)
        {
            Drum(p, .14f, z, h * .58f, 0x584937, 5);
            Drum(p, .57f, z + h * .41f, h * .27f, 0x446244, 7, h * .44f);
            Drum(p, h * .44f, z + h * .68f, h * .36f, 0x5c7948, 7, h * .41f);
            Drum(p, h * .41f, z + h * 1.04f, h * .24f, 0x718d52, 7, h * .18f);
        }

        private void GardenCar(Vector2 p, Vector2 d, float z, int variant)
        {
            int body = (variant & 3) switch { 0 => Ink, 1 => Silver, 2 => 0x70534e, _ => Pearl };
            var n = Left(d);
            Vector3 Corner(float t, float s, float h) => new(p + t * d + s * n, z + h);
            Strip(p - 2.12f * d, p + 2.12f * d, 1.84f, z + .08f, .72f, body);
            for (int s = -1; s <= 1; s += 2)
            {
                Face(Corner(-1.68f,s*.87f,.8f), Corner(1.35f,s*.87f,.8f),
                    Corner(.74f,s*.76f,1.39f), Corner(-1.15f,s*.76f,1.39f), 0x374c59, panel: Panel.Glass);
                float start = s > 0 ? 1.35f : -1.68f, end = s > 0 ? .74f : -1.15f;
                Face(Corner(start,-.87f,.8f), Corner(start,.87f,.8f),
                    Corner(end,.76f,1.39f), Corner(end,-.76f,1.39f), 0x385467, panel: Panel.Glass);
                Wall(p + s * 2.14f * d - n * .8f, p + s * 2.14f * d + n * .8f,
                    z + .44f, z + .62f, s > 0 ? Pearl : 0xbc352b);
            }
            Face(Corner(-1.15f,-.76f,1.39f), Corner(.74f,-.76f,1.39f),
                Corner(.74f,.76f,1.39f), Corner(-1.15f,.76f,1.39f), body);
        }
    }
}
