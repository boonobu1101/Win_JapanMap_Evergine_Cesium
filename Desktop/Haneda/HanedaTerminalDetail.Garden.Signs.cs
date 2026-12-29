using System.Numerics;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        private void GardenPanel(Vector2 center, Vector2 normal, string text, float mid, float size, int backing)
        {
            float half = (text.Length * .43f + .21f) * size * (heightScale == 2 ? 1.34f : 1);
            var side = Left(normal) * half;
            Strip(center - side, center + side, .38f, mid - size * .59f, size * 1.18f, backing);
            GardenLetters(center + normal * .24f, normal, text, mid, size, 0xffffff, 0x978e74);
        }

        // Outlined strokes, with a return behind each face. Coordinates are
        // in a 10-unit em with the local origin at the top left. The long
        // vowel marks on the southeast pylon run vertically with the caption.
        private void GardenLetters(Vector2 center, Vector2 normal, string text, float mid, float size, int ink,
            int lamp, bool vertical = false)
        {
            Vector2 along = Left(normal);
            float horizontal = heightScale == 2 ? (vertical ? 1.72f : 1.34f) : 1;
            float upright = heightScale == 2 ? (vertical ? .94f : .78f) : 1;
            for (int i = 0; i < text.Length; i++)
            {
                float offset = (i - .5f * (text.Length - 1)) * size;
                Vector2 origin = vertical ? center : center + along * (offset * .85f * horizontal);
                float height = vertical ? mid - 1.1f * offset : mid;
                void LetterStroke(params ReadOnlySpan<(int x, int y)> path)
                {
                    Vector3 At(Vector2 p, float depth = 0) =>
                        new(origin + along * ((p.X - (vertical ? 5 : 3)) * size * horizontal * .1f) + normal * depth,
                            height + (5 - p.Y) * .1f * size * upright);
                    for (int j = 1; j < path.Length; ++j)
                    {
                        Vector2 a = new(path[j - 1].x, path[j - 1].y), b = new(path[j].x, path[j].y);
                        var d = Vector2.Normalize(b - a);
                        var w = Left(d) * (vertical ? .58f : .78f);
                        a -= .44f * d;
                        b += .44f * d;
                        Face(At(a + w), At(b + w), At(b - w), At(a - w), ink, lamp);
                        if (size < 1.2f) continue;
                        Face(At(a + w), At(b + w), At(b + w, -.12f), At(a + w, -.12f), Graphite);
                        Face(At(b - w), At(a - w), At(a - w, -.12f), At(b - w, -.12f), Graphite);
                    }
                }
                switch (text[i])
                {
                    case 'A': LetterStroke((0,10),(3,0),(6,10)); LetterStroke((1,7),(5,7)); break;
                    case 'B': LetterStroke((0,10),(0,0),(5,0),(6,1),(6,4),(5,5),(0,5));
                        LetterStroke((5,5),(6,6),(6,9),(5,10),(0,10)); break;
                    case 'D': LetterStroke((0,10),(0,0),(4,0),(6,2),(6,8),(4,10),(0,10)); break;
                    case 'E': LetterStroke((6,0),(0,0),(0,10),(6,10)); LetterStroke((0,5),(5,5)); break;
                    case 'F': LetterStroke((6,0),(0,0),(0,10)); LetterStroke((0,5),(5,5)); break;
                    case 'G': LetterStroke((6,2),(5,0),(1,0),(0,1),(0,9),(1,10),(6,10),(6,6),(4,6)); break;
                    case 'H': LetterStroke((0,0),(0,10)); LetterStroke((6,0),(6,10)); LetterStroke((0,5),(6,5)); break;
                    case 'I': LetterStroke((3,0),(3,10)); break;
                    case 'L': LetterStroke((0,0),(0,10),(6,10)); break;
                    case 'N': LetterStroke((0,10),(0,0),(6,10),(6,0)); break;
                    case 'O': case '0': LetterStroke((1,0),(5,0),(6,1),(6,9),(5,10),(1,10),(0,9),(0,1),(1,0)); break;
                    case 'P': case 'R': LetterStroke((0,10),(0,0),(5,0),(6,1),(6,4),(5,5),(0,5));
                        if (text[i] == 'R') LetterStroke((2,5),(6,10)); break;
                    case 'T': LetterStroke((0,0),(6,0)); LetterStroke((3,0),(3,10)); break;
                    case 'V': LetterStroke((0,0),(3,10),(6,0)); break;
                    case '1': LetterStroke((1,2),(3,0),(3,10)); LetterStroke((1,10),(5,10)); break;
                    case '2': LetterStroke((0,1),(1,0),(5,0),(6,1),(6,4),(0,9),(0,10),(6,10)); break;
                    case '3': LetterStroke((0,0),(6,0),(3,5),(5,5),(6,6),(6,9),(5,10),(0,10)); break;
                    case '4': LetterStroke((5,10),(5,0),(0,7),(6,7)); break;
                    case '5': LetterStroke((6,0),(0,0),(0,5),(5,5),(6,6),(6,9),(5,10),(0,10)); break;
                    case '6': LetterStroke((6,0),(1,0),(0,1),(0,9),(1,10),(5,10),(6,9),(6,6),(5,5),(0,5)); break;
                    case '7': LetterStroke((0,0),(6,0),(2,10)); break;
                    case '8': LetterStroke((1,0),(5,0),(6,1),(6,9),(5,10),(1,10),(0,9),(0,1),(1,0));
                        LetterStroke((0,5),(6,5)); break;
                    case '9': LetterStroke((0,10),(5,10),(6,9),(6,1),(5,0),(1,0),(0,1),(0,4),(1,5),(6,5)); break;
                    case '住': LetterStroke((3,0),(0,5)); LetterStroke((2,3),(2,10)); LetterStroke((6,0),(7,1));
                        LetterStroke((4,3),(10,3)); LetterStroke((4,6),(9,6)); LetterStroke((3,10),(10,10)); LetterStroke((7,3),(7,10)); break;
                    case '友': LetterStroke((0,2),(10,2)); LetterStroke((4,0),(3,6),(0,10));
                        LetterStroke((3,4),(9,4),(7,8),(4,10)); LetterStroke((4,5),(7,8),(10,10)); break;
                    case '不': LetterStroke((0,1),(10,1)); LetterStroke((6,1),(4,4),(0,7));
                        LetterStroke((5,3),(5,10)); LetterStroke((7,4),(10,7)); break;
                    case '動': LetterStroke((0,1),(5,0)); LetterStroke((0,2),(5,2)); LetterStroke((0,4),(5,4),(5,6),(0,6),(0,4));
                        LetterStroke((0,8),(5,8)); LetterStroke((0,10),(5,9)); LetterStroke((3,1),(3,9));
                        LetterStroke((6,3),(10,3),(9,10),(8,10)); LetterStroke((8,0),(7,7),(6,10)); break;
                    case '産': LetterStroke((5,0),(5,1)); LetterStroke((1,1),(9,1)); LetterStroke((3,2),(4,4));
                        LetterStroke((7,2),(6,4)); LetterStroke((10,4),(1,4),(1,7),(0,10)); LetterStroke((4,5),(3,7));
                        LetterStroke((4,6),(9,6)); LetterStroke((6,5),(6,10)); LetterStroke((4,8),(9,8)); LetterStroke((2,10),(10,10)); break;
                    case 'ホ': LetterStroke((1,3),(9,3)); LetterStroke((5,0),(5,10),(4,10));
                        LetterStroke((2,6),(0,9)); LetterStroke((8,6),(10,9)); break;
                    case 'テ': LetterStroke((2,1),(8,1)); LetterStroke((0,4),(10,4)); LetterStroke((6,4),(5,8),(2,10)); break;
                    case 'ル': LetterStroke((3,1),(2,7),(0,9)); LetterStroke((6,1),(6,9),(10,6)); break;
                    case 'ヴ': LetterStroke((1,6),(1,3),(9,3),(8,7),(4,10)); LetterStroke((5,1),(5,3));
                        LetterStroke((7,0),(8,1)); LetterStroke((9,0),(10,1)); break;
                    case 'ィ': LetterStroke((2,7),(6,5),(8,3)); LetterStroke((6,5),(6,10)); break;
                    case 'ラ': LetterStroke((2,1),(8,1)); LetterStroke((1,4),(9,4),(7,8),(3,10)); break;
                    case 'フ': LetterStroke((1,1),(9,1),(7,7),(3,10)); break;
                    case 'ォ': LetterStroke((2,5),(9,5)); LetterStroke((7,3),(7,10),(6,10)); LetterStroke((6,5),(2,9)); break;
                    case 'ン': LetterStroke((1,1),(4,3)); LetterStroke((1,9),(6,7),(10,2)); break;
                    case 'ー': LetterStroke((5,1),(5,9)); break;
                    case 'ヌ': LetterStroke((1,1),(9,1),(6,7),(1,10)); LetterStroke((3,4),(9,10)); break;
                }
            }
        }
    }
}
