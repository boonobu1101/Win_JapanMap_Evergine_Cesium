using System.Numerics;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        private void GardenSpa()
        {
            var axis = Vector2.Normalize(RiverKnee - PremierTip);
            var inland = -Left(axis);
            Vector2 At(float x, float y) => PremierTip + x * axis + y * inland;
            // The dark pier is the only wall with a tall vertical inscription.
            Strip(At(-.45f, 13.18f), At(51, 13.18f), 4.1f, -.24f, 47.12f, Graphite);
            GardenLetters(At(-.59f, 13.18f), -axis, "住友不動産 ホテル ヴィラフォンテーヌ",
                32.64f, 1.24f, Pearl, 0xad9f94, vertical: true);
            for (int i = 0; i < 11; ++i)
            {
                float z = 6.97f + i * 3.2f;
                if (i == 3) continue;
                bool lobby = i == 2;
                Wall(At(-.07f, 0), At(-.07f, 11.16f), z - .51f, z + (lobby ? 5.73f : 2.48f),
                    i is >= 1 and <= 7 ? Graphite : Zinc);
                Wall(At(-.15f, lobby || i == 10 ? .48f : 8), At(-.15f, lobby ? 6.84f : 10.95f),
                    z, z + (lobby ? 4.94f : 1.95f), 0x558798, i % 3 == 2 ? 0x99562b : 0, Panel.Glass);
            }
            // Two glass pavilions with dark spandrels and a narrow line of
            // light under the eaves. The notches between them face the river.
            foreach (var (first, last) in new[] { (12f, 54f), (69f, 90.75f) })
            {
                var a = At(first, 7.42f);
                var b = At(last, 7.42f);
                Strip(a, b, 12.95f, 41.4f, 6.57f, Graphite);
                Strip(a - axis * .3f, b + axis * .3f, 14.17f, 47.97f, .23f, Graphite);
                Strip(a + axis * .45f, b - axis * .45f, 12.84f, 48.2f, .1f, Silver, roof: Panel.Roof);
                int panes = (int)MathF.Round((last - first) / 2.6f);
                for (int j = 0; j < panes; j++)
                {
                    float u = first + (last - first) * (j + .035f) / panes;
                    float v = first + (last - first) * (j + .965f) / panes;
                    Wall(At(v, .87f), At(u, .87f), 41.65f, 47.39f, 0x375c65,
                        j % 5 == 1 ? 0x85432a : 0x603313, Panel.Glass);
                    Wall(At(u, 14), At(v, 14), 42.25f, 46.1f, Silver, panel: Panel.Vent);
                }
                Strip(At(first, .78f), At(last, .78f), .22f, 47.56f, .17f, Pearl, 0x9a6b41);
            }
            // Open-air baths. Warm cypress screens and a coping around each
            // stone basin contrast with the dark glazed pavilion.
            foreach (var (first, last) in new[] { (.36f, 11.99f), (54.01f, 68.98f) })
            {
                float span = last - first;
                void Band(float from, float to, float y, float width, float z, float h, int color, int light = 0)
                    => Strip(At(first + from, y), At(first + to, y), width, z, h, color, light);
                Band(0, span, 6, 11.92f, 41.4f, .23f, 0x796552);
                Band(0, span, .18f, .23f, 41.63f, 1.15f, 0x526f78);
                Band(0, span, .18f, .24f, 42.78f, .1f, Bronze);
                Band(.32f, span - .32f, 3.25f, 3.39f, 41.63f, .37f, 0x4e4b46);
                Band(.63f, span - .63f, 3.25f, 2.95f, 42, .06f, 0x548785, 0x1a1c12);
                Band(0, span, 10.48f, .52f, 41.63f, 4.46f, 0x694321);
                Band(0, span, 8, 6.54f, 46.09f, .27f, Graphite);
                Band(0, span, 9.99f, .16f, 41.76f, .19f, Timber, 0xa7490c);
                for (float x = .2f; x < span; x += .63f)
                {
                    Band(x, x + .22f, 10.12f, .29f, 41.72f, 4.34f, Timber, 0x572508);
                    if (x < span - 1.4f)
                    {
                        float glint = 3.25f + MathF.Sin(x * 7.11f) * .93f;
                        Band(x, x + .14f, glint, .54f, 42.063f, .02f, 0x84a9a6, 0x302912);
                    }
                }
                for (float x = .21f; x < span; x += 1.43f)
                    Band(x, x + .09f, .18f, .28f, 41.63f, 1.24f, Graphite);
                for (int i = 0; i < 3; i++)
                    Band(1.18f, 4.46f, 5.45f + i * .44f, .46f, 41.63f, .14f * (i + 1), Bronze);
            }
            // Airport-facing crown sign and light aluminium plant enclosure.
            var edge = Vector2.Normalize(GardenBack - GardenFront);
            var outwards = -Left(edge);
            var center = GardenFront + edge * 38;
            var p = center - edge * 35.8f;
            var q = center + edge * 35.8f;
            for (int i = 0; i < 19; ++i)
                Wall(Vector2.Lerp(p, q, (i + .02f) / 19) + outwards * .24f,
                    Vector2.Lerp(p, q, (i + .98f) / 19) + outwards * .24f,
                    42.1f, 44.22f, 0x63889c, 0x724223, Panel.Glass);
            Wall(p + outwards * .27f, q + outwards * .27f, 44.23f, 46.92f, Limestone);
            Strip(p - outwards * 2.47f, q - outwards * 2.47f, 5.29f, 46.92f, .19f, Silver);
            GardenLetters(center + outwards * .4f, outwards, "VILLA FONTAINE", 45.61f,
                1.89f, 0x263037, 0xbb8a44);
        }
    }
}
