using System.Numerics;

namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
    // The tip bend and nav lamp share one station, independent of model scale.
    private static float JetTipRoot(JetPlan jet) => jet.Span * .5f - Math.Max(jet.Diameter * .0245f,
        jet.TipRise * (jet.TipRise < .6f ? 2.2f : .42f));

    private static float JetWingY(JetPlan jet, float t)
    {
        float exposed = JetTipRoot(jet) - jet.Diameter * .4f;
        float rise = jet.Length < 18 ? .075f : .053f;
        return JetWingRoot(jet) + exposed * t * (rise + .016f * t*t);
    }

    private static Vector3 BusinessWingLamp(AircraftShapeProfile profile, float length)
    {
        var jet = JetDimensions(profile.BusinessCode!);
        return new Vector3(JetTipRoot(jet), JetWingY(jet, 1),
            (profile.WingTipLead + profile.WingTipTrail) * .5f) * (length / jet.Length);
    }

    private static Vector3 BusinessLandingLamp(AircraftShapeProfile profile)
    {
        var jet = JetDimensions(profile.BusinessCode!);
        return new Vector3(Lerp(jet.Diameter * .4f, JetTipRoot(jet), .10f), JetWingY(jet, .10f),
            Lerp(profile.WingRootLead, profile.WingTipLead, .10f) + .02f) / jet.Length;
    }

    private readonly record struct JetSection(float Span, float Y, float Lead, float Trail, float Thickness, float Tilt = 0);

    private static void AddBusinessSurfaces(List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
        AircraftShapeProfile profile, JetPlan jet, float nose, float scale, AircraftMeshLevel level)
    {
        float root = jet.Diameter * .4f, tip = JetTipRoot(jet);
        float center = jet.Depth * .52f, length = jet.Length;
        float top = center + profile.FinHeight;
        float baseThickness = jet.Diameter * .08f;
        bool high = level == AircraftMeshLevel.HighPrecision;
        bool cruciform = !profile.TTail;
        float mountFraction = profile.BusinessCode switch { "C68A" => .38f, "C560" => .53f, "F2TH" => .55f, _ => .953f };
        float mount = center + profile.FinHeight * mountFraction;

        // Fuselage ends ahead of the stabilizer tips. The dorsal fillet rises
        // from the constant section, meeting the swept rudder at the tail cone.
        float foot = jet.ConeEnd - .172f * length;
        float finTop = cruciform ? .902f : .851f;
        float rudder = cruciform ? .988f : .956f;
        Loft(0, 2, [
            new(0, center + jet.Depth*.14f, foot-.09f*length, jet.ConeEnd-.03f*length, baseThickness),
            new(0, center + jet.Depth*.35f, foot-.08f*length, jet.ConeEnd, baseThickness * 1.02f),
            new(0, center + jet.Depth*.48f, foot, jet.ConeEnd+.005f*length, baseThickness),
            new(0, top - .11f*jet.Depth, (finTop-.016f)*length, rudder*length, baseThickness*.64f),
            new(0, top - .018f*jet.Depth, finTop*length, rudder*length, baseThickness*.51f),
            new(0, top, (finTop+.009f)*length, (rudder-.008f)*length, baseThickness*.22f)
        ]);
        float tailLead = (cruciform ? .777f : .832f) * length;
        float tailTrail = (cruciform ? .902f : .963f) * length;
        float half = jet.TailSpan / 2;
        float tailDrop = profile.TTail ? .028f * half : 0;
        float thickness = .088f * jet.Depth;
        for (int side = -1; side <= 1; side += 2)
            Loft(side, 6, [
                new(0, mount, tailLead, tailTrail, thickness),
                new(.13f*half, mount, tailLead + .012f*length, tailTrail + .004f*length, thickness*.93f),
                new(.94f*half, mount-tailDrop, .933f*length, .997f*length, thickness*.40f),
                new(half, mount-tailDrop, .946f*length, length, thickness*.22f)
            ]);

        // The straight Citation wings taper about their mid-chord; the larger
        // swept jets have a deeper inboard trailing edge and upturned tips.
        float bend = .5f * (jet.RootTrail - jet.RootLead);
        float kink = jet.Length >= 18 ? .205f : .045f;
        JetSection Wing(float t) => new(Lerp(root, tip, t), JetWingY(jet, t),
            Lerp(jet.RootLead, jet.TipLead, t),
            Lerp(jet.RootTrail, jet.TipTrail, t) + bend*kink*(1-Math.Abs(t-.32f)/(t < .32f ? .32f : .68f)),
            Lerp(bend*.24f, (jet.TipTrail-jet.TipLead)*.085f, t));
        JetSection Turn(float t)
        {
            float x = Lerp(tip, jet.Span*.5f, t);
            float y = JetWingY(jet, 1) + jet.TipRise*t*t;
            float tipChord = jet.TipTrail - jet.TipLead;
            float aft = t*jet.TipRise*.45f;
            return new(x, y, jet.TipLead + aft + t*tipChord*.40f, jet.TipTrail + aft - t*tipChord*.25f,
                tipChord * (.085f - .062f*t), t * 1.28f);
        }
        Span<JetSection> rows = stackalloc JetSection[10];
        int count = 0;
        rows[count++] = Wing(0);
        rows[count++] = Wing(.10f);
        rows[count++] = Wing(.32f);
        rows[count++] = Wing(.60f);
        rows[count++] = Wing(.85f);
        rows[count++] = Wing(1);
        if (jet.TipRise > 0)
        {
            rows[count++] = Turn(.32f);
            rows[count++] = Turn(.62f);
            rows[count++] = Turn(.86f);
            rows[count++] = Turn(1);
        }
        else
        {
            rows[count++] = Wing(1) with { Span = jet.Span*.5f, Thickness = .015f };
        }
        for (int side = -1; side <= 1; side += 2)
        {
            Loft(side, 1, rows[..count]);
            if (high)
            {
                FlapTrack(side, Wing(.32f));
                FlapTrack(side, Wing(.60f));
            }
        }
        // Rounded fairing around the low wing box, smoothly buried at both ends.
        float chord = jet.RootTrail - jet.RootLead;
        FuselageSection Fair(float d, float width, float depth) =>
            new(0, jet.Depth * .10f * scale, nose - (jet.RootLead + d*chord) * scale,
                width * jet.Diameter * scale, depth * jet.Depth * scale);
        AddSectionedEllipticPrism(positions, indices, primitives, [
            Fair(1.44f,.31f,.11f), Fair(1.14f,.88f,.34f), Fair(.90f,1.04f,.39f),
            Fair(.42f,1.07f,.38f), Fair(.06f,.84f,.30f), Fair(-.26f,.33f,.12f)
        ], 0, high ? 18 : 10);

        void FlapTrack(int side, JetSection row)
        {
            float x = side * row.Span * scale;
            float size = jet.Depth * scale;
            float y = row.Y * scale - .10f * row.Thickness * scale;
            float z = nose - row.Trail * scale;
            AddSectionedEllipticPrism(positions, indices, primitives, [
                new(x, y, z - .12f*size, .008f*size,.009f*size),
                new(x, y-.025f*size, z, .068f*size,.085f*size),
                new(x, y-.035f*size, z+.24f*size, .084f*size,.095f*size),
                new(x, y, z+.45f*size, .020f*size,.020f*size)
            ], 1, 6);
        }

        // +X is starboard. Rotate the airfoil around the chord as the tip rises.
        // side=0 is the vertical fin and uses the same closed contour.
        void Loft(int side, int material, ReadOnlySpan<JetSection> stations)
        {
            ReadOnlySpan<(float T, float H)> contour = [
                (0,0), (.04f,.29f), (.27f,.52f), (.68f,.28f),
                (1,0), (.68f,-.17f), (.27f,-.40f), (.04f,-.23f)
            ];
            var skin = BeginPrimitive(indices, primitives, material);
            int first = positions.Count / 3;
            int n = contour.Length;
            foreach (var s in stations)
            {
                var (sin, cos) = MathF.SinCos(s.Tilt);
                foreach (var (t,h) in contour)
                {
                    float offset = h * s.Thickness;
                    float x = side == 0 ? offset : side * Math.Min(jet.Span/2, s.Span - offset*sin);
                    positions.Add(x*scale);
                    positions.Add((side == 0 ? s.Y : s.Y + offset*cos)*scale);
                    positions.Add(nose - Lerp(s.Lead, s.Trail, t)*scale);
                }
            }
            int last = first + n*(stations.Length-1);
            for (int row = first; row < last; row += n)
            for (int i = 0; i < n; i++)
            {
                int a = row+i, b = row+(i+1)%n;
                if (side > 0) AddQuadIndices(indices, a, a+n, b+n, b);
                else AddQuadIndices(indices, a, b, b+n, a+n);
            }
            for (int i = 1; i < n-1; i++)
            {
                int a = side > 0 ? i : i+1, b = side > 0 ? i+1 : i;
                indices.AddRange([(ushort)first,(ushort)(first+a),(ushort)(first+b),
                    (ushort)last,(ushort)(last+b),(ushort)(last+a)]);
            }
            skin.IndexCount = indices.Count - skin.StartIndex;
        }
    }
}
