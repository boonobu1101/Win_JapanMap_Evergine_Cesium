using System.Numerics;

namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
    // Fan and lip tilt are relative to the cowl radius, duct position to
    // engine length. AxisY is in metres relative to the fuselage datum,
    // from representative ground clearances (airport manuals, section 2.3),
    // accounting for the flattened CFM56-7B and taller 767-400 gear.
    private readonly record struct Inlet(float Fan, float Duct, float Droop, int Blades, float AxisY);

    private static Inlet EngineInlet(AircraftShapeProfile p) => p.Airliner switch
    {
        AirlinerFamily.B737Classic => new(.67f, -.39f, .010f, 32, .29f), // JT8D
        AirlinerFamily.B737NG => new(.74f, -.11f, .047f, 24, .37f),      // CFM56-7B
        AirlinerFamily.B737Max => new(.76f, -.17f, .054f, 18, .54f),     // LEAP-1B
        AirlinerFamily.A320 when p.Neo => new(.82f, -.19f, .065f, 18, .27f),
        AirlinerFamily.A320 => new(.83f, -.08f, .045f, 36, .25f),        // CFM56-5B
        AirlinerFamily.EJet => new(.73f, -.18f, .040f, 24, .27f),       // CF34
        AirlinerFamily.B757 => new(.73f, -.35f, .025f, 24, .14f),       // RB211
        AirlinerFamily.B767 => new(.82f, -.09f, .035f, 38, p.Wingtip == WingtipStyle.Raked ? .79f : .69f),
        AirlinerFamily.A300 => new(.82f, -.09f, .035f, 38, .47f),        // CF6
        AirlinerFamily.A330 when p.Neo => new(.78f, -.24f, .050f, 20, .65f),
        AirlinerFamily.A330 => new(.74f, -.36f, .025f, 26, .50f),         // Trent 700
        _ => p.Family switch
        {
            WidebodyFamily.B777 => new(p.Wingtip == WingtipStyle.Raked ? .82f : .79f, -.175f, .020f, 22, 0),
            WidebodyFamily.B787 => new(.745f, -.185f, .040f, 18, 0),
            WidebodyFamily.A350 => new(.760f, -.263f, .060f, 22, 0),
            _ => default
        }
    };

    private static Vector3[] AddUnderwingEngines(
        List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
        AircraftShapeProfile profile, float dimensionScale, float wingY, AircraftMeshLevel level)
    {
        var root = profile.Diameter * 0.38f;
        var spanFraction = (profile.EngineLateral - root) / (profile.Span / 2 - root);
        var wingHeight = wingY + WingRise(spanFraction, profile, profile.Length * dimensionScale);
        var radius = profile.EngineRadius * dimensionScale;
        var length = profile.EngineLength * dimensionScale;
        var centerZ = profile.EngineLongitudinal * dimensionScale;
        // Approximate engine axis heights from the side views in the airport
        // planning drawings. Widebody fans sit forward of the wing, with just
        // the smaller core nozzle and pylon below its leading edge.
        bool airliner = profile.Airliner != AirlinerFamily.None;
        var centerY = airliner ? EngineInlet(profile).AxisY * dimensionScale : profile.Family switch
        {
            WidebodyFamily.B777 => wingY - .53f * radius,
            WidebodyFamily.B787 => wingY - .35f * radius,
            WidebodyFamily.A350 => wingY - .47f * radius,
            _ => wingHeight - 1.42f * radius
        };

        // Sweep the pylon up into the wing. Both ends penetrate the adjoining solid,
        // including where the nacelle sits ahead of the leading edge on the 787.
        var leadingEdge = dimensionScale * (airliner
            ? WingEdges(profile, AirlinerWing(profile.Airliner), profile.EngineLateral).Lead
            : Lerp(profile.WingRootLead, profile.WingTipLead, spanFraction));
        for (var side = -1; side <= 1; side += 2)
        {
            if (airliner || profile.Family != WidebodyFamily.None)
            {
                AddSweptPylon(positions, indices, primitives, side * profile.EngineLateral * dimensionScale,
                    centerY, centerZ, radius, length, wingHeight, leadingEdge);
                continue;
            }
            AddVerticalQuadPrism(positions, indices, primitives,
                side * profile.EngineLateral * dimensionScale, 0.37f * radius,
                centerY + radius * 0.70f, centerZ + length * 0.32f,
                wingHeight, leadingEdge - length * 0.05f,
                wingHeight, leadingEdge - length * 0.63f,
                centerY + radius * 0.70f, centerZ - length * 0.28f, 1);
        }

        return AddNacellePair(positions, indices, primitives, profile, dimensionScale, centerY, level);
    }

    private static void AddSweptPylon(List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
        float x, float y, float z, float radius, float length, float wingY, float leadingEdge)
    {
        // Cross sections start in the top of the fan cowl, widen at the
        // engine mount, then narrow into the underside of the swept wing.
        var primitive = BeginPrimitive(indices, primitives, 1);
        var start = positions.Count / 3;
        Section(z + length * .29f, .025f, y + radius * .91f, y + radius * 1.012f);
        Section(z + length * .10f, .160f, y + radius * .72f, y + radius * 1.086f);
        Section(z - length * .19f, .177f, y + radius * .41f, y + radius * 1.040f);
        // Long, closely mounted pods (737-200) extend behind the leading
        // edge. Keep the aft sections in order even for that installation.
        float foot = MathF.Min(leadingEdge - length * .23f, z - length * .26f);
        Section(foot, .123f, y + radius * .38f, wingY + radius * .10f);
        Section(MathF.Min(leadingEdge - length * .52f, z - length * .39f), .020f,
            wingY - radius * .04f, wingY + radius * .04f);
        AddQuadIndices(indices, start, start + 1, start + 2, start + 3);
        var end = positions.Count / 3 - 4;
        AddQuadIndices(indices, end, end + 3, end + 2, end + 1);
        primitive.IndexCount = indices.Count - primitive.StartIndex;

        void Section(float station, float width, float bottom, float top)
        {
            var ring = positions.Count / 3;
            var dx = width * radius;
            positions.AddRange([x - dx, bottom, station, x + dx, bottom, station,
                                x + dx, top, station, x - dx, top, station]);
            if (ring == start) return;
            for (int i = 0; i < 4; i++)
            {
                int next = (i + 1) % 4;
                AddQuadIndices(indices, ring - 4 + i, ring + i, ring + next, ring - 4 + next);
            }
        }
    }

    private static Vector3[] AddRearEngines(
        List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
        AircraftShapeProfile profile, float dimensionScale, float bodyCenterY, float bodyHeight,
        AircraftMeshLevel level)
    {
        var centerY = bodyCenterY + bodyHeight * 0.07f;
        var centerZ = profile.EngineLongitudinal * dimensionScale;
        var length = profile.EngineLength * dimensionScale;
        var root = profile.Diameter * dimensionScale * 0.36f;
        var tip = profile.EngineLateral * dimensionScale;
        for (var side = -1; side <= 1; side += 2)
        {
            AddQuadPrism(positions, indices, primitives,
                side * root, centerZ + length * 0.31f, side * tip, centerZ + length * 0.13f,
                side * tip, centerZ - length * 0.25f, side * root, centerZ - length * 0.13f,
                centerY, bodyHeight * 0.11f, 1);
        }

        return AddNacellePair(positions, indices, primitives, profile, dimensionScale, centerY, level);
    }

    private const float SpinnerBase = .36f, SpinnerTip = .403f, SpinnerRadius = .122f;

    private static Vector3[] AddNacellePair(
        List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
        AircraftShapeProfile profile, float dimensionScale, float centerY, AircraftMeshLevel level)
    {
        bool wide = profile.Family != WidebodyFamily.None;
        bool dreamliner = profile.Family == WidebodyFamily.B787;
        bool detailed = wide || profile.Airliner != AirlinerFamily.None;
        bool chevrons = dreamliner || profile.Airliner == AirlinerFamily.B737Max;
        var segments = level switch
        {
            AircraftMeshLevel.HighPrecision when detailed => chevrons ? 36 : wide ? 32 : 28,
            AircraftMeshLevel.Detailed when detailed => chevrons ? 24 : wide ? 20 : 18,
            AircraftMeshLevel.Simple => 10,
            AircraftMeshLevel.HighPrecision => 24,
            _ => 16
        };
        var radius = profile.EngineRadius * dimensionScale;
        var length = profile.EngineLength * dimensionScale;
        var centerZ = profile.EngineLongitudinal * dimensionScale;
        var centerX = profile.EngineLateral * dimensionScale;
        var flattened = profile.Airliner == AirlinerFamily.B737NG;
        var inlet = EngineInlet(profile);
        float fan = inlet.Fan;
        float duct = inlet.Duct;
        const float faceZ = .295f;
        // Revolve a single closed section. Z goes from exhaust towards the nose,
        // then folds back around the lip into the recessed fan and spinner.
        // The material applies to the strip joining the preceding station.
        ReadOnlySpan<(float Z, float Radius, int Material)> stations = profile.Airliner == AirlinerFamily.B737Classic ?
        [
            // The 737-200 has a long, narrow JT8D pod with a common exhaust.
            // Keep the nozzle open at the back, including its metal shroud.
            (-.50f, 0, 5),
            (-.39f, .54f, 5),
            (-.50f, .61f, 5),
            (-.50f, .69f, 7),
            (-.36f, .80f, 7),
            (-.32f, .84f, 1),
            (-.22f, .88f, 3),
            (-.02f, .92f, 3),
            (.16f, .985f, 3),
            (.30f, 1, 3),
            (.426f, .936f, 3),
            (.481f, .865f, 1),
            (.50f, .745f, 1),
            (.474f, fan, 1),
            (faceZ, fan, 5),
            (faceZ, .175f, 5),
            (SpinnerBase, SpinnerRadius, 5),
            (SpinnerTip, 0, 5)
        ] : detailed ?
        [
            (-.50f, 0, 5),
            (-.392f, .163f, 5),
            (-.425f, .332f, 5),
            (-.405f, .370f, 7),
            (duct + .072f, .568f, 7),
            (duct + .072f, .746f, 5),
            (duct, .806f, 5),
            (duct, .833f, 1),
            (.036f, .968f, 3),
            (.277f, 1, 3),
            (.428f, .972f, 3),
            (.485f, .933f, 1),
            (.50f, fan + .057f, 1),
            (.466f, fan, 1),
            (faceZ, fan, 5),
            (faceZ, .175f, 5),
            (SpinnerBase, SpinnerRadius, 5),
            (SpinnerTip, 0, 5)
        ] :
        [
            (-0.50f, 0, 5),
            (-0.50f, 0.42f, 5),
            (-0.27f, 0.61f, 1),
            (-0.23f, 0.78f, 1),
            ( 0.04f, 0.97f, 3),
            ( 0.34f, 1.00f, 3),
            ( 0.47f, 0.96f, 3),
            ( 0.50f, 0.89f, 1),
            ( 0.47f, 0.81f, 1),
            ( 0.34f, 0.78f, 5),
            ( 0.34f, 0.17f, 5),
            ( 0.43f, 0, 1)
        ];
        var start = positions.Count / 3;
        var verticesPerEngine = 2 + segments * (stations.Length - 2);
        var exhaustZ = centerZ + length * stations[0].Z;
        Vector3[] exhausts = [new(-centerX, centerY, exhaustZ), new(centerX, centerY, exhaustZ)];
        foreach (var exhaust in exhausts)
        {
            var x = exhaust.X;
            positions.AddRange([x, exhaust.Y, exhaust.Z]);
            for (var ring = 1; ring < stations.Length - 1; ring++)
            {
                var station = stations[ring];
                for (var i = 0; i < segments; i++)
                {
                    var (sin, cos) = MathF.SinCos(MathF.Tau * i / segments);
                    var z = station.Z;
                    // Offset both sides of the 787 and MAX bypass lip. The
                    // material boundary and inner wall share the same teeth.
                    if (chevrons && (ring is 6 or 7) && i % 2 == 0)
                        z -= dreamliner ? .048f : .040f;
                    else if (detailed && ring is >= 10 and <= 13)
                        z += sin * inlet.Droop * radius / length * (ring == 10 ? .5f : 1);

                    // The CFM56-7B's flattened bottom is part of the outer
                    // cowling only. The fan and throat retain circular sections.
                    var y = station.Radius * sin;
                    if (flattened && ring is >= 6 and <= 12 && y < -.70f)
                        y = -.70f + (y + .70f) * .64f;

                    positions.Add(x + radius * station.Radius * cos);
                    positions.Add(centerY + radius * y);
                    positions.Add(centerZ + length * z);
                }
            }
            positions.AddRange([x, centerY, centerZ + length * stations[^1].Z]);
        }

        // Batch both engines by material. The final dark primitive also hosts the windows.
        foreach (var material in (ReadOnlySpan<int>)[3, 1, 7, 5])
        {
            if (material == 7 && !detailed) continue;
            var primitive = BeginPrimitive(indices, primitives, material);
            for (var engine = 0; engine < exhausts.Length; engine++)
            {
                var offset = start + engine * verticesPerEngine;
                for (var ring = 1; ring < stations.Length; ring++)
                {
                    if (stations[ring].Material != material)
                    {
                        continue;
                    }

                    var front = offset + 1 + (ring - 1) * segments;
                    var rear = front - segments;
                    for (var i = 0; i < segments; i++)
                    {
                        var next = (i + 1) % segments;
                        if (ring == 1)
                        {
                            indices.AddRange([(ushort)offset, (ushort)(front + next), (ushort)(front + i)]);
                        }
                        else if (ring == stations.Length - 1)
                        {
                            indices.AddRange([(ushort)(rear + i), (ushort)(rear + next), (ushort)front]);
                        }
                        else
                        {
                            AddQuadIndices(indices, rear + i, rear + next, front + next, front + i);
                        }
                    }
                }
                if (detailed && material == 1)
                    AddSpinnerMark(positions, indices, exhausts[engine].X, centerY, centerZ, radius, length,
                        level == AircraftMeshLevel.HighPrecision);
                else if (material == 7)
                    AddSweptFan(positions, indices, exhausts[engine].X, centerY, centerZ + length * faceZ,
                        radius, fan, inlet.Blades, level == AircraftMeshLevel.HighPrecision);
            }
            primitive.IndexCount = indices.Count - primitive.StartIndex;
        }
        return exhausts;
    }

    private static void AddSpinnerMark(List<float> positions, List<ushort> indices,
        float x, float y, float z, float radius, float length, bool high)
    {
        // Follow the conical spinner, leaving the rest of the intake dark.
        // A slight forward offset keeps the stripe clear of the faceted surface.
        var steps = high ? 22 : 14;
        for (int i = 0; i <= steps; i++)
        {
            var t = (float)i / steps;
            var (sin, cos) = MathF.SinCos(MathF.Tau * 1.25f * t);
            var k = positions.Count / 3;
            for (int edge = 0; edge < 2; edge++)
            {
                float r = .108f * t + .012f * edge;
                positions.Add(x + radius * r * cos);
                positions.Add(y + radius * r * sin);
                positions.Add(z + length * Lerp(SpinnerTip, SpinnerBase, r / SpinnerRadius) + .009f * radius);
            }
            if (i > 0)
                AddQuadIndices(indices, k - 2, k - 1, k + 1, k);
        }
    }

    private static void AddSweptFan(List<float> positions, List<ushort> indices, float x, float y, float z,
        float radius, float fan, int blades, bool high)
    {
        // Shared by the airborne and gear-down models. Each blade is a single
        // twisted strip, with an extra bend for close-up viewing.
        var pitch = MathF.Tau / blades;
        for (int i = 0; i < blades; i++)
        {
            int start = positions.Count / 3;
            Edge(.157f, i, .018f, .72f);
            if (high) Edge(fan * .63f, i - .14f, .076f, .86f);
            Edge(fan - .010f, i + .45f, .047f, .63f);

            void Edge(float r, float phase, float depth, float chord)
            {
                int k = positions.Count / 3;
                Point(r, phase, depth);
                Point(r, phase + chord, .007f);
                if (k == start) return;
                AddQuadIndices(indices, k - 2, k, k + 1, k - 1);
            }
        }
        void Point(float r, float phase, float depth)
        {
            var (sin, cos) = MathF.SinCos(phase * pitch);
            positions.Add(x + radius * r * cos);
            positions.Add(y + radius * r * sin);
            positions.Add(z + radius * depth);
        }
    }
}
