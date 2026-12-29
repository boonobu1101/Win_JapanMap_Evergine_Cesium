using System.Numerics;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        private void SkyArch()
        {
            // One circular rib crosses the two east-west carriageways.
            // The tower is offset towards T1, not centred on the expressway.
            const float x = 474.6f, y = -295.9f, span = 160, rise = 42;
            const float radius = span * span / (8 * rise) + rise / 2;
            const int red = 0xc63b2a, wash = 0x66110a;
            float sweep = MathF.Asin(span / (2 * radius));
            Vector3 Rib(float t, float side, float top)
            {
                float a = sweep * t;
                float r = radius + top * (1.75f + .42f * t * t);
                return new(x + side * (2.45f - .77f * t * t), y + r * MathF.Sin(a),
                    1 + rise - radius + r * MathF.Cos(a));
            }
            const int count = 80;
            for (int j = 0; j < count; ++j)
            {
                float a = 2f * j / count - 1, b = 2f * (j + 1) / count - 1;
                for (int s = -1; s <= 1; s += 2)
                {
                    Face(Rib(a, s, -1), Rib(b, s, -1), Rib(b, s, 1), Rib(a, s, 1), red, wash);
                    Face(Rib(a, 1, s), Rib(b, 1, s), Rib(b, -1, s), Rib(a, -1, s), 0xe55338, 0x741b12);
                    Face(Rib(a, s * 1.01f, .72f), Rib(b, s * 1.01f, .72f), Rib(b, s * 1.01f, .89f),
                        Rib(a, s * 1.01f, .89f), 0xe76143, 0x99270d);
                    if (j % 8 == 0)
                        Face(Rib(a, s * 1.015f, -1), Rib(a + .002f, s * 1.015f, -1),
                            Rib(a + .002f, s * 1.015f, 1), Rib(a, s * 1.015f, 1), 0x88291f, wash);
                }
            }
            for (int s = -1; s <= 1; s += 2)
            {
                Box(x, y + s * 80, 6.5f, 9, -.28f, 2.5f, Silver);
                Box(x, y + s * 80, 5.4f, 7.5f, 2.2f, .6f, Slate);
                float deckY = y + 44.65f * s;
                foreach (float abutment in new[] { 447f, 548.7f })
                    Box(abutment, deckY, 2.9f, 14, -.3f, 6.1f, RoadEdge);
                for (int edge = -1; edge <= 1; edge += 2)
                {
                    float rail = deckY + edge * 5.7f;
                    Box(497.8f, rail, 102.7f, 1.85f, 5.33f, 1.3f, 0xb9bbb6);
                    Box(497.8f, rail, 102.7f, 2, 6.62f, .14f, Pearl);
                    for (int k = 0; k < 15; k++)
                        Box(449 + k * 7, rail + edge * .92f, .24f, .27f, 5.25f, 1.48f, Steel);
                    // Project the stays onto the two outside rails so they
                    // retain an open traffic envelope below the arch.
                    for (int k = 0; k < 9; k++)
                    {
                        float anchorage = 455 + k * 10.4f;
                        var p = new Vector3(anchorage, rail + edge * .44f, 7.03f);
                        var q = Rib(s * (.57f - .037f * k + edge * .027f),
                            anchorage < x ? -1 : 1, -.08f);
                        Beam(p, q, .21f, .24f, 0xe6dfcf, 0x40332a);
                        Beam(p, Vector3.Lerp(p, q, .052f), .47f, .45f, Slate);
                        Box(anchorage, p.Y, .97f, .72f, 6.74f, .65f, Steel);
                    }
                }
            }
        }

        private void RoadFurniture()
        {
            // The G/H and J/K taxiways remain at terrain level above the tunnels.
            TunnelPortal(new(497.5f, -856), -Y);
            TunnelPortal(new(498.3f, -1109), Y);
            TunnelPortal(new(388.75f, 1007.2f), Vector2.Normalize(new(-.34f, .94f)));
            TollPlaza(new(519.3f, -181.6f), -Y);
            TollPlaza(new(469.1f, 594), Vector2.Normalize(new(-.12f, 1)));
            Hatching(new(483.8f, -136), new(483.7f, -63), new(481.9f, -63));
            Hatching(new(512, -470), new(512, -377), new(514, -377));
            Hatching(new(473, 790), new(488.1f, 713), new(490.5f, 713));
            RoadGantry(new(490.2f, -572), Y, .18f, Panel.Exit17, Panel.Tokyo);
            RoadGantry(new(490.2f, -407), Y, .18f, Panel.Exit17, Panel.Tokyo);
            RoadGantry(new(464.5f, 791), Vector2.Normalize(new(.25f, -1)), .18f, Panel.Exit16, Panel.Yokohama);
            RoadGantry(new(499.5f, 562), Vector2.Normalize(new(.074f, -1)), .18f, Panel.Yokohama);
            RoadGantry(new(467.7f, -1786), Vector2.Normalize(new(.16f, 1)), .18f, Panel.Kanpachi, Panel.Tokyo);
            RoadGantry(new(448, 81), X, 6.45f, Panel.Terminal2);
            RoadGantry(new(534, -665.6f), -X, 6.45f, Panel.Terminal1);
            RoadGantry(new(555, -415), -Y, .22f, Panel.Terminal1);
            RoadGantry(new(441, -151), Y, .22f, Panel.Terminal2);
        }

        private void Hatching(Vector2 tip, Vector2 a, Vector2 b)
        {
            // Paint the triangular separation area at a branch, with a
            // yellow crash cushion at the wide end between the lanes.
            var end = (a + b) / 2;
            var d = Vector2.Normalize(end - tip);
            Face(new(tip, .263f), new(a, .263f), new(b, .263f), null, 0x56585c, 0x040405);
            for (int j = 2; j < 17; j++)
            {
                float t = j / 17f;
                var p = Vector2.Lerp(tip, a, t);
                var q = Vector2.Lerp(tip, b, t) + d * 1.64f;
                Face(new(p, .28f), new(q, .28f), new(q + d * .69f, .28f),
                    new(p + d * .69f, .28f), RoadPaint, 0x15140e);
            }
            Strip(end - d * 2.1f, end, .89f, .27f, .72f, Ochre, walls: Panel.Caution);
            Wall(end - d * 2.12f - Left(d) * .44f, end - d * 2.12f + Left(d) * .44f,
                .36f, .92f, Pearl, 0x533510, Panel.Caution);
        }

        private void TunnelPortal(Vector2 centre, Vector2 travel)
        {
            var x = -Left(travel);
            Vector2 P(float u, float d) => centre + x * u + travel * d;
            Strip(P(-17, 2), P(17, 2), 4.4f, 5.2f, 1.45f, RoadEdge, roof: Panel.Roof);
            Strip(P(-17, -.27f), P(17, -.27f), .26f, 6.56f, .3f, Pearl);
            Wall(P(-16.3f, 4.2f), P(16.3f, 4.2f), -.2f, 5.22f, 0x070a0d);
            Strip(P(-16.3f, 2), P(16.3f, 2), 4.1f, -.14f, .29f, 0x20232a);
            for (int k = -1; k <= 1; ++k)
            {
                var u = k * 15.55f;
                Strip(P(u, -.3f), P(u, 4.2f), 1.36f, -.2f, 5.62f, RoadEdge);
                if (k == 0) continue;
                Beam(new(P(u, -.34f), 4.95f), new(P(u + k * 1.9f, -22), .25f), .7f, .7f, Silver);
                for (int j = 0; j < 3; ++j)
                {
                    float v = k * (4 + j * 3.5f);
                    Strip(P(v - .58f, 1.6f), P(v + .58f, 1.6f), .86f, 4.94f, .3f, Pearl, 0xdfae62);
                    Strip(P(v - .33f, -.3f), P(v + .33f, -.3f), .28f, 5.64f, .47f, Ink, 0x00d16d);
                }
            }
        }

        private void RoadGantry(Vector2 centre, Vector2 direction, float z, Panel sign, Panel? next = null)
        {
            float span = next.HasValue ? 7.05f : 4.78f;
            var x = -Left(direction);
            Vector2 P(float u, float d = 0) => centre + x * u + direction * d;
            for (int s = -1; s <= 1; s += 2)
            {
                var foot = P(s * span);
                Drum(foot, .26f, z - .16f, 6.6f, Silver, 6);
                Drum(foot, .38f, z - .16f, .9f, Slate, 6);
            }
            for (int row = 0; row < 2; ++row)
                Strip(P(-span), P(span), .35f, z + 5.47f + row * .76f, .25f, Silver);
            for (float u = -span; u + 1 < span; u += 1.36f)
                Beam(new(P(u), z + 5.57f), new(P(u + 1.36f), z + 6.23f), .13f, .15f, Steel);
            void Board(float u, Panel panel)
            {
                var a = P(u - 3.25f, -.38f);
                var b = P(u + 3.25f, -.38f);
                float half = 1.22f / heightScale;
                Strip(a, b, .31f, z + 5.9f - half, 2 * half, Slate);
                Wall(a - direction * .18f, b - direction * .18f, z + 5.93f - half, z + 5.87f + half,
                    0xffffff, 0x525e54, panel);
            }
            Board(next.HasValue ? -3.33f : 0, sign);
            if (next.HasValue) Board(3.33f, next.Value);
        }

        private void TollPlaza(Vector2 centre, Vector2 direction)
        {
            var x = -Left(direction);
            Vector2 P(float u, float d) => centre + x * u + direction * d;
            Strip(P(0, -19), P(0, 19), 10.6f, -.15f, .45f, 0x62656a);
            for (int s = -1; s <= 1; s += 2)
            {
                float u = s * 5;
                Beam(new(P(u, -19), .3f), new(P(u * .51f, -35), .26f), .36f, .63f, Silver);
                Strip(P(u, -19), P(u, 19), .6f, .3f, 1.03f, Pearl);
                Strip(P(u, -3), P(u, 3), .74f, .35f, 5.03f, Steel);
                Strip(P(u / 2, -2.7f), P(u / 2, -.3f), .22f, .35f, .15f, RoadPaint);
                Strip(P(u / 2 - .75f, -2), P(u / 2 + .75f, -2), .54f, 4.72f, .35f, Pearl, 0xe3c796);
                Wall(P(u / 2 - 2.16f, -5.28f), P(u / 2 + 2.16f, -5.28f), 5.11f, 6.45f, 0xffffff, 0xafacc7, Panel.Etc);
                Strip(P(u / 2 - .24f, -5.12f), P(u / 2 + .24f, -5.12f), .34f, 4.67f, .4f, Ink, 0x00c973);
            }
            Strip(P(0, -14), P(0, 12), 1.18f, .31f, .32f, RoadEdge);
            Strip(P(0, -4), P(0, 3), 1.56f, .63f, 2.85f, Silver);
            Strip(P(0, -4.1f), P(0, 3.1f), 1.69f, 1.54f, 1.48f, Glass, 0x654627, Panel.Glass);
            Strip(P(0, -5.2f), P(0, 5.2f), 11.4f, 5.01f, 1.45f, 0x407b83, roof: Panel.Steel);
            Strip(P(0, -5.35f), P(0, 5.35f), 11.83f, 6.46f, .21f, Silver);
        }

        private void RoadVehicle(Vector3 p, Vector3 travel, int variant)
        {
            // Fixed traffic, with lights facing the mapped direction of travel.
            bool freight = variant % 5 == 0;
            float length = freight ? 4.63f : 2.21f;
            float half = freight ? 1.17f : .89f;
            Vector3 side = new(-travel.Y, travel.X, 0);
            Vector3 P(float d, float x, float z) => p + d * travel + side * x + Up * (z / heightScale);
            int paint = (variant % 6) switch
            {
                0 => 0x293945, 1 => 0xadb3b5, 2 => 0x832e28, 3 => Pearl, 4 => 0x354a62, _ => 0xd8dbd9
            };
            Beam(P(-length, 0, 0), P(length, 0, 0), 2 * half, .24f / heightScale, Ink);
            Beam(P(-length, 0, .24f), P(length, 0, .24f), 2 * half, .58f / heightScale, paint);
            if (freight)
            {
                Beam(P(-length, 0, .84f), P(2.2f, 0, .84f), 2.4f, 2.38f / heightScale, Pearl, walls: Panel.Steel);
                Beam(P(2.48f, 0, .82f), P(length, 0, .82f), 2.26f, 1.77f / heightScale, paint);
                Beam(P(2.8f, 0, 1.48f), P(length + .05f, 0, 1.48f), 2.3f, .82f / heightScale, Glass, 0x16212a);
            }
            else
            {
                Beam(P(-1.58f, 0, .82f), P(1.27f, 0, .82f), 1.64f, .5f / heightScale, 0x253541);
                Beam(P(-1.38f, 0, 1.31f), P(.88f, 0, 1.31f), 1.55f, .15f / heightScale, paint);
            }
            for (int s = -1; s <= 1; s += 2)
            {
                var lamp = P(s * (length + .01f), 0, .55f);
                for (int j = -1; j <= 1; j += 2)
                {
                    var pos = lamp + side * (j * (half - .24f));
                    var a = pos - side * .17f;
                    var b = pos + side * .17f;
                    Face(a, b, b + Up * (.21f / heightScale), a + Up * (.21f / heightScale), s > 0 ? Pearl : 0xcf2720, s > 0 ? 0xfff5d6 : 0xed1906);
                }
            }
        }
    }
}
