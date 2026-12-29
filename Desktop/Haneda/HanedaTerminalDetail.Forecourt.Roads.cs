using System.Numerics;
using System.Text.Json;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        // The normal bisects each bend and is shared by adjacent sections.
        // This also keeps the parapet, deck and striping aligned on a grade.
        private readonly record struct Section(Vector2 Center, Vector2 Normal, float Z, float Width, int Edges)
        {
            internal Vector3 Point(float fraction, float across = 0, float up = 0) =>
                new(Center + Normal * (Width * fraction + across), Z + up);
        }

        private static Section[] ReadRoad(JsonElement path)
        {
            var sections = new Section[path.GetArrayLength()];
            for (int i = 0; i < sections.Length; i++)
            {
                var node = path[i];
                sections[i] = new(new(node[0].GetSingle(), node[1].GetSingle()), default, node[2].GetSingle(),
                    node[3].GetSingle(), node.GetArrayLength() == 4 ? 3 : node[4].GetInt32());
            }
            for (int i = 0; i < sections.Length; i++)
            {
                var a = sections[Math.Max(0, i - 1)].Center;
                var b = sections[i].Center;
                var c = sections[Math.Min(i + 1, sections.Length - 1)].Center;
                var before = Vector2.Normalize(a == b ? c - b : b - a);
                var after = Vector2.Normalize(b == c ? b - a : c - b);
                var miter = (before + after) / (1 + Vector2.Dot(before, after));
                sections[i] = sections[i] with { Normal = Left(miter) };
            }
            return sections;
        }

        private void ApproachRoads(JsonElement routes)
        {
            var sections = routes.EnumerateArray().Select(r => ReadRoad(r.GetProperty("path"))).ToArray();
            // Avoid piers under an upper deck where a second ramp passes below.
            bool Clear(Vector2 p, Section[] own)
            {
                foreach (var road in sections)
                {
                    if (road == own) continue;
                    for (int i = 1; i < road.Length; i++)
                    {
                        var a = road[i - 1];
                        var b = road[i];
                        Vector2 v = b.Center - a.Center;
                        float f = Math.Clamp(Vector2.Dot(p - a.Center, v) / v.LengthSquared(), 0, 1);
                        float margin = .5f * float.Lerp(a.Width, b.Width, f) + 1.32f;
                        if (Vector2.DistanceSquared(p, a.Center + f * v) < margin * margin) return false;
                    }
                }
                return true;
            }

            for (int index = 0; index < sections.Length; index++)
            {
                token.ThrowIfCancellationRequested();
                var road = sections[index];
                int lanes = routes[index].GetProperty("lanes").GetInt32();
                float station = 0, pier = 9, lamp = 16;
                for (int i = 1; i < road.Length; i++)
                {
                    var a = road[i - 1];
                    var b = road[i];
                    float length = Vector2.Distance(a.Center, b.Center);
                    bool elevated = Math.Max(a.Z, b.Z) > .45f;
                    float baseA = a.Z - Math.Min(1, a.Z + .25f);
                    float baseB = b.Z - Math.Min(1, b.Z + .25f);
                    var left = a.Point(.5f);
                    var right = a.Point(-.5f);
                    var nextLeft = b.Point(.5f);
                    var nextRight = b.Point(-.5f);
                    // Fade the darker bus lane surfacing into the lighter
                    // concrete of the Sky Arch and airport ring roads.
                    var mid = (a.Center + b.Center) / 2;
                    float dx = Math.Max(0, Math.Min(mid.X - 330, 666 - mid.X));
                    float dy = Math.Max(0, Math.Max(mid.Y - 22, -580 - mid.Y));
                    int lift = (int)Math.Min(47, Math.Max(dx * 2, dy * .71f));
                    Face(right, nextRight, nextLeft, left, Asphalt + lift * 0x010101, 0x0a0b0c, Panel.Tarmac);
                    Face(right with { Z = baseA }, nextRight with { Z = baseB }, nextRight, right, Silver);
                    Face(nextLeft with { Z = baseB }, left with { Z = baseA }, left, nextLeft, Silver);
                    if (elevated)
                        Face(left with { Z = baseA }, nextLeft with { Z = baseB },
                            nextRight with { Z = baseB }, right with { Z = baseA }, 0x747d84);

                    for (int side = -1; side <= 1; side += 2)
                    {
                        if ((a.Edges & (side > 0 ? 1 : 2)) == 0) continue;
                        float f = side * .5f;
                        float offset = -side * (elevated ? .67f : .29f);
                        Ribbon(a.Point(f, offset, .044f), b.Point(f, offset, .044f), .165f, WhiteLine);
                        if (!elevated) continue;
                        var outside = a.Point(f);
                        var inside = a.Point(f, -.38f * side);
                        var nextOutside = b.Point(f);
                        var nextInside = b.Point(f, -.38f * side);
                        var cap = Up * .87f;
                        Face(outside, nextOutside, nextOutside + cap, outside + cap, 0xa7b0b7);
                        Face(nextInside, inside, inside + cap, nextInside + cap, 0xc0c5c5);
                        Face(outside + cap, nextOutside + cap, nextInside + cap, inside + cap, Pearl);
                        var lip = Up * .62f;
                        Face(a.Point(f, -.395f * side, .47f), b.Point(f, -.395f * side, .47f),
                            b.Point(f, -.395f * side) + lip, a.Point(f, -.395f * side) + lip, Slate);
                    }

                    // On the broad outside of the return curve, mark the
                    // swept shoulder between the guard rail and the lanes.
                    if (lanes == 2 && elevated && a.Width >= 9.5f && b.Width >= 9.5f)
                    {
                        var outerA = a.Point(.5f, -.8f, .04f);
                        var outerB = b.Point(.5f, -.8f, .04f);
                        var innerA = a.Point(.5f, -2.14f, .04f);
                        var innerB = b.Point(.5f, -2.14f, .04f);
                        Ribbon(innerA, innerB, .16f, WhiteLine);
                        int count = Math.Max(1, (int)MathF.Round(length / 2.15f));
                        for (int j = 0; j < count; j++)
                            Ribbon(Vector3.Lerp(outerA, outerB, (j + .08f) / count),
                                Vector3.Lerp(innerA, innerB, (j + .88f) / count), .26f, WhiteLine);
                    }
                    // Continue the dash phase around a curve instead of
                    // restarting it at every surveyed node.
                    for (int lane = 1; lane < lanes; ++lane)
                    {
                        float fraction = (float)lane / lanes - .5f;
                        var start = a.Point(fraction, up: .04f);
                        var finish = b.Point(fraction, up: .04f);
                        for (float at = -(station % 6); at < length; at += 6)
                        {
                            float u = Math.Max(0, at), v = Math.Min(length, at + 3);
                            if (v - u > .1f)
                                Ribbon(Vector3.Lerp(start, finish, u / length), Vector3.Lerp(start, finish, v / length),
                                    .16f, WhiteLine);
                        }
                    }

                    var direction = Vector2.Normalize(b.Center - a.Center);
                    var normal = Left(direction);
                    while (pier < station + length)
                    {
                        float t = (pier - station) / length;
                        var p = Vector2.Lerp(a.Center, b.Center, t);
                        float z = float.Lerp(a.Z, b.Z, t);
                        float half = float.Lerp(a.Width, b.Width, t) * .455f;
                        if (z > 1.66f && Clear(p, road))
                        {
                            Strip(p - normal * .98f, p + normal * .98f, 1.5f, -.24f, z - 1.02f, Silver);
                            Strip(p - normal * half, p + normal * half, 1.98f, z - 1.45f, .57f, 0xacb6ba);
                            Strip(p - normal * 1.14f, p + normal * 1.14f, 1.83f, -.17f, .8f, Steel);
                        }
                        pier += 22.4f;
                    }
                    if (lamp < station + length)
                    {
                        if (elevated && a.Edges == 3)
                        {
                            var p = Vector3.Lerp(a.Point(.5f, -.22f), b.Point(.5f, -.22f), (lamp - station) / length);
                            RoadLamp(new(p.X, p.Y), -normal, p.Z + .87f);
                        }
                        lamp += 36;
                    }
                    station += length;
                }
            }

            // Zebra crossings are at the pedestrian paths by the parking
            // ramps and the two Sky Arch approaches, not across the flyovers.
            foreach (var p in new Vector2[] { new(354,-340.75f), new(348,-249.2f), new(642,-341.71f),
                         new(334.6f,-456.42f), new(336,-145.86f), new(655,-86.3f), new(653,-442.37f) })
            {
                float reach = p.X is > 345 and < 645 ? 4.23f : 2.15f;
                for (int i = -2; i <= 2; ++i)
                    Paint(p + i * .78f * X - reach * Y, p + i * .78f * X + reach * Y, .39f, Arrival + .055f);
            }
            foreach (var (x, y, sign) in new[] { (324f,-374f,1), (324f,-223f,-1), (670f,-399f,-1) })
                Arrow(new(x,y), sign * Y, Arrival);
        }

        private void RoadLamp(Vector2 p, Vector2 across, float z)
        {
            var tip = p + across * 2.67f;
            Box(p.X, p.Y, .17f, .17f, z, 4.24f, Steel);
            Beam(new(p, z + 4.12f), new(tip, z + 4.51f), .13f, .13f, Steel);
            Strip(tip - across * .52f, tip + across * .47f, .38f, z + 4.43f, .15f, Slate);
            Strip(tip - across * .49f, tip + across * .43f, .32f, z + 4.36f, .08f, Pearl, Lamp);
        }

        private void Paint(Vector2 a, Vector2 b, float width, float z, int color = WhiteLine) =>
            Ribbon(new(a,z), new(b,z), width, color);

        private void Ribbon(Vector3 a, Vector3 b, float width, int color)
        {
            var side = new Vector3(Left(Vector2.Normalize(new Vector2(b.X - a.X, b.Y - a.Y))) * (width / 2), 0);
            int glow = color == WhiteLine ? 0x282826 : color is 0xe8b644 or 0xe9c352 ? 0x2f2412 : 0x0b0b0b;
            Face(a - side, b - side, b + side, a + side, color, glow);
        }

        private void Arrow(Vector2 p, Vector2 direction, float z)
        {
            var side = Left(direction);
            Paint(p - direction * 2.4f, p + direction * 1.45f, .28f, z + .05f);
            Face(new(p + direction * .65f - side * .78f, z + .056f),
                new(p + direction * 2.46f, z + .056f), new(p + direction * .65f + side * .78f, z + .056f),
                null, WhiteLine, 0x282826);
        }
    }
}
