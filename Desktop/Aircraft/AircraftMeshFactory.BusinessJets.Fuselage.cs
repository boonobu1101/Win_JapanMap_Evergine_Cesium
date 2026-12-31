using System.Numerics;

namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
    private static FuselageSection[] BusinessHull(AircraftShapeProfile profile, JetPlan jet, float nose, float scale)
    {
        // Stations run aft to forward. Crown and keel are fractions of cabin
        // depth relative to the axis. The upsweep clears the rear fuselage
        // below the nacelles without tapering through the last cabin window.
        float end = MathF.Max(jet.Last + jet.Diameter * .29f, jet.EngineAt - jet.Cowl * .34f);
        float run = jet.ConeEnd - end;
        float deck = jet.DeckStart, width = jet.Diameter;
        bool honda = profile.BusinessCode == "HDJT";
        bool blunt = profile.BusinessCode is "CL60" or "C68A";
        float tip = honda ? -.28f : blunt ? -.14f : -.21f;
        float hood = honda ? .15f : .07f;
        return [
            Ring(jet.ConeEnd,     .064f, .247f, .183f),
            Ring(end + .94f*run,  .162f, .296f, .126f),
            Ring(end + .76f*run,  .414f, .402f,-.065f),
            Ring(end + .56f*run,  .658f, .460f,-.241f),
            Ring(end + .34f*run,  .865f, .489f,-.401f),
            Ring(end + .16f*run,  .962f, .499f,-.481f),
            Ring(end,                1, .500f,-.500f),
            Ring(deck + .93f*width,  1, .500f,-.500f),
            Ring(deck + .62f*width,.99f, .476f,-.498f),
            Ring(deck + .47f*width,.97f, .435f,-.491f),
            Ring(deck + .33f*width,.94f, .342f,-.484f),
            Ring(deck + .14f*width,.89f, Lerp(hood,.342f,.42f),-.469f),
            Ring(deck,               .82f, hood,-.452f),
            Ring(deck*.83f, blunt ? .77f : .72f, hood-.046f,-.427f),
            Ring(deck*.56f, blunt ? .64f : .53f, Lerp(tip,hood,.66f),-.386f),
            Ring(deck*.28f, blunt ? .43f : .32f, Lerp(tip,hood,.39f), Lerp(tip,-.386f,.69f)),
            Ring(deck*.09f, blunt ? .24f : .16f, tip+.062f,tip-.064f),
            Ring(deck*.02f,        .074f, tip+.029f,tip-.031f),
            Ring(0,                .012f, tip+.006f,tip-.006f)
        ];

        FuselageSection Ring(float d, float beam, float crown, float keel) =>
            new(0, (.52f + (crown+keel)*.5f) * jet.Depth * scale, nose - d*scale,
                beam * width * scale, (crown-keel) * jet.Depth * scale);
    }

    private static Vector3[] AddBusinessEngines(
        List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
        AircraftShapeProfile profile, JetPlan jet, float scale, AircraftMeshLevel level)
    {
        float y = jet.EngineY * scale, z = profile.EngineLongitudinal * scale;
        float radius = jet.Radius * scale, length = jet.Cowl * scale;
        for (int side = -1; side <= 1; side += 2)
        {
            float x = side * jet.Lateral * scale;
            if (profile.BusinessCode == "HDJT")
            {
                // Swept struts rise from the wing, leaving a clear gap between
                // the nacelles and the cabin on the HondaJet.
                float root = jet.Diameter * .4f;
                float wing = JetWingY(jet, (jet.Lateral-root)/(JetTipRoot(jet)-root)) * scale;
                AddVerticalQuadPrism(positions, indices, primitives, x, radius*.35f,
                    wing,             z + length*.50f,
                    y - radius*.58f,  z + length*.23f,
                    y - radius*.58f,  z - length*.18f,
                    wing,             z + length*.22f, 1);
            }
            else
            {
                float root = side * jet.Diameter * .29f * scale;
                AddQuadPrism(positions, indices, primitives,
                    root, z + length*.30f, x, z + length*.14f,
                    x, z - length*.24f, root, z - length*.14f, y, jet.Depth * scale * .09f, 1);
            }
        }
        var exhausts = AddNacellePair(positions, indices, primitives, profile, scale, y, level);
        if (level != AircraftMeshLevel.Simple)
        {
            var fan = BeginPrimitive(indices, primitives, 7);
            foreach (var engine in exhausts)
                AddSweptFan(positions, indices, engine.X, y, z + .34f*length, radius, .78f,
                    jet.Radius < .6f ? 14 : 18, level == AircraftMeshLevel.HighPrecision);
            fan.IndexCount = indices.Count - fan.StartIndex;
        }
        return exhausts;
    }

    private static (int Start, int End, int Stride) BusinessGlazing(
        List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
        AircraftShapeProfile profile, JetPlan jet, FuselageSection[] body, float scale, AircraftMeshLevel level)
    {
        float nose = body[^1].Z;
        bool high = level == AircraftMeshLevel.HighPrecision;
        // Gulfstream's broad oval windows and the Mustang's horizontal ovals
        // contrast with the taller, softly rounded Citation and Global panes.
        var (width, height, round) = profile.BusinessCode switch
        {
            "GLF4" => (.66f, .47f, 1f),
            "GLF6" => (.72f, .50f, 1f),
            "C510" => (.42f, .26f, 1f),
            "C68A" => (.37f, .45f, .80f),
            "GL7T" or "GLEX" => (.40f, .51f, .70f),
            "CL60" or "F2TH" => (.36f, .46f, .71f),
            "PC24" => (.32f, .40f, .62f),
            "HDJT" => (.31f, .39f, .80f),
            _ => (.28f, .36f, .73f)
        };
        int points = high ? 16 : 8;
        int start = indices.Count;
        var glass = BeginPrimitive(indices, primitives, 5);
        float sill = jet.Depth * .634f;
        // On these configurations the entry door replaces a pane on the
        // port side. Each window has its own cabin-light ID on upload.
        bool extra = profile.BusinessCode is "C25C" or "C68A" or "GL7T" or "CL60";
        float entry = (jet.DeckStart + .91f*jet.Diameter + jet.First - width*.5f)*.5f;
        if (profile.BusinessCode is "C25A" or "C560") entry = jet.First; // glazed door
        for (int i = extra ? -1 : 0; i < jet.PortWindows; i++)
        {
            float d = i < 0 ? entry : Lerp(jet.First, jet.Last, (float)i / (jet.PortWindows - 1));
            for (int side = i < 0 ? 1 : -1; side <= 1; side += 2)
            {
                int first = positions.Count / 3;
                SidePoint(side, d, sill);
                for (int k = 0; k < points; k++)
                {
                    var (sin, cos) = MathF.SinCos((k + .5f) * MathF.Tau / points);
                    SidePoint(side, d + width*.5f * Rounded(cos), sill + height*.5f * Rounded(sin));
                    int a = first + k + 1, b = first + (k+1)%points + 1;
                    indices.Add((ushort)first);
                    indices.Add((ushort)(side > 0 ? a : b));
                    indices.Add((ushort)(side > 0 ? b : a));
                }
            }
        }
        int end = indices.Count;
        glass.IndexCount = end - start;

        // Front glass follows the narrowing nose. Sample in two directions
        // so individual panes remain above the hood even from the side.
        var cockpit = BeginPrimitive(indices, primitives, 5);
        int panes = profile.BusinessCode is "CL60" or "GL7T" or "GLEX" or "F2TH" ? 3 : 2;
        int cols = high ? 6 : 4, rows = high ? 4 : 3;
        for (int side = -1; side <= 1; side += 2)
        for (int pane = 0; pane < panes; pane++)
        for (int row = 0; row <= rows; row++)
        for (int col = 0; col <= cols; col++)
        {
            float u = (float)row/rows;
            float t = (pane + Lerp(.034f, .966f, (float)col/cols)) / panes;
            float d = jet.DeckStart + jet.Diameter * (.36f*u + (.84f-.29f*u)*t*t);
            float z = nose - d*scale;
            var s = ShellAt(body, z);
            var (sin, cos) = MathF.SinCos(t*(1.46f-.43f*u));
            int k = positions.Count / 3;
            positions.Add(side * s.Sx * .513f * sin);
            positions.Add(s.Cy + s.Sy * .513f * cos);
            positions.Add(z);
            if (row == 0 || col == 0) continue;
            int a = k - cols - 2;
            if (side > 0) AddQuadIndices(indices, a, a+1, k, k-1);
            else AddQuadIndices(indices, a, k-1, k, a+1);
        }
        cockpit.IndexCount = indices.Count - cockpit.StartIndex;
        if (high)
        {
            var frame = BeginPrimitive(indices, primitives, 7);
            Door(entry, jet.Diameter > 2.4f ? .85f : .68f, jet.Depth*.71f);
            if (profile.BusinessCode == "PC24") Door(10.03f, 1.30f, 1.25f);
            frame.IndexCount = indices.Count - frame.StartIndex;
        }
        return (start, end, points*3);

        float Rounded(float v) => MathF.CopySign(MathF.Pow(Math.Abs(v), round), v);

        void SidePoint(int side, float d, float y)
        {
            float z = nose - d*scale;
            var s = ShellAt(body, z);
            float t = 2*(y*scale - s.Cy)/s.Sy;
            positions.Add(side * (.5f * s.Sx * MathF.Sqrt(Math.Max(0, 1-t*t)) + .014f*scale));
            positions.Add(y*scale);
            positions.Add(z);
        }

        void Door(float d, float w, float h)
        {
            const int corners = 32;
            int first = positions.Count / 3;
            for (int i = 0; i < corners; i++)
            {
                var (sin, cos) = MathF.SinCos(MathF.Tau * i / corners);
                float x = MathF.CopySign(MathF.Pow(Math.Abs(cos), .40f), cos);
                float y = MathF.CopySign(MathF.Pow(Math.Abs(sin), .72f), sin);
                SidePoint(-1, d + w*.5f*x, jet.Depth*.51f + h*.5f*y);
                SidePoint(-1, d + (w*.5f-.018f)*x, jet.Depth*.51f + (h*.5f-.018f)*y);
                int k = first + 2*i, next = first + 2*((i+1)%corners);
                AddQuadIndices(indices, k, k+1, next+1, next);
            }
        }
    }
}
