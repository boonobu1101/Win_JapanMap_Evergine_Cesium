using System.IO;
using System.Numerics;
using System.Text.Json;
using CommonGeoRenderer.Native;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    // Called on the newly decoded GLB, before it can be cached or uploaded.
    // Four approximate legacy service buildings straddle the new roads.
    // Keep the wall bands, rooftop plant and windows with their buildings.
    internal static void AlignServiceBuildings(SceneryMesh mesh)
    {
        for (int i = 0; i < mesh.Vertices.Length; i += 2)
        {
            ref var p = ref mesh.Vertices[i];
            float x = C * p.X + S * p.Y, y = C * p.Y - S * p.X;
            if (x is >= 404 and <= 484 && y is >= -1517 and <= -1461)
                x = 379 + (x - 444) * .88f;
            else if (x is >= 347 and <= 399 && y is >= -1323 and <= -1281)
            {
                x += 10;
                y -= 40;
            }
            else if (x is >= 540 and <= 612 && y is >= -1907 and <= -1623) x += 20;
            else if (x is >= 534 and <= 588 && y is >= 692 and <= 778) x += 11;
            else continue;
            p.X = C * x - S * y;
            p.Y = S * x + C * y;
        }
    }

    private sealed partial class Model
    {
        // Metres along the airport axes, before vertical exaggeration.
        // Grade, junctions and the tunnel breaks are authored in the path data.
        private sealed record Road(string Name, string Kind, float Width, int Lanes, float[][] Path, string Rails = "");

        private readonly record struct CrossSection(Vector3 Centre, Vector3 Leftward)
        {
            internal Vector3 At(float offset, float rise = 0) => Centre + Leftward * offset + Up * rise;
            internal CrossSection Towards(CrossSection end, float t) =>
                new(Vector3.Lerp(Centre, end.Centre, t), Vector3.Lerp(Leftward, end.Leftward, t));
        }

        private const int RoadPaint = 0xe8e7dc, RoadEdge = 0xbfc2be, RoadBed = 0x44484b;
        private const float LaneSize = 3.47f;

        internal void BayshoreRoads()
        {
            token.ThrowIfCancellationRequested();
            string path = Path.Combine(AppContext.BaseDirectory, "JapanMap", "scenery", "haneda-detail", "roads.json");
            var plans = JsonSerializer.Deserialize<Road[]>(File.ReadAllBytes(path))!;
            // Keep the old aerial photograph out of the median, including
            // the strips between the ramp and the main carriageway.
            for (int k = 0; k < 10; k++)
                Box(494, -792.4f + k * 121.2f, 154, 121.2f, -.5f, .55f, 0x686e53, roof: Panel.Grass);
            Box(492, 514, 132, 310, -.5f, .56f, 0x636e50, roof: Panel.Grass);
            Strip(new(494, 644), new(401, 987), 95, -.5f, .54f, 0x626c53, roof: Panel.Grass);
            Box(492, -1336, 123, 449, -.5f, .55f, 0x6a715a, roof: Panel.Grass);
            Strip(new(494, -1555), new(469, -1854), 90, -.5f, .54f, 0x646e4f, roof: Panel.Grass);
            RoadSurroundings();
            foreach (var road in plans)
            {
                token.ThrowIfCancellationRequested();
                BuildRoad(road, plans);
            }
            SkyArch();
            RoadFurniture();
        }

        private static CrossSection[] CrossSections(float[][] path)
        {
            var result = new CrossSection[path.Length];
            Vector2 Normal(int i) => Left(Vector2.Normalize(new Vector2(
                path[i + 1][0] - path[i][0], path[i + 1][1] - path[i][1])));
            var last = Normal(0);
            for (int i = 0; i < path.Length; i++)
            {
                var p = path[i];
                var next = i + 1 == path.Length ? last : Normal(i);
                // Intersection of adjacent parallels, shared by the deck,
                // walls and paint. Independent rectangles split on bends.
                var join = (last + next) / (1 + Vector2.Dot(last, next));
                result[i] = new(new(p[0], p[1], p[2]), new(join, 0));
                last = next;
            }
            return result;
        }

        private void RoadBand(CrossSection a, CrossSection b, float centre, float width, float z, int rgb,
            int glow = 0, Panel panel = Panel.Plain)
        {
            float lo = centre - width * .5f, hi = centre + width * .5f;
            Face(a.At(lo, z), b.At(lo, z), b.At(hi, z), a.At(hi, z), rgb, glow, panel);
        }

        private static bool ClearForPier(Vector3 p, Road own, Road[] plans)
        {
            foreach (var other in plans)
            {
                if (own == other) continue;
                float margin = other.Width * .5f + 1.45f;
                for (int i = 1; i < other.Path.Length; i++)
                {
                    var a = other.Path[i - 1];
                    var b = other.Path[i];
                    if (p.Z < Math.Min(a[2], b[2]) + 1) continue;
                    Vector2 d = new(b[0] - a[0], b[1] - a[1]), v = new(p.X - a[0], p.Y - a[1]);
                    float t = Math.Clamp(Vector2.Dot(v, d) / d.LengthSquared(), 0, 1);
                    if ((v - d * t).LengthSquared() < margin * margin) return false;
                }
            }
            return true;
        }

        private void BuildRoad(Road road, Road[] plans)
        {
            var path = CrossSections(road.Path);
            bool motorway = road.Kind == "motorway", major = motorway || road.Kind == "arterial";
            bool bridge = road.Kind == "arch";
            int paving = motorway ? 0x54565a : major ? 0x63656a : 0x6a6b6c;
            float half = road.Width * .5f, pitch = motorway ? 16 : 10;
            float lane = Math.Min(LaneSize, (road.Width - 1) / road.Lanes);
            float run = 0, pier = 19, light = 13, traffic = 31;
            int serial = 0;
            for (int i = 1; i < path.Length; i++)
            {
                var a = path[i - 1];
                var b = path[i];
                var step = b.Centre - a.Centre;
                float length = step.Length(), end = run + length;
                CrossSection At(float d) => a.Towards(b, (d - run) / length);
                bool deck = a.Centre.Z > .5f || b.Centre.Z > .5f;

                if (motorway)
                    LitCarriageway(a, b, run, length, half, paving);
                else
                    RoadBand(a, b, 0, road.Width, 0, paving, 0x070708);
                // Darker wheel tracks and edge lines remain continuous
                // through the short transition segments on entrance ramps.
                if (major && !motorway)
                {
                    for (int j = 0; j < road.Lanes; ++j)
                    {
                        float offset = (j - (road.Lanes - 1) / 2f) * lane;
                        for (int side = -1; side <= 1; side += 2)
                            RoadBand(a, b, offset + side * .84f, .47f, .014f, 0x5a5c61, 0x060607);
                    }
                }
                if (deck)
                    Face(a.At(half, -1), b.At(half, -1), b.At(-half, -1), a.At(-half, -1), RoadBed);
                for (int side = -1; side <= 1; side += 2)
                {
                    float edge = side * half;
                    float white = side * Math.Min(half - .5f, road.Lanes * lane * .5f + .39f);
                    RoadBand(a, b, white, major ? .19f : .14f, .028f, RoadPaint, 0x111310);
                    if (!deck && !road.Rails.Contains(side < 0 ? 'R' : 'L')) continue;
                    float wall = edge - side * .31f;
                    float low = deck ? -1 : -.17f;
                    Face(a.At(edge, low), b.At(edge, low), b.At(edge, .84f), a.At(edge, .84f), 0x949a9e);
                    Face(b.At(wall), a.At(wall), a.At(wall, .84f), b.At(wall, .84f), RoadEdge);
                    RoadBand(a, b, (wall + edge) * .5f, .31f, .84f, Pearl);
                    if (deck)
                        RoadBand(a, b, edge - side * .57f, .36f, .024f, 0x343b43);
                }

                // Keep the dash phase independent of the spacing of map nodes.
                for (float d = MathF.Floor(run / pitch) * pitch; d < end; d += pitch)
                {
                    float first = Math.Max(d, run), lastDash = Math.Min(d + pitch * .48f, end);
                    if (lastDash - first < .05f) continue;
                    for (int j = 1; j < road.Lanes; ++j)
                        RoadBand(At(first), At(lastDash), (j - road.Lanes * .5f) * lane,
                            .21f, .032f, RoadPaint, 0x10110e);
                }
                // Piers belong on verges only. Crossings over through
                // lanes and the suspended spans have their own supports.
                for (; pier < end; pier += 31)
                {
                    var section = At(pier);
                    var p = section.Centre;
                    if (bridge || p.Z < 2 || !ClearForPier(p, road, plans)) continue;
                    Drum(new(p.X, p.Y), 1, -.25f, p.Z - 1.35f, RoadEdge, 8);
                    Beam(section.At(-half * .8f, -1.55f), section.At(half * .8f, -1.55f), 1.85f, .63f, Silver);
                }
                if (motorway || bridge)
                {
                    for (; light < end; light += bridge ? 28 : 43)
                    {
                        var section = At(light);
                        float side = motorway ? -1 : 1;
                        var p = section.At(side * (half - .19f), .8f);
                        float height = bridge ? 4.1f : 6.7f;
                        if (motorway && OverheadDeck(p.Y)) continue;
                        Wall(new(p.X - .09f, p.Y - .08f), new(p.X + .09f, p.Y + .08f),
                            p.Z, p.Z + height, Steel);
                        Wall(new(p.X - .08f, p.Y + .09f), new(p.X + .08f, p.Y - .09f),
                            p.Z, p.Z + height, Steel);
                        Beam(p + Up * height, p + Up * height - section.Leftward * (side * 1.55f),
                            .36f, .17f, Pearl, 0xcdad77);
                    }
                }
                if (major || bridge)
                {
                    for (; traffic < end; traffic += (motorway ? 51 : 83) + serial * 29 % 47)
                    {
                        int k = serial++ + (motorway ? 3 : 0) + (step.Y < 0 ? 11 : 0);
                        float offset = (k % road.Lanes - (road.Lanes - 1) * .5f) * lane;
                        if (traffic < run + 5 || traffic > end - 5) continue;
                        RoadVehicle(At(traffic).At(offset, .065f), Vector3.Normalize(step), k);
                    }
                }
                run = end;
            }
        }

        // Build the warm light falloff directly into the road vertices.
        // The same night factor as the lamps fades it out during the day.
        private void LitCarriageway(CrossSection a, CrossSection b, float run, float length, float half, int rgb)
        {
            int steps = Math.Max(1, (int)Math.Ceiling(length / 4.3f));
            uint start = (uint)vertices.Count / 2;
            for (int i = 0; i <= steps; i++)
            {
                float t = (float)i / steps;
                var s = a.Towards(b, t);
                float phase = run + t * length - 13;
                float offset = phase - MathF.Round(phase / 43) * 43;
                for (int j = 0; j <= 6; j++)
                {
                    float u = j / 6f;
                    int glow = (int)(4 + (OverheadDeck(s.Centre.Y) ? 1 :
                        22 * (1 - .67f * u) / (1 + offset * offset * .018f)));
                    int radiance = glow << 16 | (int)(glow * .81f) << 8 | (int)(glow * .53f);
                    Vertex(s.At((2 * u - 1) * half), rgb, radiance, Panel.Tarmac, t, u);
                    if (i == 0 || j == 0) continue;
                    uint last = start + (uint)(i * 7 + j);
                    indices.Add(last - 8); indices.Add(last - 1); indices.Add(last);
                    indices.Add(last - 8); indices.Add(last); indices.Add(last - 7);
                }
            }
        }

        private static bool OverheadDeck(float y) =>
            y is > -1320 and < -1288 or > -685 and < -630 or > -360 and < -320 or > -266 and < -235
                or > 20 and < 100 or > 302 and < 424 or > 504 and < 550 or > 746 and < 782;
    }
}
