using System.Numerics;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        internal void ControlTowers()
        {
            // The 115.7 m tower has a nearly smooth elliptical shaft. Offset
            // the cross-sections rather than stretching the gallery and cab.
            Vector2 center = new(406, -16);
            Box(406, -16, 23, 39, -1, 8.4f, Silver);
            Box(406, -16, 23.5f, 39.5f, 7.4f, .59f, Pearl);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                float y = -16 + sign * 15;
                Box(406, y, 17.5f, 6.3f, 7.99f, 1.23f, Steel);
                for (int i = -2; i <= 2; ++i)
                {
                    Drum(new(406 + i * 3.4f, y), 1.44f, 9.22f, .22f, Silver, cap: Panel.Fan);
                    Box(406 + i * 3.9f, -16 + sign * 19.54f, 3.2f, .39f, 4.28f, 1.83f, Glass, 0x303534);
                }
                for (int i = -4; i <= 4; ++i)
                    Box(406 + sign * 11.54f, -16 + i * 4.2f, .36f, 3.86f, 4.28f, 1.83f, Glass, 0x2b3638);
            }
            const int ribs = 40;
            for (int i = 0; i < ribs; ++i)
            {
                Vector2 Shaft(int j, float width, float depth) =>
                    center + new Vector2(width, depth) * Polar(j * MathF.Tau / ribs);
                var p = Shaft(i, 8.7f, 7.55f);
                var q = Shaft(i + 1, 8.7f, 7.55f);
                var r = Shaft(i + 1, 8.16f, 7.17f);
                var s = Shaft(i, 8.16f, 7.17f);
                Face(new(p, 7.8f), new(q, 7.8f), new(r, 94.7f), new(s, 94.7f), Pearl);
                if (i % 5 == 0)
                    Beam(new(s, 86.4f), new(center + Polar(i * MathF.Tau / ribs) * 10, 94.68f),
                        .69f, 1.34f, Silver);
            }
            Drum(center, 10.4f, 94.6f, 1.4f, Steel, 40, 11.4f);
            for (int i = 0; i < 3; ++i)
            {
                float h = 96 + i * 3.14f;
                float r = 11.5f + i * .26f;
                Drum(center, r, h, 1.57f, 0x6392a6, 40, emission: 0x446779, walls: Panel.Glass);
                Drum(center, r + .25f, h + 1.57f, 1.57f, Silver, 40, r + .35f);
                Drum(center, r + .52f, h + 2.89f, .25f, Pearl, 40);
            }
            Drum(center, 8.06f, 105.42f, 2.72f, Pearl, 32);
            Drum(center, 8.35f, 108.14f, 4.7f, 0x497490, 32, 10.24f, 0x7caaba, Panel.Glass);
            Drum(center, 10.65f, 112.84f, .77f, Pearl, 32);
            Drum(center, 10.49f, 113.61f, 2.09f, Steel, 32, 4.42f);
            Drum(center, 4.44f, 115.7f, .34f, Silver, 24);
            for (int i = 0; i < 32; ++i)
            {
                var a = Polar(i * MathF.Tau / 32);
                var b = Polar((i + 1) * MathF.Tau / 32);
                Beam(new(center + a * 8.37f, 108.08f), new(center + a * 10.28f, 112.73f), .22f, .37f, Slate);
                var p = center + a * 12.16f;
                var q = center + b * 12.16f;
                Box(p.X, p.Y, .15f, .15f, 105.4f, 1.45f, Steel);
                Strip(p, q, .17f, 106.77f, .14f, Pearl);
                if (i % 4 == 0)
                {
                    var mast = center + a * 6.4f;
                    Box(mast.X, mast.Y, .15f, .15f, 114.5f, 2.84f, Slate);
                    Drum(p, .36f, 106.92f, .54f, 0xc73526, 8, emission: RedLamp);
                }
            }
            Drum(center, .29f, 116, 3.28f, Steel, 8);
            Drum(center, .28f, 119.28f, .37f, 0xc73526, 8, emission: RedLamp);

            // The earlier 77.6 m tower uses two separate cores, a stack of
            // horizontal galleries and a small radome. Rounded office wings
            // follow the GSI outlines on either side of the control building.
            Vector2 old = new(382, 212);
            foreach (int side in new[] { -1, 1 })
            {
                var pillar = old + X * (side * 9.45f);
                Drum(pillar, 3.54f, -1, 70, Silver, 16);
                Drum(pillar, 3.75f, 68.94f, 2.62f, Pearl, 16, 3.28f);
            }
            Box(382, 212, 15, 7.7f, 0, 21.4f, Slate);
            Box(382, 212, 12.8f, 31, 21.4f, 4.46f, Glass, 0x3b4b47);
            for (int k = 0; k < 4; ++k)
            {
                float h = 49 + k * 5.92f;
                Drum(old, 7.21f, h, 3.55f, k == 3 ? 0x304758 : 0x507b96, 24, 7.8f, 0x557283, Panel.Glass);
                Drum(old, 8.32f, h + 3.55f, 2.37f, Silver, 24);
                Drum(old, 8.41f, h + 3.55f, .35f, Pearl, 24);
            }
            Drum(old, 7.38f, 72.68f, 1.24f, Steel, 24, 4.2f);
            Drum(old, 2.37f, 73.92f, 1.56f, Pearl, 16, 2.11f);
            Drum(old, 2.11f, 75.48f, 1.49f, Pearl, 16, 1.36f);
            Drum(old, 1.36f, 76.97f, .63f, Pearl, 16, .38f);
            foreach (int y in new[] { 173, 252 })
            {
                Box(374, y, 27, 54, -1, 34, Silver);
                for (int j = -1; j <= 1; j += 2)
                {
                    for (int z = 5; z < 33; z += 5)
                    {
                        Box(374, y + j * 27, 26.7f, .54f, z, 2.35f, Glass, 0x253a43);
                        Box(374, y + j * 27, 27.1f, 1.16f, z + 2.35f, .42f, Pearl);
                        Box(374 + j * 13.6f, y, .46f, 39.1f, z, 2.35f, Glass, 0x253a43);
                    }
                    for (int x = 362; x <= 386; x += 4)
                        Box(x, y + j * 27.26f, .33f, .26f, 4, 28.7f, Steel);
                }
                for (int i = -1; i <= 1; ++i)
                {
                    foreach (int x in new[] { 361, 387 })
                    {
                        var office = new Vector2(x, y + i * 19);
                        Drum(office, 8.06f, -1, 34, Silver, 16);
                        for (int z = 5; z < 33; z += 5)
                        {
                            Drum(office, 8.22f, z, 2.35f, 0x6586a1, 16,
                                emission: i == 0 ? 0xe79149 : 0x758893, walls: Panel.Glass);
                            Drum(office, 8.43f, z + 2.35f, .42f, Pearl, 16);
                        }
                        Drum(office, 8.23f, 33, .63f, Pearl, 16);
                    }
                    Box(374, y + i * 18, 8, 12, 33, 1.9f, Steel);
                    Drum(new(374, y + i * 18), 2.8f, 34.9f, .41f, Silver, cap: Panel.Fan);
                }
            }
        }

        internal void Hangars()
        {
            // Layer the existing southwest overhaul sheds with projecting
            // door tracks, framed clerestories and rooftop ventilation lines.
            foreach (var (y, span) in new[] { (-1187, 170), (-1429, 193), (-1635, 195), (-1859, 232) })
            {
                Box(158.9f, y, 3.54f, span, 26.57f, .95f, Slate);
                Box(158.3f, y, 3.12f, span, 27.53f, .37f, Silver);
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    float v = y + sign * span / 4f;
                    for (int i = -3; i <= 3; ++i)
                    {
                        float bay = v + i * span / 15f;
                        Box(159.76f, bay, .57f, .84f, .29f, 26.32f, Silver);
                        Box(159.36f, bay, .37f, 1.11f, .23f, 3, Ochre);
                        Box(158.26f, bay, .4f, 3.02f, 25.89f, .33f, Pearl, Warm);
                        Box(159.94f, bay + span / 30f, .25f, span / 15f - 1.12f, 18.44f, 4.12f, Glass, 0x263640);
                    }
                    for (int i = -2; i <= 2; ++i)
                    {
                        float x = 230 + 24 * i;
                        Box(x, v, 5.24f, span * .42f, 35.29f, .74f, Steel);
                        Box(x, v, 4.54f, span * .42f, 36.03f, .28f, 0x63828e);
                        for (int j = -3; j <= 3; ++j) Box(x, v + j * 9, 5, .33f, 36.31f, .16f, Pearl);
                    }
                }
            }
        }
    }
}
