using System.Numerics;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        // Local metres, including the chamfers. See docs/haneda-parking.md for
        // the floor plans and how they were aligned with the older terminal GLBs.
        private readonly record struct Garage(int Number, float West, float East, float South, float North,
            int Floors, float LobbyY, float RampY, float EntranceY, float ExitY)
        {
            internal bool Annex => RampY == 0;
            internal int Side => Number <= 2 ? -1 : 1;
            internal float Front => Side < 0 ? West : East;
            internal float Rear => Side < 0 ? East : West;
            internal float Center => (West + East) * .5f;
            internal float Roof => ParkingLevel(Floors);
            internal int Accent => Number <= 2 ? 0xb52b43 : 0x1672ae;
        }

        private static readonly Garage[] Garages =
        [
            new(1, 347, 412, -542, -354, 6, -424, -465, -464, -456),
            new(2, 349, 414, -239,  -50, 6, -167, -166, -141, -145),
            new(3, 576, 637, -241,  -41, 7, -154,  -68, -105,  -87),
            new(4, 579, 639, -500, -350, 8, -443, -469, -490, -443),
            new(4, 590, 638, -606, -519, 6, -541,    0, -592, -525)
        ];

        // Keep the fourth-floor bridge above the departures lanes, then tighten
        // the spacing on the upper floors. Height scaling is done once in Vertex.
        private static float ParkingLevel(int deck) => deck <= 4 ? .3f + (deck - 1) * 3.95f : 12.15f + (deck - 4) * 3.15f;

        internal void ParkingStructures(bool connectors)
        {
            foreach (var g in Garages)
            {
                token.ThrowIfCancellationRequested();
                GarageShell(g);
                GarageRoof(g);
                GarageLobby(g);
                GarageAccess(g);
                if (connectors && !g.Annex) TerminalWalkway(g);
            }
            AnnexLinks();
        }

        private void GarageShell(Garage g)
        {
            const float clip = 4;
            float l = g.West, r = g.East, b = g.South, t = g.North;
            ReadOnlySpan<Vector2> perimeter =
            [
                new(l + clip, b), new(r - clip, b), new(r, b + clip), new(r, t - clip),
                new(r - clip, t), new(l + clip, t), new(l, t - clip), new(l, b + clip)
            ];
            for (int edge = 0; edge < perimeter.Length; ++edge)
            {
                var a = perimeter[edge];
                var b1 = perimeter[(edge + 1) % perimeter.Length];
                var d = b1 - a;
                var outward = -Left(Vector2.Normalize(d));
                bool corner = edge % 2 == 1;
                bool linked = g.Number == 4 && edge == (g.Annex ? 4 : 0);
                int bays = Math.Max(1, (int)MathF.Round(d.Length() / 8.2f));
                Vector2 At(float bay, float offset) => a + d * (bay / bays) + outward * offset;
                void Railing(float bottom, float top, int rgb, bool open)
                {
                    if (!open)
                    {
                        Wall(a, b1, bottom, top, rgb);
                        return;
                    }
                    // Open the parapet at the P4 links, including the upper
                    // road that leads straight onto the roof of the annex.
                    Wall(a, new(g.Annex ? 610 : 602, a.Y), bottom, top, rgb);
                    Wall(new(g.Annex ? 602 : 610, a.Y), b1, bottom, top, rgb);
                }
                // Set the dark openings back from the spandrel and ribs. The deck
                // fronts project just beyond the concrete and cast narrow shadows.
                Wall(a, b1, -.3f, .3f, Slate);
                for (int floor = 1; floor < g.Floors; ++floor)
                {
                    float z = ParkingLevel(floor);
                    float top = ParkingLevel(floor + 1);
                    Wall(At(0,-1.2f), At(bays,-1.2f), z, top, 0x23313b, 0x0a1016);
                    Wall(a, b1, top - .58f, top, 0xdadcd8);
                    Wall(At(0,.02f), At(bays,.02f), top - .18f, top, g.Number == 4 ? 0x4282ad : Steel);
                    Face(new(a,z), new(b1,z), new(At(bays,-1.25f),z), new(At(0,-1.25f),z), Slate);
                    Face(new(b1,top-.58f), new(a,top-.58f), new(At(0,-1.25f),top-.58f),
                        new(At(bays,-1.25f),top-.58f), 0x637380);
                    if (floor > 1)
                    {
                        bool open = linked && floor is >= 3 and <= 6;
                        Railing(z, z + .43f, Silver, open);
                        Railing(z + .76f, z + .84f, Pearl, open);
                    }
                    else if (!corner)
                    {
                        // The ground-floor access recesses interrupt the curb.
                        for (int i = 0; i < bays; ++i)
                        {
                            var p = At(i + .5f,0);
                            if (Math.Abs(p.Y - g.EntranceY) < 12 || Math.Abs(p.Y - g.ExitY) < 9) continue;
                            Wall(At(i,0), At(i + 1,0), z, z + .58f, Silver);
                        }
                    }
                    if (corner)
                    {
                        Wall(At(0,-.16f), At(1,-.16f), z, top-.58f, Silver, 0, Panel.Vent);
                        continue;
                    }
                    for (int i = 0; i < bays; ++i)
                    {
                        int k = i * 59 + floor * 23 + edge * 13 + g.Number;
                        if (k % 6 == 0) continue;
                        Wall(At(i+.15f,-.64f), At(i+.77f,-.64f), top - .92f, top - .78f,
                            0xc0cfce, k % 5 == 0 ? 0x735638 : 0x6c7978);
                        if (floor > 1 && k % 3 != 0)
                            Wall(At(i+.3f,-.92f), At(i+.71f,-.92f), z+.44f, z+.7f, Steel);
                    }
                }
                Railing(g.Roof, g.Roof + .81f, 0xc6cac7, linked && g.Annex);
                Railing(g.Roof + .98f, g.Roof + 1.07f, Silver, linked && g.Annex);
                for (int j = 0; j < bays; ++j)
                {
                    var p = At(j,-.13f);
                    bool gate = MathF.Abs(p.X - g.Rear) < 1 && MathF.Abs(p.Y - g.EntranceY) < 5.6f ||
                        MathF.Abs(p.X - g.Front) < 1 && MathF.Abs(p.Y - g.ExitY) < 2.8f;
                    float start = gate ? ParkingLevel(2) - .58f : -.1f;
                    if (linked && Math.Abs(p.X - 606) < 4.25f)
                    {
                        Box(p.X, p.Y, .65f, .65f, start, ParkingLevel(3) - start, Pearl);
                        if (g.Annex) continue;
                        start = ParkingLevel(7) - .58f;
                    }
                    Box(p.X, p.Y, .65f, .65f, start, g.Roof + 1.19f - start, Pearl);
                }
            }
        }

        private void GarageLobby(Garage g)
        {
            float width = g.Annex ? 12 : g.Number switch { 4 => 33, 3 => 26, _ => 18 };
            float mid = g.Front - g.Side * 1.55f;
            float front = g.Front + g.Side * 2.28f;
            var normal = X * g.Side;
            float y = g.LobbyY;
            float z = g.Roof + 3.85f;
            Box(mid, y, 7.6f, width, 0, z, Silver, walls: Panel.Steel, roof: Panel.Roof);
            int panels = (int)(width / 4);
            for (int j = 0; j < panels; j++)
            {
                float y0 = y - width / 2 + width * j / panels;
                float y1 = y0 + width / panels;
                for (int floor = 1; floor <= g.Floors; ++floor)
                {
                    float low = ParkingLevel(floor);
                    float high = floor == g.Floors ? z : ParkingLevel(floor+1);
                    Wall(new(front, y0+.09f), new(front, y1-.09f), low+.09f, high-.1f,
                        0x86a9be, (j + floor) % 4 == 1 ? 0x705137 : 0x3b505f, Panel.Curtain);
                }
            }
            Box(mid, y, 8.46f, width+.8f, z, .27f, Pearl, roof: Panel.Roof);
            Box(mid, y, 3.15f, width * .6f, z+.27f, .6f, Steel, walls: Panel.Vent);
            GarageSign(new(front + .19f * g.Side, y), normal, z - 2.25f, 7.6f, 3.72f, g);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                float endY = sign > 0 ? g.North : g.South;
                GarageSign(new(g.Center, endY + sign * .68f), Y * sign, g.Roof - 2.2f, 7.6f, 3.9f, g);
                var stair = new Vector2(g.Rear + g.Side * 3.18f, endY - sign * 12);
                Box(stair.X, stair.Y, 6, 8, g.Roof, 3.14f, Silver, walls: Panel.Steel, roof: Panel.Roof);
                Box(stair.X + g.Side * 3.06f, stair.Y, .18f, 2.3f, g.Roof, 2.64f, Slate, walls: Panel.Shutter);
                Box(stair.X + g.Side * 3.22f, stair.Y, .55f, 2.72f, g.Roof + 2.64f, .13f, Pearl, Warm);
            }
        }
    }
}
