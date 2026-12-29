using System.IO;
using System.Numerics;
using System.Text.Json;
using CommonGeoRenderer.Native;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    // The coarse T1 terminal has four full-depth bays and an enclosed glass
    // hall across both lanes. Preserve its barrel roof, wall materials and UVs.
    // Work on a copy so the standard view can continue using the original GLB.
    internal static SceneryMesh FitTerminalForecourts(SceneryMesh mesh, float heightScale)
    {
        var vertices = (Vector4[])mesh.Vertices.Clone();
        for (int i = 0; i < vertices.Length; i += 2)
        {
            ref var v = ref vertices[i];
            float x = C * v.X + S * v.Y;
            float y = C * v.Y - S * v.X;
            if (x is >= 618 and <= 718 && y is >= -726 and <= -654)
            {
                // Hold the southern face fixed. The old 71 m deep annex
                // overlaps the return curve from T2 to the south bridge.
                float move = (y + 725.5f) * (14.5f / 71);
                v.X += move * S;
                v.Y -= move * C;
            }
            else if (x is > 297.3f and < 309 && T1Bay(y))
            {
                float move = (297.3f - x) * .82f;
                v.X += move * C;
                v.Y += move * S;
            }
            else if (v.Z == 0 && (Math.Abs(y + 336) < .05f || Math.Abs(y + 252) < .05f)
                && (Math.Abs(x - 293) < .05f || Math.Abs(x - 327) < .05f))
                v.Z = 11.85f * heightScale;
        }
        return mesh with { Vertices = vertices };
    }

    private static bool T1Bay(float y) => y is >= -542 and <= -510 or >= -466 and <= -434
        or >= -156 and <= -124 or >= -81 and <= -49;

    private sealed partial class Model
    {
        private const float Arrival = .22f, Departure = 6.45f;
        private const int Asphalt = 0x494c50, WhiteLine = 0xf6f4e7, Paving = 0xb2b1a8;
        private const int T1Red = 0xac3331, T2Blue = 0x1464a5, Lamp = 0xffecc3;

        // In both directions the terminal is on the driver's left. T1 heads
        // north and T2 south. Distances from the kerb are positive into traffic.
        private readonly record struct Front(bool First)
        {
            internal int Sign => First ? 1 : -1;
            internal Vector2 Forward => Sign * Y;
            internal Vector2 Outward => Sign * X;
            internal int Accent => First ? T1Red : T2Blue;
            internal float WallX => First ? 297 : 694.5f;
            internal float UpperX => First ? 301.45f : 689.15f;
            internal float LowerX => First ? 313.8f : 681.5f;
            internal Vector2 At(bool upper, float y, float distance = 0) =>
                new((upper ? UpperX : LowerX) + Sign * distance, y);
        }

        internal void TerminalForecourts()
        {
            var file = Path.Combine(AppContext.BaseDirectory, "JapanMap", "scenery", "haneda-detail", "forecourts.json");
            using var data = JsonDocument.Parse(File.ReadAllBytes(file));
            ApproachRoads(data.RootElement.GetProperty("approaches"));
            TerminalFront(new Front(true), data.RootElement.GetProperty("stands1"));
            TerminalFront(new Front(false), data.RootElement.GetProperty("stands2"));
            LightCone();
        }

        private void TerminalFront(Front f, JsonElement stops)
        {
            token.ThrowIfCancellationRequested();
            float from = f.First ? -553 : -580, to = f.First ? -41 : 22;
            float lowFrom = f.First ? -538.4f : -522, lowTo = f.First ? -59.1f : -95;
            float lowerWidth = Math.Abs(f.LowerX - f.WallX);
            float upperWidth = Math.Abs(f.UpperX - f.WallX);

            // The high deck is also the ceiling over the arrivals concourse.
            void Slab(bool high, float offset, float width, float z, float height, int color, int emission = 0,
                Panel paving = Panel.Plain)
            {
                float a = high ? from : lowFrom, b = high ? to : lowTo;
                float x = f.At(high, 0, offset).X;
                if (paving == Panel.Plain)
                {
                    Box(x, (a + b) / 2, width, b - a, z, height, color, emission);
                    return;
                }
                float west = x - width / 2, east = x + width / 2, top = z + height;
                Wall(new(west, b), new(west, a), z, top, color);
                Wall(new(east, a), new(east, b), z, top, color);
                Wall(new(west, a), new(east, a), z, top, color);
                Wall(new(east, b), new(west, b), z, top, color);
                if (high) Face(new(west,a,z), new(west,b,z), new(east,b,z), new(east,a,z), Steel);
                int rows = (int)MathF.Ceiling((b - a) / (paving == Panel.Blocks ? 8 : 18));
                int cols = paving == Panel.Blocks && width > 10 ? 2 : 1;
                for (int col = 0; col < cols; col++)
                for (int row = 0; row < rows; row++)
                {
                    float l = west + col * width / cols, r = west + (col + 1) * width / cols;
                    float p = float.Lerp(a, b, (float)row / rows), q = float.Lerp(a, b, (row + 1f) / rows);
                    Face(new(l,p,top), new(r,p,top), new(r,q,top), new(l,q,top), color, emission, paving);
                }
            }
            Slab(false, 7.75f, 15.5f, -.24f, Arrival + .24f, Asphalt, 0x0a0b0c, Panel.Tarmac);
            Slab(false, -lowerWidth / 2, lowerWidth, -.24f, Arrival + .4f, Paving, 0x231f18, Panel.Blocks);
            Slab(false, -.16f, .32f, Arrival, .18f, Pearl, 0x39342d);
            Slab(false, -1.45f, .33f, Arrival + .16f, .025f, 0xe3c35d);
            Slab(false, -lowerWidth + 2.2f, .35f, Arrival + .16f, .025f, 0xe3c35d);
            Slab(true, 5.8f, 11.6f, Departure - .91f, .91f, Asphalt, 0x0a0b0c, Panel.Tarmac);
            Slab(true, -upperWidth / 2, upperWidth, Departure - .91f, 1.08f, 0xb7b9b8, 0x272520, Panel.Blocks);
            Slab(true, -.19f, .38f, Departure, .2f, Pearl);
            Slab(true, -1.23f, .34f, Departure + .17f, .026f, 0xf0cb6d);
            Slab(true, 11.31f, .58f, Departure - .94f, 1.63f, 0xbac3c7);
            Slab(true, 11.33f, .63f, Departure + .69f, .14f, Pearl);
            Slab(true, 11.63f, .1f, Departure - .77f, .39f, Steel);
            Slab(true, 11.69f, .08f, Departure - .29f, .15f, 0xedebe2, 0x6a5942);
            for (int i = 0; i < 4; i++)
                Slab(true, 1.4f + i * 2.77f, .38f, Departure - 1.22f, .36f, Steel);

            for (int i = 0; i < 2; ++i)
            {
                bool high = i == 1;
                int lanes = high ? 3 : f.First ? 4 : 5;
                float width = high ? 11.6f : 15.5f;
                float z = high ? Departure : Arrival;
                float a = high ? from : lowFrom, b = high ? to : lowTo;
                for (int j = 1; j < lanes; j++)
                {
                    float x = j * width / lanes;
                    for (float y = a + 4; y < b - 4; y += 6)
                        Paint(f.At(high, y, x), f.At(high, y + 3, x), j == 1 ? .21f : .14f, z + .038f);
                }
                Paint(f.At(high, a, .32f), f.At(high, b, .32f), .14f, z + .04f, 0xe8b644);
                float edge = width - (high ? .96f : .36f);
                if (high)
                    Paint(f.At(true, a, edge), f.At(true, b, edge), .16f, z + .04f);
                else
                {
                    float start = a;
                    foreach (var gap in f.First ? new[] { (-466,-454), (-410,-356), (-242,-193), (-155,-143) }
                                                : new[] { (-446,-359) })
                    {
                        Paint(f.At(false, start, edge), f.At(false, gap.Item1, edge), .16f, z + .04f);
                        start = gap.Item2;
                    }
                    Paint(f.At(false, start, edge), f.At(false, b, edge), .16f, z + .04f);
                }
                foreach (float y in new[] { -494, -387, -258, -126 })
                    for (int lane = 1; lane < lanes; ++lane)
                        Arrow(f.At(high, y, (lane + .5f) * width / lanes), f.Forward, z);
            }

            // Portal piers stand behind the stops, with a cantilever over the
            // first arrival lane on T2. The underside clears 4.9 m at full scale.
            for (float position = from + 6; position <= to; position += 18.7f)
            {
                // Keep the ticket displays clear of the two nearest T2 columns.
                float y = !f.First && (Math.Abs(position + 425) < 1.3f || Math.Abs(position + 388) < 1.3f)
                    ? position + 2.8f : position;
                float inner = f.UpperX - f.Sign * .84f;
                float outer = f.LowerX - f.Sign * 2.12f;
                Box(inner, y, .82f, 1.02f, -.3f, 5.69f, 0xaaaead);
                Box(outer, y, .92f, 1.16f, -.3f, 5.69f, 0xb4b9b7);
                Box(outer, y, 1.11f, 1.31f, .15f, .72f, Slate, walls: Panel.Caution);
                float end = f.At(true, y, 11.3f).X;
                Box((inner + end) / 2, y, Math.Abs(inner - end), 1.24f, 5.16f, .47f, Silver);
                Box(f.UpperX + f.Sign * 3.6f, y + 6, 4.2f, .29f, 5.44f, .11f, Pearl, 0xc6a675);
                if (y >= lowFrom && y <= lowTo)
                    Paint(f.At(false, y, -.34f), f.At(false, y, -lowerWidth), .074f, Arrival + .17f, 0x858887);
            }
            for (float y = from + 8; y < to; y += 31)
            {
                if (f.First && y is > -340 and < -247) continue;
                if (f.First ? Math.Abs(y + 424) < 6 || Math.Abs(y + 167) < 6 :
                              Math.Abs(y + 154) < 6 || Math.Abs(y + 443) < 6) continue;
                RoadLamp(f.At(true, y, 11.32f), -f.Outward, Departure + .83f);
            }

            EntranceCanopies(f, from, to);
            ArrivalLobby(f);
            CurbStops(f, stops);
            ApproachSigns(f);
        }

        private void EntranceCanopies(Front f, float from, float to)
        {
            float width = Math.Abs(f.UpperX - f.WallX);
            // Glazed bays at T2, metal ribs over the T1 drop-off. Keep out
            // of the terminal centre roof and the pedestrian bridge soffits.
            for (float y = from; y < to; y += 8)
            {
                float end = Math.Min(y + 8, to);
                if (end - y < .2f) continue;
                if (!f.First || y < -336 || end > -252)
                {
                    bool glass = !f.First && (y > -331 && y < -255 || y > -188 && y < -138);
                    float x = (f.WallX + f.UpperX) / 2 + f.Sign * .44f;
                    Box(x, (y + end) / 2, width + 1, end - y, 11.09f, .28f, glass ? 0x80a7b5 : Pearl,
                        roof: glass ? Panel.Curtain : Panel.Roof);
                    Box(f.UpperX + f.Sign * .93f, (y + end) / 2, .21f, end - y, 10.91f, .5f, Pearl);
                    Box(x, y, width + 1.3f, .14f, 10.81f, .29f, Silver);
                    Box(f.UpperX - f.Sign * .93f, y + 1.7f, .15f, 3.12f, 10.96f, .14f, Pearl, 0xe7cc91);
                }
                // Sliding glass vestibules and entrance numbers are added separately.
                float px = f.WallX + f.Sign * .24f;
                Wall(new(px,y), new(px,end), .47f, 4.64f, 0x66818d, 0x684e35, Panel.Curtain);
                Wall(new(px,y), new(px,end), Departure + .22f, 10.72f, 0x617a8d, 0x6c5942, Panel.Glass);
            }
            if (f.First)
            {
                for (int y = -336; y <= -252; y += 14)
                {
                    Box(312.4f, y, 30.6f, .55f, 11.6f, .55f, Pearl);
                    Box(312.4f, y, 30.6f, .21f, 11.5f, .12f, Pearl, 0x82734f);
                    Box(327, y, .44f, .55f, 11.94f, 1.06f, Silver);
                    Box(312.74f, y, .57f, .55f, Departure + .76f, 4.47f, Pearl);
                    Beam(new(312.74f, y, 9.53f), new(321, y, 11.61f), .35f, .34f, Silver);
                }
            }
        }

        private void ArrivalLobby(Front f)
        {
            // Follow the 1F platform map. The entrances, tactile paths and
            // ticket kiosks are distinct from the numbered roadside stops.
            float[] doors = f.First ? [-463,-404,-337,-304,-281,-240,-196,-130] :
                [-139,-205,-242,-291,-345,-392,-458];
            for (int i = 0; i < doors.Length; i++)
            {
                float y = doors[i];
                var p = new Vector2(f.First && T1Bay(y) ? 299.94f : f.WallX + f.Sign * .89f, y);
                var along = f.Forward;
                var front = f.Outward;
                Strip(p - along * 3.56f, p + along * 3.56f, 1.08f, .38f, 3.53f, Pearl);
                for (int j = -1; j < 2; j++)
                {
                    var pane = p + .57f * front + 2.29f * j * along;
                    Wall(pane - 1.09f * along, pane + 1.09f * along, .43f, 3.13f, 0x527387,
                        j == 0 ? 0x8b6e44 : 0x58452e, Panel.Glass);
                    Wall(pane - 1.09f * along + .03f * front, pane + 1.09f * along + .03f * front,
                        1.38f, 1.54f, f.Accent);
                }
                Strip(p - 3.62f * along, p + 3.62f * along, 1.25f, 3.2f, .85f, f.Accent);
                var label = p + front * .66f;
                RoadText(f.First ? "T1" : "T2", new(label - 1.4f * along, 3.61f), along, Up / heightScale,
                    .14f, Pearl, Lamp);
                RoadText((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), new(label + along, 3.61f),
                    along, Up / heightScale, .13f, Pearl, Lamp);
                Paint(p + front * .66f, f.At(false, y, -1.47f), .36f, .423f, 0xe9c352);
                if (i != 1 && i != doors.Length - 2) continue;
                var island = p + front * 4.1f - along * 5.6f;
                Strip(island - along * 2.1f, island + along * 2.1f, .98f, .38f, 2.12f, Steel);
                Strip(island - along * 2.26f, island + along * 2.26f, 1.4f, 2.48f, .67f, 0x1d455e);
                RoadText("BUS", new(island + front * .75f, 2.81f), along, Up / heightScale, .114f, Pearl, Lamp);
                for (int j = -1; j <= 1; ++j)
                {
                    var panel = island + front * .53f + along * (j * 1.34f);
                    Wall(panel - along * .53f, panel + along * .53f, 1.18f, 2.29f, 0x84bad6, 0x3b665f, Panel.Glass);
                    Strip(panel - along * .52f, panel + along * .52f, .49f, 1.1f, .14f, Ink);
                }
            }
        }

        private void LightCone()
        {
            // The circular cap of the T2 atrium is visible from both access
            // roads. Its ring of roof openings follows the aerial photograph.
            var center = new Vector2(715, -290);
            Drum(center, 19.3f, 24.94f, 2.13f, 0x8eabb5, 48, emission: 0x754a28, walls: Panel.Curtain);
            Drum(center, 19.8f, 27.07f, .57f, Pearl, 48);
            for (int i = 0; i < 11; i++)
            {
                var p = center + Polar(MathF.Tau * i / 11) * 11.3f;
                Drum(p, 1.59f, 27.64f, .41f, 0x86939a, 10);
                Disc(new(p, 28.08f), Vector3.UnitX * 1.21f, Vector3.UnitY * 1.21f, 10, Glass, Cool, Panel.Glass);
            }
        }
    }
}
