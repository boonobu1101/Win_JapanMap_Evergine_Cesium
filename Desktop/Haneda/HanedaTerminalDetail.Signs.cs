using System.Numerics;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        private void TerraceSigns()
        {
            // International terminal, observation deck. The lit letters have
            // open counters, so the glass and brackets show through at night.
            Box(-1057.7f, 41, 6.3f, 70, 22.28f, 3.62f, Slate);
            Box(-1057.28f, 41, 7.26f, 71.2f, 25.9f, .27f, Silver, roof: Panel.Roof);
            for (int i = 0; i < 20; ++i)
            {
                float y = 6 + i * 3.5f;
                Wall(new(-1054.5f, y + .12f), new(-1054.5f, y + 3.38f), 22.38f, 25.61f,
                    0x7393a4, i % 3 == 0 ? 0x904f29 : 0x5a4131, Panel.Glass);
                Box(-1054.28f, y + 1.75f, .2f, .16f, 26.17f, 1.54f, Slate);
                if (i % 4 == 0)
                    Box(-1053.7f, y + 1.75f, .23f, 2.7f, 25.75f, .15f, Pearl, Warm);
            }
            Box(-1054.28f, 41, .25f, 67.5f, 27.32f, .13f, Slate);
            Lettering("Tokyo International Airport", new(-1054.04f, 41), Y, 26.91f, .42f);
            // Landward corner, above the public entrance.
            Lettering("Terminal 3", new(-1215.33f, -85.5f), -Y, 26.99f, .42f);
        }

        // A small stroke alphabet for the two raised signs. This keeps the
        // labels readable at oblique angles without baking a large text image
        // or relying on Windows fonts when creating scenery off the UI thread.
        private void Lettering(string caption, Vector2 center, Vector2 right, float z, float unit)
        {
            static float Step(char c) => c switch { 'i' or 'l' or 'I' => 3, 'm' => 10.3f, 'r' or 't' => 5.3f,
                'T' or 'A' => 8.3f, '3' => 9, ' ' => 4, _ => 7.3f };
            var backing = new Vector3(Left(right) * .09f, -.065f / heightScale);
            float advance = 0;
            foreach (char c in caption) advance += Step(c);
            float pen = 1 - advance / 2;
            foreach (char c in caption)
            {
                float scale = c == '3' ? 1.36f : 1;
                Vector3 Point(Vector2 p) => new(center + right * (unit * (pen + p.X * scale)),
                    z + unit * p.Y * scale / heightScale);
                void Stroke(params ReadOnlySpan<(int X, int Y)> path)
                {
                    for (int i = 1; i < path.Length; ++i)
                    {
                        Vector2 a = new(path[i - 1].X, path[i - 1].Y), b = new(path[i].X, path[i].Y);
                        var dir = Vector2.Normalize(b - a);
                        var w = Left(dir) * .58f;
                        a -= dir * .35f;
                        b += dir * .35f;
                        Face(Point(a - w), Point(b - w), Point(b + w), Point(a + w), 0xffffff, 0xa69786);
                        w *= 1.3f;
                        Face(Point(a - w) + backing, Point(b - w) + backing,
                            Point(b + w) + backing, Point(a + w) + backing, Ink);
                    }
                }
                switch (c)
                {
                    case 'T': Stroke((0,8), (6,8)); Stroke((3,8), (3,0)); break;
                    case 'I': case 'l': Stroke((0,8), (0,0)); break;
                    case 'A': Stroke((0,0), (3,8), (6,0)); Stroke((1,3), (5,3)); break;
                    case 'a': Stroke((0,5), (1,6), (4,6), (5,5), (5,0));
                        Stroke((5,3), (1,3), (0,2), (0,1), (1,0), (4,0), (5,1)); break;
                    case 'e': Stroke((0,3), (5,3), (5,5), (4,6), (1,6), (0,5), (0,1), (1,0), (4,0), (5,1)); break;
                    case 'i': Stroke((0,6), (0,0)); Stroke((0,9), (0,8)); break;
                    case 'k': Stroke((0,8), (0,0)); Stroke((0,2), (5,6)); Stroke((2,4), (5,0)); break;
                    case 'm': Stroke((0,0), (0,6)); Stroke((0,5), (1,6), (3,6), (4,5), (4,0));
                        Stroke((4,5), (5,6), (7,6), (8,5), (8,0)); break;
                    case 'n': Stroke((0,0), (0,6)); Stroke((0,5), (1,6), (4,6), (5,5), (5,0)); break;
                    case 'o': Stroke((1,0), (0,1), (0,5), (1,6), (4,6), (5,5), (5,1), (4,0), (1,0)); break;
                    case 'p': Stroke((0,-2), (0,6)); Stroke((0,5), (1,6), (4,6), (5,5), (5,1), (4,0), (1,0), (0,1)); break;
                    case 'r': Stroke((0,0), (0,6)); Stroke((0,4), (2,6), (3,6)); break;
                    case 't': Stroke((1,8), (1,1), (2,0), (3,0)); Stroke((0,6), (3,6)); break;
                    case 'y': Stroke((0,6), (2,0)); Stroke((5,6), (2,-1), (1,-2), (0,-2)); break;
                    case '3': Stroke((0,7), (1,8), (4,8), (5,7), (5,5), (4,4), (2,4));
                        Stroke((4,4), (5,3), (5,1), (4,0), (1,0), (0,1)); break;
                }
                pen += Step(c);
            }
        }
    }
}
