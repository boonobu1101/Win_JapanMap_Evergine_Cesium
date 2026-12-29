namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
    internal static partial class Detail
    {
        private static void AddUnderwingEngines(
            List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
            AircraftShapeProfile profile, float dimensionScale, float wingY, AircraftMeshLevel level)
        {
            var root = profile.Diameter * 0.38f;
            var spanFraction = (profile.EngineLateral - root) / (profile.Span / 2 - root);
            var wingHeight = wingY + WingRise(spanFraction, profile.Length * dimensionScale, profile.Wingtip);
            var radius = profile.EngineRadius * dimensionScale;
            var length = profile.EngineLength * dimensionScale;
            var centerZ = profile.EngineLongitudinal * dimensionScale;
            var centerY = wingHeight - 1.42f * radius;

            // Sweep the pylon up into the wing. Both ends penetrate the adjoining solid,
            // including where the nacelle sits ahead of the leading edge on the 787.
            var leadingEdge = Lerp(profile.WingRootLead, profile.WingTipLead, spanFraction) * dimensionScale;
            for (var side = -1; side <= 1; side += 2)
            {
                AddVerticalQuadPrism(positions, indices, primitives,
                    side * profile.EngineLateral * dimensionScale, 0.37f * radius,
                    centerY + radius * 0.70f, centerZ + length * 0.32f,
                    wingHeight, leadingEdge - length * 0.05f,
                    wingHeight, leadingEdge - length * 0.63f,
                    centerY + radius * 0.70f, centerZ - length * 0.28f, 1);
            }

            AddNacellePair(positions, indices, primitives, profile, dimensionScale, centerY, level);
        }

        private static void AddRearEngines(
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

            AddNacellePair(positions, indices, primitives, profile, dimensionScale, centerY, level);
        }

        private static void AddNacellePair(
            List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
            AircraftShapeProfile profile, float dimensionScale, float centerY, AircraftMeshLevel level)
        {
            var segments = level switch
            {
                AircraftMeshLevel.Simple => 10,
                AircraftMeshLevel.HighPrecision => 24,
                _ => 16
            };
            var radius = profile.EngineRadius * dimensionScale;
            var length = profile.EngineLength * dimensionScale;
            var centerZ = profile.EngineLongitudinal * dimensionScale;
            var centerX = profile.EngineLateral * dimensionScale;
            var scalloped = profile.CockpitWindows == CockpitWindowStyle.Dreamliner ||
                            profile.Wingtip == WingtipStyle.Split;
            var flattened = profile.Wingtip == WingtipStyle.Blended;

            // Revolve a single closed section. Z goes from exhaust towards the nose,
            // then folds back around the lip into the recessed fan and spinner.
            // The material applies to the strip joining the preceding station.
            ReadOnlySpan<(float Z, float Radius, int Material)> stations =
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
            for (var side = -1; side <= 1; side += 2)
            {
                var x = side * centerX;
                positions.AddRange([x, centerY, centerZ + length * stations[0].Z]);
                for (var ring = 1; ring < stations.Length - 1; ring++)
                {
                    var station = stations[ring];
                    for (var i = 0; i < segments; i++)
                    {
                        var (sin, cos) = MathF.SinCos(MathF.Tau * i / segments);
                        var z = station.Z;
                        if (scalloped && ring == 3 && i % 2 == 0)
                        {
                            z -= 0.06f;
                        }

                        var y = station.Radius * sin;
                        if (flattened && y < -0.57f)
                        {
                            y = -0.57f + (y + 0.57f) * 0.58f;
                        }

                        positions.AddRange([x + radius * station.Radius * cos, centerY + radius * y, centerZ + length * z]);
                    }
                }
                positions.AddRange([x, centerY, centerZ + length * stations[^1].Z]);
            }

            // Batch both engines by material. The final dark primitive also hosts the windows.
            foreach (var material in (ReadOnlySpan<int>)[3, 1, 5])
            {
                var primitive = BeginPrimitive(indices, primitives, material);
                for (var engine = 0; engine < 2; engine++)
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
                                indices.AddRange([
                                    (ushort)(rear + i), (ushort)(rear + next), (ushort)(front + next),
                                    (ushort)(rear + i), (ushort)(front + next), (ushort)(front + i)]);
                            }
                        }
                    }
                }
                primitive.IndexCount = indices.Count - primitive.StartIndex;
            }
        }
    }
}
