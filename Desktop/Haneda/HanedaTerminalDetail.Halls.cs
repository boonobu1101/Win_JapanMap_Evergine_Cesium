using System.Numerics;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        internal void Terminals()
        {
            // T1: glazed truss passage to the north satellite. Its exposed
            // timber eaves, raised waiting room and PV array differ from T2.
            Gallery(new(275, 117), new(275, 286), 11, 11.7f, timber: true);
            Gallery(new(275, 282), new(251, 334), 11, 11.7f, timber: true);
            Gallery(new(251, 330), new(251, 656), 24, 13.6f, timber: true);
            for (int y = 336; y < 648; y += 13)
            {
                Box(251, y, 19.8f, 11.7f, 14.02f, .24f, Steel);
                for (int x = 243; x <= 260; x += 4)
                    Box(x, y, 3.81f, 11.54f, 14.26f, .14f, 0xced6db, roof: Panel.Solar);
                for (int k = -4; k <= 4; k += 4) Box(251, y + k, 19.96f, .13f, 14.4f, .09f, Silver);
            }

            // T2: staggered north pier and three-storey link. The raised top
            // pane strip on the apron side represents the photovoltaic glass.
            Gallery(new(765, 102), new(765, 396), 24, 16.4f, timber: false, trimOverhang: .02f);
            Gallery(new(765, 392), new(743, 469), 22, 16.4f, timber: false, trimOverhang: .02f);
            Gallery(new(743, 462), new(743, 639), 24, 16.4f, timber: false, trimOverhang: .02f);
            var link = Vector2.Normalize(new Vector2(-22, 77));
            for (int i = 0; i < 8; ++i)
            {
                var a = new Vector2(765, 392) + link * (i * 9 + 4);
                var b = a + link * 8.54f;
                Strip(a, b, 16.33f, 16.83f, .25f, Silver);
                Strip(a, b, 5.74f, 17.08f, .38f, Steel);
                Strip(a, b, 5.29f, 17.46f, .11f, 0x7295a3, roof: Panel.Curtain);
            }
            for (int y = 120; y < 395; y += 22)
            {
                Box(765, y, 17, 21, 16.83f, .13f, (y % 4 == 0) ? 0x7d905b : 0x728354);
                Box(759, y, 3.1f, 6.4f, 16.96f, .74f, Silver);
                Box(759, y, 2.7f, 6.1f, 17.7f, .19f, 0x6598ac, roof: Panel.Glass);
            }
            for (int y = 475; y < 639; y += 23)
            {
                Box(743, y, 18.2f, 15.8f, 16.83f, .17f, Steel);
                for (int i = -1; i <= 1; ++i)
                    Box(743 + 6 * i, y, 5.7f, 15.4f, 17, .18f, 0x607380, roof: Panel.Roof);
            }

            // Airside curtain walls below the existing awnings and flight decks.
            Frontage(218.1f, -639, -355, -1);
            Frontage(218.1f, -235, 47, -1);
            Frontage(781.9f, -583, 35, 1);
            Frontage(-1064.1f, -251, -106, 1);
            Frontage(-1065.1f, 184, 338, 1);
            for (int y = -564; y < -441; y += 36)
            {
                // V-columns at the landside edge of T2's international hall.
                Box(690, y, 1, 1, .1f, 15, Pearl);
                foreach (int side in new[] { -1, 1 })
                    Beam(new(690, y, 14.8f), new(691.7f, y + side * 9, 24.9f), .8f, 1.06f, Pearl);
            }
            Box(692, -518, 4.9f, 146, 24.9f, .74f, Silver);
            // Trace the existing five barrel roofs rather than putting a
            // second roof over the south international departure hall.
            for (int bay = 0; bay < 5; ++bay)
            {
                float start = -591 + bay * 29.2f;
                for (int i = 0; i < 12; ++i)
                {
                    static float Crown(float t) => 25 + 40 * t * (1 - t);
                    float t = i / 12f, u = (i + 1) / 12f;
                    float v = start + 29.2f * t, w = start + 29.2f * u;
                    foreach (float x in new[] { 692, 762 })
                    {
                        Beam(new(x, v, Crown(t)), new(x, w, Crown(u)), 1.12f, .46f, Silver);
                        if (i % 2 == 1) Box(x, v, .42f, .35f, 25, Crown(t) - 25, Pearl);
                    }
                }
                for (int i = 0; i < 2; ++i)
                {
                    float x = i == 0 ? 692 : 762;
                    Box(x, start + 14.6f, .59f, 24.43f, 27.7f, .28f, Steel);
                    Box(x, start + 14.6f, .69f, 17.81f, 31, .27f, Steel);
                }
            }
            ObservationDeck(270, -294, 30.08f, 109, upper: true);
            ObservationDeck(758, -313, 20.67f, 163, upper: false);
            InternationalHall();
        }

        private void Gallery(Vector2 a, Vector2 b, float width, float roof, bool timber, float trimOverhang = 0)
        {
            var direction = Vector2.Normalize(b - a);
            var side = Left(direction);
            var edge = side * (width / 2 + .05f);
            int bays = (int)MathF.Round(Vector2.Distance(a, b) / 4.5f);
            Strip(a, b, width, 5.32f, roof - 5.32f, Ink);
            // Keep the light fascia end caps clear of the dark wall ends.
            // Their planes otherwise coincide even with reversed depth.
            var overhang = direction * trimOverhang;
            Strip(a - overhang, b + overhang, width + .95f, 5.3f, .79f, Pearl);
            Strip(a, b, width + 2.3f, roof, .42f, 0xa9b0af);
            for (int i = 0; i < bays; ++i)
            {
                var p = Vector2.Lerp(a, b, (float)i / bays);
                var q = Vector2.Lerp(a, b, (i + 1f) / bays);
                if (i % 4 == 0)
                {
                    Strip(p - edge * .85f, p + edge * .85f, .74f, 4.83f, .48f, Steel);
                    foreach (int sign in new[] { -1, 1 })
                    {
                        var post = p + edge * (sign * .73f);
                        Box(post.X, post.Y, .93f, 1.1f, -.4f, 5.25f, Silver);
                    }
                }
                int light = (i * 13 % 7) switch { 1 or 2 => 0xf39349, 4 => 0x90979a, 6 => 0x231a19, _ => 0x92542e };
                int tint = (i % 5) switch { 1 or 2 => 0x7198a7, 4 => 0x4e8196, _ => 0x5b879c };
                Wall(q + edge, p + edge, 6.1f, roof - .39f, tint, light, Panel.Glass);
                Wall(p - edge, q - edge, 6.1f, roof - .39f, tint, light, Panel.Glass);
                if (timber)
                {
                    Strip(p - edge * 1.08f, p + edge * 1.08f, .31f, roof - .62f, .65f, Timber);
                    if (width < 15)
                    {
                        var offset = edge + side * .19f;
                        float left = i % 2 == 0 ? 6 : roof - .56f, right = i % 2 == 0 ? roof - .56f : 6;
                        Beam(new(p + offset, left), new(q + offset, right), .28f, .43f, Timber);
                        Beam(new(p - offset, left), new(q - offset, right), .28f, .43f, Timber);
                    }
                }
                else
                {
                    var offset = -edge - side * .06f;
                    Wall(p + offset, q + offset, 13, roof - .53f, 0xcad3d8, panel: Panel.Solar);
                }
                foreach (int sign in new[] { -1, 1 })
                {
                    var post = p + sign * (edge + side * .13f);
                    Box(post.X, post.Y, .22f, .26f, 6, roof - 6, timber ? Slate : Silver);
                }
            }
            foreach (int sign in new[] { -1, 1 })
            {
                var offset = sign * (edge + side * .13f);
                Strip(a + offset, b + offset, .29f, roof - .45f, .43f, timber ? Timber : Silver);
                Strip(a + offset, b + offset, .24f, roof - 3.8f, .19f, Pearl);
                var lip = sign * (edge + side * 1.06f);
                Strip(a + lip, b + lip, .16f, roof, .68f, Pearl);
            }
        }

        private void Frontage(float x, int begin, int end, int side)
        {
            // Recessed service doors alternate with equipment rooms below
            // the glazed terminal. The existing GLB provides the upper panes.
            for (int y = begin + 5; y < end - 4; y += 9)
            {
                Box(x, y, .63f, .42f, .15f, 17.34f, Silver);
                var panel = new Vector2(x + side * .2f, y - 4.4f);
                var along = Y * side;
                Wall(panel - along * 4.21f, panel + along * 4.21f, .1f, 3.61f, Silver, panel: Panel.Steel);
                panel.X += side * .06f;
                int bay = (y - begin) / 9;
                if (bay % 4 is 0 or 1)
                {
                    Wall(panel - along * 3.1f, panel + along * 2.1f, .11f, 3.42f, Silver, panel: Panel.Shutter);
                    Wall(panel + along * 2.38f, panel + along * 3.84f, .1f, 2.54f, Pearl, panel: Panel.Gate);
                    Wall(panel - along * 3.24f, panel + along * 2.24f, 3.42f, 3.61f, Pearl, panel: Panel.Caution);
                    Box(x + side * .53f, y - 4.4f - side * 3.31f, .39f, .32f, .1f, 1.25f, Ochre);
                    Box(x + side * .53f, y - 4.4f + side * 2.13f, .39f, .32f, .1f, 1.25f, Ochre);
                }
                else
                {
                    Wall(panel - along * 3.9f, panel + along * 1.25f, 2.25f, 3.42f, 0x6597a7, 0x859191, Panel.Glass);
                    Wall(panel + along * 1.64f, panel + along * 3.82f, .51f, 3.42f, Silver, panel: Panel.Vent);
                }
                Box(x + side * .5f, y - 4.4f, 1.43f, 7.8f, 8.16f, .24f, Pearl);
                Box(x + side * .21f, y - 4.4f, .7f, 7.82f, 12.96f, .21f, Silver);
                if (bay % 4 == 1)
                {
                    Box(x + side * .75f, y - 4.4f, 1.34f, 5.15f, 4.09f, .17f, Slate);
                    Box(x + side * 1.16f, y - 4.4f, .31f, 4.3f, 3.92f, .17f, Pearl, Warm);
                }
            }
        }

        private void ObservationDeck(float x, float y, float z, float span, bool upper)
        {
            if (upper)
            {
                // T1's roof terrace is reached by outdoor stairs from level 6.
                Box(x, y, 17.9f, span, 24.62f, 5.47f, Silver);
                for (int s = -1; s <= 1; s += 2)
                {
                    for (int j = -9; j <= 9; ++j)
                        Box(x + s * 9, y + j * 4, .19f, 3.76f, 26.42f, 2.53f, Glass, j % 3 == 0 ? Warm : 0x33484f);
                    Box(x + s * 9.1f, y, .8f, span, 29.74f, .43f, Pearl);
                    float v = y + s * 32;
                    for (int i = 0; i < 22; ++i)
                        Box(x - 10.3f, v + s * i * .45f, 2.8f, .49f, 24.58f, (i + 1) * .25f, Steel);
                    Beam(new(x - 11.6f, v, 25.78f), new(x - 11.6f, v + s * 9.6f, 31.3f), .14f, .14f, Pearl);
                }
            }
            Box(x, y, 17.1f, span, z, .16f, upper ? 0xb39c7d : 0x928e80);
            float start = y - span / 2;
            for (float v = start + 2; v < start + span; v += 4)
            {
                for (int s = -1; s <= 1; s += 2)
                {
                    if (upper) Box(x + s * 8.36f, v, .22f, .23f, z, 2.71f, Pearl);
                    else Box(x + s * 7.69f, v, .38f, .39f, z + .16f, .11f, Silver, 0x376aca);
                }
            }
            for (int s = -1; s <= 1; s += 2)
            {
                for (int i = 1; i <= 3; ++i)
                    Box(x + s * (upper ? 8.36f : 8.7f), y, .15f, span, z + i * .82f, .13f, Silver);
                for (float v = start + 14; v < start + span - 6; v += 19)
                {
                    Box(x + s * 3.7f, v, 1.7f, 3.61f, z + .16f, .55f, Slate);
                    Box(x + s * 3.7f, v, 1.86f, 3.84f, z + .71f, .16f, Timber);
                    Box(x + s * 3.7f, v + 4, 1.64f, 1.72f, z + .16f, .89f, Silver);
                    Drum(new(x + s * 3.7f, v + 4), .76f, z + 1.05f, .69f, 0x50694c, 8, .42f);
                }
            }
        }

        private void InternationalHall()
        {
            // T3: one swept roof rises towards the apron, with a slight lift
            // at the tips. The shell clears the older GLB's 34.26 m vaults.
            static float Height(float t) => 34.95f + 9.4f * (t - .32f) * (t - .32f);
            static float Lens(int n) => .28f + 4.26f * MathF.Sin(n * MathF.PI / 18);
            const float minY = -105, maxY = 184;
            for (int i = 0; i < 18; ++i)
            {
                float a = -1222 + 9 * i, b = a + 9, h = Height(i / 18f), k = Height((i + 1) / 18f);
                int zinc = 0xadaeab - 0x010101 * (i + i % 2 * 3);
                Beam(new(a, 39.5f, h), new(b, 39.5f, k), 293, .72f, zinc);
                for (int j = 0; j < 16; ++j)
                {
                    // GSI orthophotos show a narrow arcuate strip in each
                    // bay, tapering to both ends, with a silver folded edge.
                    float y = minY + j * 18 + 6;
                    Face(new(a, y, h + .79f), new(b, y, k + .79f), new(b, y + Lens(i + 1), k + 1.09f),
                        new(a, y + Lens(i), h + 1.09f), 0x536571);
                    Face(new(a, y + Lens(i), h + 1.09f), new(b, y + Lens(i + 1), k + 1.09f),
                        new(b, y + Lens(i + 1) + .98f, k + .75f), new(a, y + Lens(i) + .98f, h + .75f), Silver);
                }
                if (i > 0)
                {
                    if (i == 1) a = -1215;
                    if (i == 17) b = -1063;
                    Face(new(a, minY, 21.7f), new(b, minY, 21.7f), new(b, minY, k), new(a, minY, h),
                        0x6287a3, 0xc98d54, Panel.Curtain);
                    Face(new(b, maxY, 21.7f), new(a, maxY, 21.7f), new(a, maxY, h), new(b, maxY, k),
                        0x6287a3, 0xa5a08e, Panel.Curtain);
                    foreach (float y in new[] { minY, maxY })
                    {
                        Box(a, y, .4f, .46f, 22, h - 22, Silver);
                        Box((a + b) / 2, y, b - a, .36f, 28.65f, .28f, Steel);
                    }
                }
            }
            Box(-1139, 39.5f, 153, 290, 21.28f, .59f, Silver);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                float x = sign == 1 ? -1063 : -1215;
                float h = Height(sign == 1 ? 1 : 0);
                for (int i = 0; i < 64; ++i)
                {
                    float v = minY + i * (maxY - minY) / 64;
                    var a = new Vector2(x, v);
                    var b = new Vector2(x, v + (maxY - minY) / 64);
                    int light = (i % 7) switch { 2 or 3 => 0x624939, 5 => 0x474b4a, _ => 0xb46937 };
                    Wall(sign == 1 ? a : b, sign == 1 ? b : a, 21.8f, h + .15f,
                        i % 3 == 0 ? 0x587e99 : 0x6b9ba8, light, Panel.Curtain);
                    Box(x, v, .4f, .22f, 21.8f, h - 21.8f, Slate);
                    if (i % 4 != 2 || (sign < 0 && i < 8)) continue;
                    // Branching column at each nominal 18 m structural bay.
                    Box(x + sign * 1.8f, v, .83f, .83f, -.2f, 27.5f, Pearl);
                    foreach (int side in new[] { -1, 1 })
                        Beam(new(x + sign * 1.8f, v, 27), new(x + sign * 2, v + side * 5.7f, h), .53f, .7f, Pearl);
                }
                for (int z = 22; z < h; z += 4) Box(x, 39.5f, 1.1f, 289, z, .37f, Silver);
            }
            // Viewing terrace and continuous canopy over the north pier.
            Box(-1055, 41, 18, 121, 21.45f, .82f, Silver);
            Box(-1046, 41, .19f, 121, 24.55f, .19f, Pearl);
            for (int y = -19; y < 103; y += 4)
            {
                Box(-1046, y, .22f, .22f, 22.2f, 2.43f, Steel);
                Box(-1054.7f, y, 16.8f, 3.92f, 22.27f, .06f, 0x998676, roof: Panel.Steel);
                if ((y + 19) % 12 == 0) Box(-1046, y, .24f, .24f, 22.89f, .31f, Pearl, Warm);
            }
            TerraceSigns();
            Box(-982, 405.8f, 501, .8f, 14.8f, .7f, Silver);
            for (int x = -1229; x < -735; x += 12)
            {
                Box(x, 406, .46f, .62f, .1f, 15.6f, Pearl);
                Box(x + 5, 406, 11.8f, 2.71f, 9.21f, .3f, Silver);
                Box(x + 5, 407.39f, 9.28f, .21f, 9.33f, .16f, Pearl, Warm);
            }
        }
    }
}
