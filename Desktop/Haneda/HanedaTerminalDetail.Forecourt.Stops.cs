using System.Numerics;
using System.Text.Json;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        private void CurbStops(Front f, JsonElement stops)
        {
            int firstBus = f.First ? 3 : 4;
            int lastBus = f.First ? 16 : 17;
            int shuttle = f.First ? 8 : 9;
            for (int i = 0; i < stops.GetArrayLength(); ++i)
            {
                int number = f.First ? i : i + 1;
                float y = stops[i].GetSingle();
                bool bus = number >= firstBus && number <= lastBus;
                bool hire = f.First ? number is 0 or 19 : number == 1;
                string service = bus ? "BUS" : hire ? "CAR" : !f.First && number == 18 ? "" : "TAXI";
                int color = !bus ? 0x226964 : number == shuttle ? 0xf5ba29 :
                    number < shuttle ? 0xc46525 : 0x9a3732;
                var p = f.At(false, y, -.72f);
                StopPost(p, f, number, color, service);
                var lane = f.At(false, y, 1.73f);
                var run = f.Forward * (bus ? 7.5f : 5.2f);
                Paint(lane - run, lane + run, 2.76f, Arrival + .018f, bus ? 0x646365 : 0x83524c);
                Paint(lane - run - 1.26f * f.Outward, lane - run + 1.26f * f.Outward,
                    .19f, Arrival + .049f);
                if (number == shuttle || number == firstBus + 1 || number == lastBus - 2)
                    Coach(lane, f, Arrival + .023f, number == shuttle ? 0xe2b22a :
                        number < shuttle ? 0xf07820 : 0xc44046);
                else if (!bus && number != 0 && service.Length != 0)
                    CabAtKerb(lane, f, Arrival + .023f, (number & 1) == 0);
                else if (number % 3 == 0)
                    RoadText(service, new(lane, Arrival + .048f),
                        f.Outward, new Vector3(f.Forward * 2.24f, 0), .106f, WhiteLine);
            }

            // Reserved taxis at T1 door 7 and T2 door 2, on departures.
            float reserv = f.First ? -135 : -130;
            var reserved = f.At(true, reserv, 1.96f);
            Paint(reserved - 14 * Y, reserved + 14 * Y, 3.17f, Departure + .016f, 0x934c45);
            RoadText("TAXI", new(reserved - 8 * f.Forward, Departure + .053f),
                f.Outward, new Vector3(2.1f * f.Forward, 0), .11f, WhiteLine);
            CabAtKerb(reserved + 1.5f * f.Forward, f, Departure + .021f, true);
            CabAtKerb(reserved + 8.2f * f.Forward, f, Departure + .021f, false);
            foreach (int y in new[] { -488, -375, -254, -200 })
            {
                var p = f.At(true, y, 1.96f);
                Paint(p - Y * 16, p + Y * 16, 3.17f, Departure + .017f, 0x755656);
                for (int k = -15; k <= 15; k += 10)
                    Paint(p + k * Y - f.Outward * 1.5f, p + k * Y + f.Outward * 1.5f,
                        .13f, Departure + .045f);
                if (y is -488 or -254)
                    Coach(p, f, Departure + .024f, y == -488 ? 0xc94745 : 0xf18822);
                else
                    CabAtKerb(p - 5 * f.Forward, f, Departure + .024f, y == -200);
            }
        }

        private void StopPost(Vector2 p, Front f, int number, int color, string service)
        {
            bool bus = service == "BUS";
            var across = f.Outward;
            var forward = f.Forward;
            float z = Arrival + .16f;
            Vector2 At(float x, float y = 0) => p + across * x + forward * y;
            var text = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            // The narrow curbside pylon carries the timetable; the projecting
            // overhead box repeats the stop number along the passenger path.
            Strip(At(-.45f), At(.43f), .55f, z, 3.3f, 0xd7d4cb);
            Strip(At(-.43f), At(.42f), .6f, z + 2.13f, 1.11f, color);
            Wall(At(-.37f,-.31f), At(.35f,-.31f), z + .45f, z + 2, Ink, 0x132135, Panel.Shutter);
            RoadText(text, new(At(.46f), z + 2.68f), forward, Up / heightScale,
                number < 10 ? .113f : .056f, 0xffffff, Lamp);
            Strip(At(bus ? -4.64f : -2.81f), At(.47f), .61f, z + 3.12f, .92f, Pearl);
            float inner = bus ? -4.25f : -2.36f;
            Strip(At(inner - .46f), At(inner + .42f), .68f, z + 3.07f, 1.04f, color);
            RoadText(text, new(At(inner,-.37f), z + 3.58f), across, Up / heightScale,
                number < 10 ? .134f : .08f, 0xffffff, Lamp);
            RoadText(text, new(At(inner,.37f), z + 3.58f), -across, Up / heightScale,
                number < 10 ? .134f : .08f, 0xffffff, Lamp);
            Wall(At(.44f,.32f), At(inner + .46f,.32f), z + 3.32f, z + 3.91f, color, 0x171412);
            if (bus)
            {
                for (int i = 0; i < 3; i++)
                {
                    float x = -3.2f + 1.09f * i;
                    Wall(At(x - .46f,-.32f), At(x + .46f,-.32f), z + 3.26f, z + 3.93f, Ink);
                    Wall(At(x - .35f,-.34f), At(x + .23f,-.34f), z + 3.77f, z + 3.83f, 0xf79f69, 0xd45b40);
                    Wall(At(x - .35f,-.34f), At(x + .39f,-.34f), z + 3.48f, z + 3.66f, 0x69af99, 0x459777, Panel.Vent);
                }
            }
            else
            {
                Wall(At(-1.9f,-.33f), At(.32f,-.33f), z + 3.17f, z + 3.97f, 0x1e5854);
                RoadText(service, new(At(-.76f,-.36f), z + 3.57f), across, Up / heightScale,
                    .081f, 0xffffff, Lamp);
            }
        }

        private void ApproachSigns(Front f)
        {
            float[] doors = f.First ? [-500,-459,-400,-351,-269,-207,-135,-83] :
                [-76,-130,-201,-257,-319,-378,-431,-492,-549];
            for (int i = 0; i < doors.Length; ++i)
            {
                float y = doors[i];
                var side = f.Forward;
                var front = f.Outward;
                var p = new Vector2(f.First && T1Bay(y) ? 299.76f : f.WallX + f.Sign * .61f, y);
                Strip(p - 3.9f * side, p + 3.9f * side, .75f, Departure + .19f, 3.48f, Steel);
                for (int j = -1; j <= 1; ++j)
                {
                    var b = p + .41f * front + 2.38f * j * side;
                    Wall(b - side * 1.13f, b + side * 1.13f, Departure + .2f, Departure + 2.71f,
                        0x406478, j == 0 ? 0x8d723f : 0x3b4347, Panel.Glass);
                }
                Strip(p - side * 3.95f, p + side * 3.95f, .95f, Departure + 2.79f, .94f, f.Accent);
                var right = p + .51f * front;
                RoadText((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    new(right, Departure + 3.26f), side, Up / heightScale, .134f, 0xffffff, Lamp);
                RoadText(f.First ? "T1" : "T2", new(right - 2 * side, Departure + 3.26f),
                    side, Up / heightScale, .118f, 0xffffff, Lamp);
                if (i == (f.First ? 6 : 1))
                    RoadText("TAXI", new(right + 2 * side, Departure + 3.26f),
                        side, Up / heightScale, .082f, 0xffffff, Lamp);
                for (int k = -2; k <= 2; ++k)
                {
                    var b = f.At(true, y + k * 1.96f, -.56f);
                    Box(b.X, b.Y, .16f, .16f, Departure + .2f, .79f, Silver);
                    Box(b.X, b.Y, .18f, .18f, Departure + .78f, .11f, Ochre, 0x442c0e);
                }
            }

            foreach (float y in f.First ? new[] { -545f,-218f,-56f } : new[] { 4f,-234f,-558f })
            {
                var p = f.At(true, y, 11.32f);
                var a = p - f.Outward * 9.29f;
                Box(p.X, y, .26f, .27f, Departure + .83f, 5.2f, Steel);
                Strip(p, a, .23f, Departure + 5.45f, .29f, Silver);
                var start = a - .54f * f.Forward;
                for (int j = 0; j < 2; ++j)
                {
                    var q = start + f.Outward * (2.12f + j * 4.4f);
                    float middle = Departure + 5.36f, half = .82f / heightScale;
                    Strip(q - f.Outward * 2.13f, q + f.Outward * 2.13f, 1.01f, middle - half, 2 * half, Silver);
                    var face = q - f.Forward * .53f;
                    if (j == 0)
                        Wall(face - f.Outward * 2.08f, face + f.Outward * 2.08f, middle - half + .03f,
                            middle + half - .03f, 0xffffff, 0x7c9380, f.First ? Panel.Terminal1 : Panel.Terminal2);
                    else
                    {
                        Wall(face - f.Outward * 2.08f, face + f.Outward * 2.08f, middle - half + .03f,
                            middle + half - .03f, 0x1b508d, 0x0e2142);
                        RoadText(f.First ? "P2>" : "P4>", new(face - .04f * f.Forward, Departure + 5.34f),
                            f.Outward, Up / heightScale, .191f, 0xffffff, 0x978d74);
                    }
                }
            }
        }

        // Road and sign lettering use the same short set of strokes. The
        // drawing plane can be either the tarmac or a vertical signboard.
        private void RoadText(string text, Vector3 center, Vector2 right, Vector3 up, float scale, int color,
            int emission = 0)
        {
            for (int i = 0; i < text.Length; i++)
            {
                string strokes = text[i] switch
                {
                    '0' => "0006464000", '1' => "042620 0040", '2' => "064643030040",
                    '3' => "06464000 4313", '4' => "3630 360242", '5' => "460603434000",
                    '6' => "460600404303", '7' => "064610", '8' => "0006464000 0343",
                    '9' => "004046060343", 'A' => "002640 1242", 'B' => "00063645433403 34424000",
                    'I' => "0646 2620 0040", 'P' => "0006464303", 'S' => "460603434000",
                    'T' => "0646 2620", 'U' => "06004046", 'X' => "0640 0046", '>' => "154311",
                    'C' => "46060040", 'R' => "0006464303 2340",
                    _ => throw new ArgumentOutOfRangeException(nameof(text))
                };
                float origin = (i - (text.Length - 1) / 2f) * 6.32f - 2;
                Vector3 Point(Vector2 v) => center + new Vector3(right, 0) * ((origin + v.X) * scale) +
                    up * ((v.Y - 3) * scale);
                Vector2? previous = null;
                for (int j = 0; j < strokes.Length;)
                {
                    if (strokes[j] == ' ') { previous = null; j++; continue; }
                    var next = new Vector2(strokes[j++] - '0', strokes[j++] - '0');
                    if (previous is { } last)
                    {
                        var dir = Vector2.Normalize(next - last);
                        var side = Left(dir) * .5f;
                        var a = last - dir * .41f;
                        var b = next + dir * .41f;
                        Face(Point(a - side), Point(b - side), Point(b + side), Point(a + side), color, emission);
                    }
                    previous = next;
                }
            }
        }
    }
}
