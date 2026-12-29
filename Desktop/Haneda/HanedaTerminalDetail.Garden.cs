using System.Numerics;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        // Local metres before vertical exaggeration. The lobby, guestrooms
        // and recessed spa step up towards the southeast end of the site.
        // Survey, level selection and photographs: docs/haneda-airport-garden.md
        private static readonly Vector2 PremierTip = new(-1441, -52.4f), RiverKnee = new(-1476, 32),
            RiverEnd = new(-1555.8f, 156.2f), HallBack = new(-1493.3f, 210.35f),
            GardenBack = new(-1443.9f, 171.65f), GardenFront = new(-1436, -12.1f);
        private const int Zinc = 0xbac0c2, Limestone = 0xd2d1cb, Graphite = 0x323840, Bronze = 0x867158;

        internal void AirportGarden()
        {
            GardenGrounds();
            GardenPodium();
            // Each run has an exterior on its left and an inner courtyard
            // on its right. The wings taper down a storey at each roof step.
            HotelWing(RiverKnee, RiverEnd, [0, 51, 98, 148], [42.3f, 39.2f, 36], river: true);
            HotelWing(HallBack, GardenBack, [0, 63], [33.3f]);
            HotelWing(GardenBack, GardenFront, [0, 36, 71, 109, 184], [36, 39.5f, 42.4f, 45.5f]);
            HotelWing(PremierTip, RiverKnee, [0, 91], [41.4f], river: true, premier: true);
            GardenSpa();
            GardenPromenade();
            GardenBuses();
            GardenParking();
        }

        // A fan suffices for these star-shaped footprints. The centre is
        // deliberately inside the kernel even on the re-entrant hall roof.
        private void GardenSlab(Vector2 center, ReadOnlySpan<Vector2> outline, float z, float top, int wall, int roof)
        {
            var a = outline[^1];
            foreach (var b in outline)
            {
                var d = b - a;
                bool ccw = Vector2.Dot(Left(d), center - a) > 0;
                var p = ccw ? a : b;
                var q = ccw ? b : a;
                Wall(p, q, z, top, wall);
                Face(new(p, top), new(q, top), new(center, top), null, roof);
                a = b;
            }
        }

        private void GardenPodium()
        {
            // Mall and Bellesalle. The shallow central roof is surrounded
            // by three higher hotel wings and a glazed triangular skylight.
            Vector2 elbow = new(-1512, 179);
            GardenSlab(new(-1484, 105), [new(-1459, 19), new(-1447, 26), new(-1451, 167),
                new(-1496, 202), elbow, new(-1546, 157)], -.4f, 13.4f, Zinc, 0xb4b4b0);
            GardenSlab(new(-1487, 127), [new(-1523, 149), new(-1487, 92), new(-1472, 99),
                new(-1462, 107), new(-1464, 160), new(-1476, 165), new(-1499, 162)],
                13.4f, 18.2f, Steel, 0xcccac1);
            GardenSlab(new(-1460, 53), [new(-1450, -7), new(-1449, 82), new(-1484, 82),
                new(-1496, 100), new(-1498, 98), new(-1469, 38)], 13.4f, 20.45f, Zinc, Silver);
            GardenSlab(new(-1461, 22), [new(-1467, 26), new(-1448, -8), new(-1449, 35),
                new(-1464, 41)], 20.45f, 36.75f, Steel, Zinc);
            for (int i = 0; i < 14; ++i)
            {
                var a = new Vector2(-1489 - 1.71f * i, 100 + 3.1f * i);
                Strip(a, a + new Vector2(8.4f, 4.6f), 3.39f, 18.2f, .37f, 0x77949e, roof: Panel.Curtain);
            }
            // A low roof with a narrow delivery door faces the northwest lot.
            var corner = new Vector2(-1500, 197);
            foreach (var (a, b) in new[] { (new Vector2(-1546, 157), elbow), (elbow, corner) })
            {
                var d = Vector2.Normalize(b - a);
                var outward = Left(d);
                for (int i = 0; i * 5 + 4 < Vector2.Distance(a, b); i++)
                {
                    var p = a + i * 5 * d + .16f * outward;
                    Wall(p + d * 4.7f, p, .13f, 4.8f, Silver, panel: i % 3 == 0 ? Panel.Shutter : Panel.Vent);
                }
                Strip(a, b, 1.95f, 7.55f, .28f, Silver);
            }
        }

        private void HotelWing(Vector2 a, Vector2 b, ReadOnlySpan<float> chainage, ReadOnlySpan<float> levels,
            bool river = false, bool premier = false)
        {
            float width = premier ? 15.25f : 15.54f;
            var outward = Left(Vector2.Normalize(b - a));
            var depth = -outward * width;
            Vector2 Prev(float s, float run) => Vector2.Lerp(a, b, s / run);
            for (int i = 0; i < levels.Length; i++)
            {
                float top = levels[i];
                var p = Prev(chainage[i], chainage[^1]);
                var q = Prev(chainage[i + 1], chainage[^1]);
                // Solid spine and a contrasting reveal at the stepped eave.
                Strip(p + depth / 2, q + depth / 2, width, -.35f, top + .35f, Zinc);
                HotelWindows(p, q, top, premier, 0);
                if (premier)
                {
                    // The southeast tip protrudes beyond the airport-side
                    // wing. Only the remaining wall overlooks a raised roof.
                    var corner = Vector2.Lerp(p, q, .417f) + depth;
                    HotelWindows(corner, p + depth, top, true, 0);
                    HotelWindows(q + depth, corner, top, false, 18.22f);
                }
                else
                    HotelWindows(q + depth, p + depth, top, false, 18.22f);
                Strip(p - outward * .12f, q - outward * .12f, .72f, top, .49f, Limestone);
                if (premier) continue;

                // Louvred plant screens conceal the lower duct banks, leaving
                // the cooling fans visible on the equipment terraces.
                var t = Vector2.Normalize(q - p);
                var start = p + t * 1.6f + depth * .5f;
                var end = q - t * 1.6f + depth * .5f;
                float screen = MathF.Min(2.42f, 48.3f - top);
                foreach (int sign in new[] { -1, 1 })
                {
                    var off = sign * outward * 6.85f;
                    Strip(start + off, end + off, .25f, top, screen, Silver, walls: Panel.Steel);
                    Strip(start + off, end + off, .39f, top + screen, .14f, Pearl);
                }
                Strip(start - t * .2f, end + t * .2f, 1.18f, top, .95f, Silver);
                int units = (int)(Vector2.Distance(start, end) / 7.3f);
                for (int j = 0; j < units; j++)
                {
                    var u = Vector2.Lerp(start, end, (j + .5f) / units);
                    var v = u + outward * (river ? -3.35f : 3.35f);
                    Strip(v - t * 2.84f, v + t * 2.84f, 3.1f, top, 1.62f, Silver, walls: Panel.Vent);
                    foreach (int sign in new[] { -1, 1 })
                        Drum(v + sign * t * 1.39f, 1.14f, top + 1.62f, .17f, Zinc, 8, cap: Panel.Fan);
                    Strip(v, u, .8f, top + .68f, .54f, Steel);
                }
            }
        }

        // Recessed individual square windows on the Grand wings, longer
        // blue-green windows and charcoal horizontal bands on the Premier.
        private void HotelWindows(Vector2 a, Vector2 b, float top, bool premier, float bottom)
        {
            var dir = Vector2.Normalize(b - a);
            var n = Left(dir);
            int bays = Math.Max(1, (int)MathF.Round(Vector2.Distance(a, b) / (premier ? 4.02f : 3.23f)));
            void Band(float low, float high, float offset, int color) =>
                Wall(b + n * offset, a + n * offset, low, high, color);

            if (bottom == 0)
            {
                Band(.04f, 6.35f, .08f, premier ? 0x9ba1a4 : Graphite);
                if (premier)
                {
                    for (int i = 0; i * 7.3f + 9.7f < Vector2.Distance(a, b); ++i)
                    {
                        var p = a + (4 + i * 7.3f) * dir + .16f * n;
                        Wall(p + dir * 2.88f, p, .19f, 4.63f, Silver, panel: i % 4 == 1 ? Panel.Shutter : Panel.Steel);
                        Wall(p + dir * 5.7f, p + dir * 3.2f, 2.4f, 3.64f, Slate, panel: Panel.Vent);
                    }
                }
                else
                {
                    for (int i = 0; i < bays; i++)
                    {
                        var p = Vector2.Lerp(a, b, (i + .04f) / bays) + .15f * n;
                        var q = Vector2.Lerp(a, b, (i + .96f) / bays) + .15f * n;
                        Wall(q, p, .24f, 5.96f, 0x6d8990, i % 4 == 0 ? 0x764627 : 0x42342d, Panel.Glass);
                    }
                }
            }
            for (int floor = 0; floor < 12; ++floor)
            {
                float z = 6.35f + floor * 3.2f;
                if (z + 2.75f > top || z < bottom) continue;
                bool lobby = premier && floor == 2;
                if (premier && floor == 3) continue;
                float rise = MathF.Min(top - z, lobby ? 6.4f : 3.2f);
                bool dark = premier ? floor is >= 1 and <= 7 : floor is 1 or 4 or 6;
                int band = dark ? (premier ? 0x4b555c : 0x798893) : (floor % 2 == 0 ? 0xa6adaf : 0xb6b8b5);
                Band(z, z + rise, .11f, lobby ? Graphite : band);
                Band(z + .21f, z + .33f, .19f, dark ? Steel : 0x858e94);
                Band(z + rise - .23f, z + rise - .09f, .2f, dark ? Steel : Silver);
                float margin = lobby ? .012f : premier ? .064f : .17f;
                for (int j = 0; j < bays; j++)
                {
                    var p = Vector2.Lerp(a, b, (j + margin) / bays) + .16f * n;
                    var q = Vector2.Lerp(a, b, (j + 1 - margin) / bays) + .16f * n;
                    // A deterministic mix of occupied rooms, dark rooms and
                    // drawn curtains, stable through camera and lighting cuts.
                    int key = ((floor + 37) * 223 + (j + 15) * 53 + (int)a.Y) * 7919;
                    int k = (key ^ (key >> 7) ^ (key >> 11)) & 15;
                    int light = k switch { < 7 => 0, 7 => 0x646253, 8 or 9 => 0x762d12,
                        10 or 11 => 0xbc4c20, _ => 0xe9632b };
                    int glass = k switch { 0 or 7 => 0xa6b3b2, 4 or 8 => 0x618598,
                        _ => premier ? 0x588da1 : 0x486678 };
                    Wall(q, p, z + (lobby ? .69f : .61f), z + rise - (lobby ? .85f : .68f),
                        glass, lobby ? 0x904320 : light, lobby ? Panel.Curtain : Panel.Glass);
                }
            }
        }
    }
}
