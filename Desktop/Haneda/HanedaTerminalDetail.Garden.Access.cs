using System.Globalization;
using System.Numerics;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        private const int GardenPaving = 0x53575a, GardenCurb = 0xbab9b5;

        private void GardenPromenade()
        {
            // Clad the 15 m wide GLB walk, including its two bends. Its
            // existing floor is at 7 m, with glass to 13 and roof to 13.75.
            ReadOnlySpan<Vector2> path = [
                new(-1443, 87), new(-1334, 87), new(-1301, 51), new(-1301, 13), new(-1210, 13)];
            for (int run = 0; run < path.Length - 1; run++)
            {
                var a = path[run];
                var b = path[run + 1];
                var axis = Vector2.Normalize(b - a);
                var n = Left(axis);
                bool arcade = run < 2;
                int bays = (int)MathF.Round(Vector2.Distance(a, b) / (arcade ? 8.8f : 4.5f));
                Strip(a, b, 16.07f, 6.55f, .46f, Steel);
                Strip(a, b, 16.16f, 13.76f, .18f, Silver, roof: Panel.Roof);
                for (int s = -1; s <= 1; s += 2)
                {
                    var off = n * (s * 7.69f);
                    if (arcade)
                        Wall(a + off, b + off, 6.97f, 13.19f, Limestone, panel: Panel.Steel);
                    Strip(a + off, b + off, .2f, 7.02f, .28f, Silver);
                    Strip(a + off, b + off, .72f, 12.75f, .48f, Pearl);
                    for (int i = 0; i < bays; ++i)
                    {
                        var p = Vector2.Lerp(a, b, (i + .5f) / bays) + off * 1.013f;
                        float w = arcade ? 1.86f : 2;
                        // Daylight windows through the opaque shopping gallery.
                        Wall(p - axis * w, p + axis * w, arcade ? 8.78f : 7.54f, arcade ? 11.21f : 12.61f,
                            0x53778a, i % 3 == 0 ? 0xda9a50 : 0x7e694d, Panel.Glass);
                    }
                }
                if (run == 0)
                {
                    foreach (float t in new[] { .27f, .63f })
                    {
                        var p = Vector2.Lerp(a, b, t);
                        Strip(p - n * 5.8f, p + n * 5.8f, 1.3f, 5.67f, .88f, Silver);
                        Drum(p, 1.23f, -.32f, 6, Silver);
                    }
                }
            }
            // Sign on the mall entrance, above the B-gate canopy.
            var east = -Left(Vector2.Normalize(GardenBack - GardenFront));
            var anchor = Vector2.Lerp(GardenFront, GardenBack, .7f) + east * 1.37f;
            var side = Left(east) * 9.6f;
            Strip(anchor - side - .68f * east, anchor + side - .68f * east, 1.22f, 7.33f, .85f, Steel);
            GardenPanel(anchor, east, "HANEDA AIRPORT GARDEN", 7.79f, 1.4f, 0x1e4953);
        }

        private void GardenBuses()
        {
            // A: intercity buses along the river. B: city & group coaches
            // on the terminal side, with the 2F promenade overhead at bay 13.
            var river = Vector2.Normalize(RiverEnd - RiverKnee);
            GardenBusLane(RiverKnee + 17.6f * river, river, 1, 10, 15.15f);
            var east = Vector2.Normalize(GardenFront - GardenBack);
            GardenBusLane(GardenBack + 47.6f * east, east, 11, 5, 20.4f);
        }

        private void GardenBusLane(Vector2 first, Vector2 axis, int number, int count, float pitch)
        {
            var n = Left(axis);
            bool city = number == 11;
            float width = city ? 3.25f : 4.6f;
            int accent = city ? 0x315796 : 0x913941;
            Vector2 Pt(float x, float y) => first + x * axis + y * n;
            float min = -pitch / 2, max = pitch * (count - .5f);
            void Slab(float y, float w, float z, float h, int color, Panel roof = Panel.Plain, int glow = 0) =>
                Strip(Pt(min, y), Pt(max, y), w, z, h, color, glow, roof: roof);
            Slab(width + 5.64f, 11.36f, -.25f, .43f, GardenPaving, Panel.Tarmac, 0x0c0b09);
            Slab(width / 2, width, -.23f, .62f, GardenCurb, Panel.Blocks, 0x1e1912);
            Slab(width - .54f, .26f, .39f, .026f, 0xf1c85e);
            Slab(width + 11, .14f, .18f, .041f, Pearl);
            Slab(width / 2 + .12f, width + .44f, 4.85f, .33f, Limestone);
            Slab(width, .29f, 4.81f, .48f, Steel);
            if (!city)
            {
                // Upper glazed level over the express waiting area.
                Slab(width / 2, width, 5.18f, 5.75f, Graphite);
                Slab(width / 2, width + .18f, 10.93f, .34f, Zinc);
            }
            for (int i = 0; i < count; i++)
            {
                float x = i * pitch;
                var marker = Pt(x + 5.1f, width);
                Strip(Pt(x + 4.69f, width - .43f), Pt(x + 5.51f, width - .43f), .86f, .39f, 4.46f, Silver);
                GardenPanel(marker + .27f * n, n, (i + number).ToString(CultureInfo.InvariantCulture),
                    3.37f, 1.45f, accent);
                Strip(Pt(x - 4, width - .6f), Pt(x + 3.7f, width - .6f), .19f, 4.72f, .13f, Pearl, 0x9a743e);
                GardenPaint(Pt(x - 6.6f, width + .3f), Pt(x - 6.6f, width + 3.8f), .18f, .22f, Pearl);
                GardenPaint(Pt(x + 6.6f, width + .3f), Pt(x + 6.6f, width + 3.8f), .18f, .22f, Pearl);
                GardenPaint(Pt(x - 6.6f, width + 3.8f), Pt(x + 6.6f, width + 3.8f), .14f, .22f, Pearl);
                GardenPaint(Pt(x - 4.5f, width + 7.3f), Pt(x + .6f, width + 7.3f), .16f, .22f, Pearl);
                if (!city)
                {
                    Wall(Pt(x + 7, width + .1f), Pt(x - 7, width + .1f), 6.01f, 10.41f,
                        0x3e6973, 0x76513a, Panel.Curtain);
                    if (i == count - 1)
                        Strip(Pt(x - 6, 1), Pt(x + pitch / 2, 1), 1.6f, .36f, 5.03f, Slate);
                }
                if (city ? i is 0 or 3 : i is 1 or 4 or 7)
                    GardenCoach(Pt(x, width + 1.84f), axis, i % 2 == 1 ? accent : 0xe4812f);
            }
        }

        private void GardenCoach(Vector2 center, Vector2 axis, int accent)
        {
            var n = Left(axis);
            Vector2 P(float x, float y) => center + axis * x + n * y;
            float scale = heightScale == 2 ? .64f : 1;
            void Shell(float width, float z, float h, int paint, Panel panel = Panel.Plain) =>
                Strip(P(-5.82f, 0), P(5.82f, 0), width, .18f + z * scale, h * scale, paint, walls: panel);
            Shell(2.47f, .43f, .98f, Pearl, Panel.Steel);
            Shell(2.5f, 1.41f, .42f, accent);
            Shell(2.46f, 1.83f, 1.34f, Ink);
            Shell(2.51f, 3.17f, .19f, Pearl);
            Wall(P(5.91f, -.74f), P(5.91f, .74f), .18f + 2.61f * scale, .18f + 3.02f * scale, Ink);
            Wall(P(5.94f, -.54f), P(5.94f, .54f), .18f + 2.76f * scale, .18f + 2.88f * scale,
                0xe7a84d, 0xb24f1b, Panel.Vent);
            Strip(P(-3.6f, 0), P(1.9f, 0), 1.76f, .18f + 3.36f * scale, .22f, Silver, walls: Panel.Vent, roof: Panel.Roof);
            for (int s = -1; s <= 1; s += 2)
            {
                for (int i = 0; i < 7; i++)
                {
                    float x = -5.64f + i * 1.62f;
                    Wall(P(x, 1.26f * s), P(x + 1.53f, 1.26f * s), .18f + 1.9f * scale,
                        .18f + 3.01f * scale, 0x48778d, 0x343c42, Panel.Glass);
                }
                Wall(P(5.88f * s, -1.16f), P(5.88f * s, 1.16f), .18f + 1.38f * scale,
                    .18f + 3.05f * scale, 0x7595a1, 0x34363a, Panel.Glass);
                Wall(P(5.87f, .63f * s), P(5.87f, 1.1f * s), .18f + .68f * scale,
                    .18f + .91f * scale, Pearl, 0xd5c6a6);
                Wall(P(-5.87f, .85f * s), P(-5.87f, 1.1f * s), .18f + .57f * scale,
                    .18f + 1.19f * scale, 0xb52123, 0x8e180d);
            }
            // Only the outside faces are visible beyond the coach skirt.
            // Offset their centres from the local pavement, at 18 cm.
            foreach (float axle in new[] { -3.62f, -2.39f, 3.83f })
            {
                Strip(P(axle, -1.21f), P(axle, 1.21f), .68f, .18f, .48f / heightScale, Ink);
                for (int s = -1; s <= 1; s += 2)
                    Disc(new(P(axle, 1.29f * s), .18f + .58f / heightScale), new(axis * .58f * s, 0),
                        Up * (.58f / heightScale), 8, 0xffffff, 0, Panel.Tire);
            }
        }

        private void GardenPaint(Vector2 a, Vector2 b, float width, float z, int color)
        {
            var s = Left(Vector2.Normalize(b - a)) * (width / 2);
            Face(new(a - s, z), new(b - s, z), new(b + s, z), new(a + s, z), color);
        }
    }
}
