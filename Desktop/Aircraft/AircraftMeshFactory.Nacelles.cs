using System.Numerics;

namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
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
        var centerY = profile.Family switch
        {
            WidebodyFamily.B777 => wingY - .53f * radius,
            WidebodyFamily.B787 => wingY - .35f * radius,
            WidebodyFamily.A350 => wingY - .47f * radius,
            _ => wingHeight - 1.42f * radius
        };

        // Sweep the pylon up into the wing. Both ends penetrate the adjoining solid,
        // including where the nacelle sits ahead of the leading edge on the 787.
        var leadingEdge = Lerp(profile.WingRootLead, profile.WingTipLead, spanFraction) * dimensionScale;
        for (var side = -1; side <= 1; side += 2)
        {
            if (profile.Family != WidebodyFamily.None)
            {
                AddWidePylon(positions, indices, primitives, side * profile.EngineLateral * dimensionScale,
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

    private static void AddWidePylon(List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
        float x, float y, float z, float radius, float length, float wingY, float leadingEdge)
    {
        // Cross sections start in the top of the fan cowl, widen at the
        // engine mount, then narrow into the underside of the swept wing.
        var primitive = BeginPrimitive(indices, primitives, 1);
        var start = positions.Count / 3;
        Section(z + length * .29f, .025f, y + radius * .91f, y + radius * 1.012f);
        Section(z + length * .10f, .160f, y + radius * .72f, y + radius * 1.086f);
        Section(z - length * .19f, .177f, y + radius * .41f, y + radius * 1.040f);
        Section(leadingEdge - length * .23f, .123f, y + radius * .38f, wingY + radius * .10f);
        Section(leadingEdge - length * .52f, .020f, wingY - radius * .04f, wingY + radius * .04f);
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
        var segments = level switch
        {
            AircraftMeshLevel.HighPrecision when wide => dreamliner ? 36 : 32,
            AircraftMeshLevel.Detailed when wide => dreamliner ? 24 : 20,
            AircraftMeshLevel.Simple => 10,
            AircraftMeshLevel.HighPrecision => 24,
            _ => 16
        };
        var radius = profile.EngineRadius * dimensionScale;
        var length = profile.EngineLength * dimensionScale;
        var centerZ = profile.EngineLongitudinal * dimensionScale;
        var centerX = profile.EngineLateral * dimensionScale;
        var flattened = profile.Wingtip == WingtipStyle.Blended;

        // GE90, GEnx-1B and Trent XWB representatives. Face radius relative to
        // the cowl, end of bypass duct relative to engine length, and inlet
        // droop. The A350 cowl ends about 6.06 m along the 7.94 m assembly.
        var (fan, duct, droop) = profile.Family switch
        {
            WidebodyFamily.B777 => (profile.Wingtip == WingtipStyle.Raked ? .82f : .79f, -.175f, .020f),
            WidebodyFamily.B787 => (.745f, -.185f, .040f),
            WidebodyFamily.A350 => (.760f, -.263f, .060f),
            _ => default
        };
        const float faceZ = .295f;
        // Revolve a single closed section. Z goes from exhaust towards the nose,
        // then folds back around the lip into the recessed fan and spinner.
        // The material applies to the strip joining the preceding station.
        ReadOnlySpan<(float Z, float Radius, int Material)> stations = wide ?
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
                    // Offset both sides of the Dreamliner's bypass lip. The
                    // material boundary and inner wall share the same teeth.
                    if (dreamliner && (ring is 6 or 7) && i % 2 == 0)
                    {
                        z -= .048f;
                    }
                    else if (profile.Wingtip == WingtipStyle.Split && ring == 3 && i % 2 == 0)
                    {
                        z -= 0.06f;
                    }
                    else if (wide && ring is >= 10 and <= 13)
                    {
                        z += sin * droop * radius / length * (ring == 10 ? .5f : 1);
                    }

                    var y = station.Radius * sin;
                    if (flattened && y < -0.57f)
                    {
                        y = -0.57f + (y + 0.57f) * 0.58f;
                    }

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
            if (material == 7 && !wide) continue;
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
                if (wide && material == 1)
                    AddSpinnerMark(positions, indices, exhausts[engine].X, centerY, centerZ, radius, length,
                        level == AircraftMeshLevel.HighPrecision);
                else if (material == 7)
                    AddWideFan(positions, indices, exhausts[engine].X, centerY, centerZ + length * faceZ,
                        radius, fan, dreamliner ? 18 : 22, level == AircraftMeshLevel.HighPrecision);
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

    private static void AddWideFan(List<float> positions, List<ushort> indices, float x, float y, float z,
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
