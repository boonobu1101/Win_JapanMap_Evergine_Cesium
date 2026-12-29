using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text.Json;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    // Coordinates in the ODbL data file are independent of the procedural
    // geometry. Root is recessed into the GLB facade, Hub is the rotunda.
    private sealed record Gate(int Spot, int[] Root, int[] Hub, int[]? Cab, int[]? Pair, int[]? Bend);

    private sealed partial class Model
    {
        internal void Bridges()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "JapanMap", "scenery", "haneda-detail", "bridges.json");
            using var stream = File.OpenRead(path);
            var gates = JsonSerializer.Deserialize<Gate[]>(stream) ?? throw new InvalidDataException(path);
            static Vector2 Point(int[] p) => new(p[0], p[1]);
            foreach (var gate in gates)
            {
                token.ThrowIfCancellationRequested();
                Vector2 root = Point(gate.Root), hub = Point(gate.Hub);
                bool wood = gate.Spot is >= 24 and <= 29;
                if (gate.Bend != null)
                {
                    var bend = Point(gate.Bend);
                    FixedWalk(root, bend, wood);
                    Drum(bend, 1, 0, 5.6f, Steel, 8);
                    root = bend;
                }
                FixedWalk(root, hub, wood);
                // A board faces the stand lead-in, which may be quite
                // different from the diagonal fixed bridge at pier ends.
                var facing = gate.Spot switch
                {
                    >= 1 and <= 4 or 56 or 57 or >= 69 and <= 73 or 140 or 141 => -Y,
                    >= 21 and <= 23 or >= 53 and <= 55 or >= 67 and <= 68 or >= 142 => Y,
                    5 or 11 or 14 or 17 or 58 or 66 => Vector2.Normalize(hub - root),
                    < 30 => -X,
                    _ => X
                };
                var side = Left(facing);
                Drum(hub, 1.2f, -.4f, 6, Steel, 8);
                Drum(hub, 3.7f, 5.1f, 5.1f, wood ? 0x875938 : Silver, walls: Panel.Steel);
                Drum(hub, 3.95f, 10.2f, .36f, Pearl);
                if (wood)
                {
                    for (int i = 0; i < 24; ++i)
                    {
                        var radial = Polar(MathF.Tau * i / 24);
                        Strip(hub + radial * 3.52f, hub + radial * 3.8f, .22f, 5.4f, 4.8f, Timber);
                    }
                }
                else Drum(hub, 3.75f, 7.5f, 1.6f, 0x557a8c, emission: 0x273a46, walls: Panel.Glass);

                // Gate 24 opened as a fixed bridge without a stand.
                if (gate.Cab is { } first && gate.Pair is { } other)
                {
                    var cab = Point(first);
                    var second = Point(other);
                    var gap = Left(Vector2.Normalize((cab + second) * .5f - hub)) * 2;
                    if (Vector2.Dot(gap, second - cab) < 0) gap = -gap;
                    int sign = Vector2.Dot(gap, Left(cab - hub)) > 0 ? 1 : -1;
                    Tunnel(hub - gap, cab, -sign);
                    Tunnel(hub + gap, second, sign);
                }
                else if (gate.Cab != null) Tunnel(hub, Point(gate.Cab), 1);

                // A raised ASIS board, separate from the docking display.
                var post = hub + facing * 2.25f;
                Strip(post - side * 1.3f, post + side * 1.3f, .4f, 10.5f, 2.5f, Slate);
                StandNumber(post + facing * .3f, facing, gate.Spot, wood);
                if (gate.Spot >= 105)
                {
                    // T3 VDGS. The display is at rest, with no live stop or
                    // distance instruction implied by the static scenery.
                    var vdgs = post + side * (heightScale == 2 ? 5.8f : 4.2f);
                    Strip(post, vdgs, .4f, 10.62f, .25f, Steel);
                    Strip(vdgs - side * .2f, vdgs + side * .2f, .48f, 10.62f, 1.17f, Slate);
                    Strip(vdgs - side * .88f, vdgs + side * .88f, .86f, 11.32f, 2.46f, Ochre);
                    var lcd = vdgs + facing * .47f;
                    Wall(lcd - side * .67f, lcd + side * .67f, 11.42f, 13.65f, Ink);
                    lcd += facing * .036f;
                    Wall(lcd - side * .07f, lcd + side * .07f, 11.73f, 12.87f, Ochre, Warm);
                }
            }
        }

        private void FixedWalk(Vector2 a, Vector2 b, bool wood)
        {
            var side = Left(Vector2.Normalize(b - a));
            Strip(a, b, 5.4f, 5.4f, 4.3f, wood ? Timber : Silver);
            Strip(a, b, 5.8f, 9.7f, .42f, Silver, roof: Panel.Roof);
            Strip(a, b, 5.7f, 5.25f, .46f, Slate);
            int n = (int)Math.Max(2, Vector2.Distance(a, b) / 3);
            for (int i = 0; i < n; ++i)
            {
                var p = Vector2.Lerp(a, b, (i + .09f) / n);
                var q = Vector2.Lerp(a, b, (i + .91f) / n);
                int lit = i % 3 == 0 ? 0x6d4b29 : 0x263a46;
                var offset = side * 2.74f;
                float z = wood ? 6.0f : 6.7f;
                Wall(p - offset, q - offset, z, 9.38f, 0x6895a9, lit, Panel.Glass);
                Wall(q + offset, p + offset, z, 9.38f, 0x6895a9, lit, Panel.Glass);
                if (i > 0 && i % 6 == 0) Drum(p, .67f, -.2f, 5.6f, Steel, 8);
            }
        }

        private void Tunnel(Vector2 start, Vector2 end, int flank)
        {
            var dir = Vector2.Normalize(end - start);
            var side = Left(dir);
            // The trusses, lower service chase and cables all follow the
            // slope of the telescopic shells. Glazing has no hidden box faces.
            Vector3 At(float t) => new(Vector2.Lerp(start, end, t), 5.58f - 1.5f * t);
            for (int i = 0; i < 3; ++i)
            {
                var a = At(i * .32f);
                var b = At(i == 2 ? 1 : (i + 1) * .32f);
                float width = 3.55f - i * .19f;
                Beam(a, b, width, 3.27f, i == 1 ? Silver : 0xd1d5d4, walls: Panel.Steel, roof: Panel.Roof);
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    var offset = new Vector3(side * (sign * (width / 2 + .05f)), 0);
                    var p = a + offset;
                    var q = b + offset;
                    Face(p - Up * .22f, q - Up * .22f, q + Up * .14f, p + Up * .14f, Slate);
                    Face(p + Up * .51f, q + Up * .51f, q + Up * 2.71f, p + Up * 2.71f,
                        0x5c8397, 0x1b2c37, Panel.Curtain);
                    int panels = Math.Clamp((int)MathF.Round(Vector3.Distance(p, q) / 2.6f), 2, 5);
                    Vector3 Truss(int j) => Vector3.Lerp(p, q, (float)j / panels)
                        + Up * (j % 2 == 0 ? .52f : 2.71f) + offset * .028f;
                    var trim = new Vector3(dir * .13f, 0);
                    for (int j = 0; j < panels; ++j)
                    {
                        var l = Truss(j);
                        var r = Truss(j + 1);
                        Face(l - trim, l + trim, r + trim, r - trim, Pearl);
                    }
                }
                // A narrow channel under the telescopic section carries the
                // electrical supply, with slack in the flexible coupling.
                var conduit = new Vector3(-flank * side * (width / 2 - .16f), -.37f);
                Beam(a + conduit, b + conduit, .32f, .23f, Steel);
                var hose = conduit - new Vector3(side * (flank * .14f), -.03f);
                for (int j = 0; j < 5; ++j)
                {
                    Vector3 Cable(float t) => Vector3.Lerp(a, b, t) + hose - Up * (2.35f * t * (1 - t));
                    var l = Cable(j / 5f);
                    var r = Cable((j + 1) / 5f);
                    Face(l, r, r + Up * .16f, l + Up * .16f, i == 2 ? 0xc3762a : Ink);
                }
                if (i < 2)
                {
                    var joint = new Vector2(b.X, b.Y);
                    Strip(joint - dir * .19f, joint + dir * .19f, width + .19f, b.Z - .13f, 3.6f, Steel);
                }
            }

            // Wheel bogie, telescopic support, cab, rubber bumper and bellows.
            var gear = end - dir * 3.6f;
            float axleZ = .79f / heightScale;
            Strip(gear - side * 1.65f, gear + side * 1.65f, .85f, axleZ - .12f, .46f, Steel, walls: Panel.Caution);
            foreach (int sign in new[] { -1, 1 })
            {
                var axle = gear + side * (sign * 1.39f);
                Wheel(axle, dir, .79f, .68f, 12);
                float baseZ = axleZ * 2;
                Strip(axle - dir * .89f, axle + dir * .89f, .85f, baseZ, .26f, Slate, walls: Panel.Caution);
                Drum(axle, .37f, baseZ + .26f, 4.12f - baseZ, Steel, 8);
                Drum(axle, .46f, baseZ + .26f, 1.19f, Ochre, 8);
                Drum(axle, .49f, baseZ + 1.45f, .14f, Slate, 8);
            }
            Drum(end, 2.43f, 3.9f, 3.72f, Silver, walls: Panel.Steel);
            Drum(end, 2.47f, 5.09f, 1.56f, 0x567b91, emission: 0x263948, walls: Panel.Glass);
            Drum(end, 2.55f, 7.62f, .21f, Pearl);
            // Recessed shutter and contact bumper inside the concertina hood.
            // The dark and light flanks share each fold along the side walls.
            Vector3 Hood(int i, int sign, bool top) =>
                new(end + dir * (1.64f + i * .18f) + side * (sign * (1.51f + i % 2 * .16f)),
                    top ? 7.37f + i % 2 * .12f : 4.09f);
            for (int i = 0; i < 8; ++i)
            {
                int rubber = i % 2 == 0 ? 0x546572 : 0x232e39;
                for (int s = -1; s <= 1; s += 2)
                    Face(Hood(i, s, false), Hood(i + 1, s, false), Hood(i + 1, s, true), Hood(i, s, true), rubber);
                Face(Hood(i, -1, true), Hood(i + 1, -1, true), Hood(i + 1, 1, true), Hood(i, 1, true), rubber);
            }
            Face(Hood(8, -1, false), Hood(8, 1, false), Hood(8, 1, true), Hood(8, -1, true), 0xffffff, 0, Panel.Gate);
            Strip(end + dir * 1.7f, end + dir * 3.29f, 3.32f, 3.87f, .25f, Ink);
            Strip(end - dir, end + dir, 1.55f, 7.83f, .57f, Silver, walls: Panel.Vent);
            Drum(end, .63f, 8.4f, .08f, Silver, 10, cap: Panel.Fan);
            Drum(end - side * 1.84f, .2f, 7.83f, .42f, Ochre, 6, emission: Warm);
            // A narrow stair and railing on the free side of each moving cab.
            var platform = end + side * (flank * 2.73f);
            Strip(platform, platform - dir * 1.66f, 1.14f, 3.92f, .17f, Steel);
            Vector2 foot = platform - dir * 6.84f;
            for (int j = 0; j < 12; ++j)
            {
                var step = foot + dir * (.43f * j);
                var left = step + side * .57f;
                var right = step - side * .57f;
                float z = .34f * (j + 1);
                Wall(left, right, z - .34f, z, Steel);
                Face(new(right, z), new(right + dir * .43f, z), new(left + dir * .43f, z), new(left, z), Silver);
            }
            for (int s = -1; s <= 1; s += 2)
            {
                var rail = side * (s * .54f);
                var lower = new Vector3(foot + rail, 0);
                var upper = new Vector3(platform - dir * 1.65f + rail, 3.94f);
                Beam(lower, upper, .12f, .22f, Slate);
                Beam(lower + Up * 1.17f, upper + Up * 1.17f, .1f, .1f, Ochre);
                if (s == flank)
                {
                    var landing = platform + rail;
                    Strip(platform - dir * 1.65f + rail, landing, .1f, 5.11f, .1f, Ochre);
                    Box(landing.X, landing.Y, .12f, .12f, 4.08f, 1.11f, Ochre);
                }
                for (int j = 0; j <= 3; ++j)
                {
                    var p = Vector3.Lerp(lower, upper, j / 3f);
                    var post = new Vector3(dir * .06f, 0);
                    Face(p - post, p + post, p + post + Up * 1.17f, p - post + Up * 1.17f, Ochre);
                }
            }
        }

        // Black board with amber border and independently emissive numerals.
        // Use solid strokes so the digits stay sharp in close, oblique views.
        private void StandNumber(Vector2 center, Vector2 normal, int spot, bool timber)
        {
            var text = spot.ToString(CultureInfo.InvariantCulture);
            var right = Left(normal);
            // Height scaling can double local up. Broaden the face so the numeral
            // proportions survive both that scaling and an oblique approach.
            float advance = heightScale == 2 ? 2.72f : 1.63f;
            float half = text.Length * advance / 2 + .47f;
            int paint = timber ? Pearl : Ochre;
            int lit = timber ? 0x929384 : 0xc78014;
            Strip(center - right * half, center + right * half, .37f, 10.7f, 2.46f, paint, (lit & 0xfefefe) >> 1);
            var plane = center + normal * .22f;
            Wall(plane - right * (half - .18f), plane + right * (half - .18f), 10.82f, 13.04f, 0x0c1417);
            plane += normal * .045f;
            ReadOnlySpan<byte> masks = [0x3f, 0x06, 0x5b, 0x4f, 0x66, 0x6d, 0x7d, 0x07, 0x7f, 0x6f];
            for (int i = 0; i < text.Length; ++i)
            {
                int mask = masks[text[i] - '0'];
                var p = plane + right * ((i - (text.Length - 1) * .5f) * advance);
                void Stroke(int bit, float x, float y, float width, float height)
                {
                    if ((mask & bit) != 0)
                        Wall(p + right * (advance * .67f * x), p + right * (advance * .67f * (x + width)), y, y + height, paint, lit);
                }
                if (text[i] == '1')
                {
                    Stroke(2, -.09f, 11.01f, .24f, 1.84f);
                    Stroke(2, -.35f, 12.45f, .26f, .23f);
                    Stroke(2, -.37f, 11.01f, .74f, .19f);
                    continue;
                }
                Stroke(1, -.42f, 12.64f, .84f, .21f);
                Stroke(2, .34f, 11.95f, .21f, .69f);
                Stroke(4, .34f, 11.22f, .21f, .66f);
                Stroke(8, -.42f, 11.01f, .84f, .21f);
                Stroke(16, -.55f, 11.22f, .21f, .66f);
                Stroke(32, -.55f, 11.95f, .21f, .69f);
                Stroke(64, -.34f, 11.82f, .68f, .21f);
            }
        }
    }
}
