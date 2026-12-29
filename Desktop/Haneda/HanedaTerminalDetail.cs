using System.Numerics;
using CommonGeoRenderer.Native;
using Win_JapanMap.Settings;

namespace Win_JapanMap;

/// <summary>
/// Airside and landside detail for the Haneda scenery layer. Dimensions use the
/// same local metres as the bundled Haneda GLBs (x across the two terminals,
/// y towards the cargo apron). See docs/haneda-terminal-detail.md.
/// </summary>
internal static partial class HanedaTerminalDetail
{
    // Map preparations can overlap. Only one loader generates or restores
    // these immutable buffers. Drawing and uploading never take this gate.
    private static readonly SemaphoreSlim BuildGate = new(1, 1);
    private static PackedDetail? last;
    private const float Angle = 30.15f * MathF.PI / 180;
    private static readonly float C = MathF.Cos(Angle), S = MathF.Sin(Angle);

    // The legacy service model also contains a 41 x 158 m building at
    // (751, 556), exactly where the detailed T2 north satellite now stands.
    // Keep the original buffer and material ordering, omitting only triangles
    // wholly inside that footprint. The neighbouring warehouse ends at x=723.
    internal static SceneryMesh RemoveFormerSatellite(SceneryMesh mesh)
    {
        bool Inside(uint index)
        {
            var v = mesh.Vertices[2 * index];
            float x = C * v.X + S * v.Y, y = C * v.Y - S * v.X;
            return x is >= 728 and <= 774 && y is >= 475 and <= 637;
        }
        var kept = new List<uint>(mesh.Indices.Length);
        var groups = new SceneryGroup[mesh.Groups.Length];
        for (int g = 0; g < groups.Length; ++g)
        {
            var group = mesh.Groups[g];
            int start = kept.Count;
            for (int i = group.First; i < group.First + group.Count; i += 3)
            {
                uint a = mesh.Indices[i], b = mesh.Indices[i + 1], c = mesh.Indices[i + 2];
                if (Inside(a) && Inside(b) && Inside(c)) continue;
                kept.Add(a);
                kept.Add(b);
                kept.Add(c);
            }
            groups[g] = group with { First = start, Count = kept.Count - start };
        }
        return mesh with { Indices = kept.ToArray(), Groups = groups };
    }

    internal static IEnumerable<SceneryMesh> Build(HanedaScenerySettings options, CancellationToken token, IReadOnlySet<string>? resident)
    {
        token.ThrowIfCancellationRequested();
        bool terminals = options.Terminals;
        bool bridges = terminals && options.Bridges;
        bool towers = options.Towers;
        bool service = options.Service;
        bool central = options.Central;
        if (!terminals && !towers && !service && !central) yield break;

        bool lights = options.Lighting, doubleHeight = options.DoubleHeightEnableBit, shadows = options.Shadows;
        string id = $"haneda-terminal-detail#{terminals}#{bridges}#{towers}#{service}#{central}#{lights}#{doubleHeight}";
        // Keep GPU-resident buffers in place when only the anchor or shadow flag changes.
        if (resident?.Contains(id) == true)
        {
            yield return new SceneryMesh(id, 139.78, 35.55, [], [], [], []) { CastShadow = shadows };
            yield break;
        }
        SceneryMesh mesh;
        BuildGate.Wait(token);
        try
        {
            var packed = last?.Header.Id == id ? last : Generate();
            mesh = packed.ForUpload(shadows, token);
            token.ThrowIfCancellationRequested();
            last = packed;
        }
        finally { BuildGate.Release(); }
        yield return mesh;

        PackedDetail Generate()
        {
            var model = new Model(doubleHeight ? 2 : 1, lights, token);
            if (terminals) model.Terminals();
            if (terminals) model.AirportGarden();
            if (central)
            {
                model.BayshoreRoads();
                model.ParkingStructures(terminals);
                if (terminals) model.TerminalForecourts();
            }
            if (terminals && service) model.GroundEquipment();
            if (bridges) model.Bridges();
            if (towers) model.ControlTowers();
            if (service) model.Hangars();
            token.ThrowIfCancellationRequested();
            return model.Finish(id);
        }
    }

    private sealed partial class Model(float heightScale, bool lights, CancellationToken token)
    {
        private const int Pearl = 0xe3e6e2, Silver = 0xb0bec4, Steel = 0x82959e, Slate = 0x50616d;
        private const int Glass = 0x36596e, Ink = 0x1b2931, Timber = 0xbc8654, Ochre = 0xf5b744;
        private const int Warm = 0x9a6a39, Cool = 0x618093, RedLamp = 0xff0800;
        private static readonly Vector2 X = Vector2.UnitX, Y = Vector2.UnitY;
        private static readonly Vector3 Up = Vector3.UnitZ;
        private readonly PackedBuffer<Vector4>.Builder vertices = new(token);
        private readonly PackedBuffer<uint>.Builder indices = new(token);
        private bool usesAtlas;

        internal PackedDetail Finish(string id)
        {
            // Buildings.cs addresses consecutive (position, properties) texels
            // in rows of 1,024. Both solid and textured surfaces share a draw.
            while (vertices.Count % 1024 != 0) vertices.Add(default);
            var header = new SceneryMesh(id, 139.78, 35.55, [], [],
                usesAtlas ? [Materials.Atlas] : [], [new(usesAtlas ? 0 : -1, 0, indices.Count)]);
            return new(header, vertices.Finish(), indices.Finish());
        }

        private static Vector2 Left(Vector2 v) => new(-v.Y, v.X);
        private static Vector2 Polar(float angle) => new(MathF.Cos(angle), MathF.Sin(angle));

        private void Vertex(Vector3 p, int color, int emission, Panel panel, float u, float v)
        {
            vertices.Add(new(C * p.X - S * p.Y, S * p.X + C * p.Y, p.Z * heightScale, color));
            if (panel == Panel.Plain)
            {
                vertices.Add(new(0, 0, 0, lights ? emission : 0));
                return;
            }
            usesAtlas = true;
            // Mode 2 modulates the night light by the glass so that the
            // opaque window framing and reflections remain visible.
            vertices.Add(new(Materials.UV(panel, u, v), panel is Panel.Glass or Panel.Curtain or >= Panel.Exit16 ? 2 : 1,
                lights ? emission : 0));
        }

        private void Face(Vector3 a, Vector3 b, Vector3 c, Vector3? d, int rgb, int emission = 0, Panel panel = Panel.Plain)
        {
            if ((indices.Count & 4095) == 0) token.ThrowIfCancellationRequested();
            var n = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            float shade = .69f + .31f * Math.Max(0, -.54f * n.X - .22f * n.Y + .81f * n.Z);
            int color = (int)((rgb >> 16) * shade) << 16 | (int)((rgb >> 8 & 255) * shade) << 8 |
                (int)((rgb & 255) * shade);
            uint i = (uint)vertices.Count / 2;
            Vertex(a, color, emission, panel, 0, 1);
            Vertex(b, color, emission, panel, 1, 1);
            Vertex(c, color, emission, panel, 1, 0);
            indices.Add(i);
            indices.Add(i + 1);
            indices.Add(i + 2);
            if (d is not { } fourth) return;
            Vertex(fourth, color, emission, panel, 0, 0);
            indices.Add(i);
            indices.Add(i + 2);
            indices.Add(i + 3);
        }

        private void Wall(Vector2 a, Vector2 b, float bottom, float top, int rgb, int emission = 0, Panel panel = Panel.Plain) =>
            Face(new(a, bottom), new(b, bottom), new(b, top), new(a, top), rgb, emission, panel);

        private void Beam(Vector3 a, Vector3 b, float width, float height, int rgb, int emission = 0,
            Panel walls = Panel.Plain, Panel roof = Panel.Plain)
        {
            Vector3 side = new(Left(Vector2.Normalize(new(b.X - a.X, b.Y - a.Y))) * (width / 2), 0);
            var rise = Up * height;
            var p = a - side;
            var q = b - side;
            var r = b + side;
            var s = a + side;
            Face(p, q, q + rise, p + rise, rgb, emission, walls);
            Face(q, r, r + rise, q + rise, rgb, emission);
            Face(r, s, s + rise, r + rise, rgb, emission, walls);
            Face(s, p, p + rise, s + rise, rgb, emission);
            Face(p + rise, q + rise, r + rise, s + rise, rgb, emission, roof);
            if (a.Z > 0 || b.Z > 0) Face(s, r, q, p, rgb, emission);
        }

        private void Strip(Vector2 a, Vector2 b, float width, float z, float height, int rgb, int emission = 0,
            Panel walls = Panel.Plain, Panel roof = Panel.Plain) =>
            Beam(new(a, z), new(b, z), width, height, rgb, emission, walls, roof);

        private void Box(float x, float y, float width, float depth, float z, float height, int rgb, int emission = 0,
            Panel walls = Panel.Plain, Panel roof = Panel.Plain) =>
            Strip(new(x - width / 2, y), new(x + width / 2, y), depth, z, height, rgb, emission, walls, roof);

        // Share the centre and rim across the cap triangles. The same fan
        // draws wheel faces on a vertical plane and fans on HVAC housings.
        private void Disc(Vector3 center, Vector3 u, Vector3 v, int sides, int rgb, int emission, Panel panel)
        {
            uint start = (uint)vertices.Count / 2;
            Vertex(center, rgb, emission, panel, .5f, .5f);
            for (int i = 0; i < sides; ++i)
            {
                var a = Polar(MathF.Tau * i / sides);
                Vertex(center + a.X * u + a.Y * v, rgb, emission, panel, .5f + .5f * a.X, .5f - .5f * a.Y);
                indices.Add(start);
                indices.Add(start + (uint)i + 1);
                indices.Add(start + (uint)((i + 1) % sides) + 1);
            }
        }

        private void Drum(Vector2 center, float radius, float z, float height, int rgb, int sides = 12,
            float? upper = null, int emission = 0, Panel walls = Panel.Plain, Panel cap = Panel.Plain)
        {
            for (int i = 0; i < sides; ++i)
            {
                var a = Polar(MathF.Tau * i / sides);
                var b = Polar(MathF.Tau * (i + 1) / sides);
                Vector3 p = new(center + radius * a, z), q = new(center + radius * b, z);
                Vector3 r = new(center + (upper ?? radius) * b, z + height);
                Vector3 s = new(center + (upper ?? radius) * a, z + height);
                Face(p, q, r, s, rgb, emission, walls);
            }
            float top = upper ?? radius;
            Disc(new(center, z + height), Vector3.UnitX * top, Vector3.UnitY * top, sides, rgb, emission, cap);
            if (z > 0 && upper > radius)
                Disc(new(center, z), Vector3.UnitY * radius, Vector3.UnitX * radius, sides, rgb, emission, Panel.Plain);
        }
    }
}
