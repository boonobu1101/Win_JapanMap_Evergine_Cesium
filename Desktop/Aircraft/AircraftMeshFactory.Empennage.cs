namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
    internal static partial class Detail
    {
        private static void AddEmpennage(
            List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
            AircraftShapeProfile profile, float dimensionScale, float bodyCenterY,
            float bodyHeight, float modelLength, float rearTip, float wingThickness)
        {
            // Stations run from root to tip. Chord endpoints are distances forward
            // of the tail cone as fractions of body length, with +Z toward the nose.
            var halfSpan = profile.TailSpan * dimensionScale * 0.5f;
            var height = profile.FinHeight * dimensionScale;
            var finWidth = bodyHeight * 0.15f;
            var dorsalLead = profile.CockpitWindows == CockpitWindowStyle.Boeing ? 0.28f : 0.245f;
            var topLead = profile.TTail ? 0.095f : 0.082f;

            // Both halves meet on the centreline inside the fuselage or the fin.
            // The Global's high stabilizer has slight anhedral, conventional tails rise.
            var mount = bodyCenterY + (profile.TTail ? height * 0.956f : bodyHeight * 0.14f);
            var rise = halfSpan * (profile.TTail ? -0.035f : 0.105f);

            // The first sections blend the dorsal fillet into the swept vertical fin.
            Loft(0, [
                (bodyCenterY + bodyHeight * 0.11f, dorsalLead, 0.032f, finWidth),
                (bodyCenterY + bodyHeight * 0.49f, dorsalLead, 0.031f, finWidth * 0.84f),
                (bodyCenterY + bodyHeight * 0.56f, 0.206f, 0.030f, finWidth * 0.80f),
                (bodyCenterY + bodyHeight * 0.68f, 0.184f, 0.029f, finWidth * 0.76f),
                (bodyCenterY + height * 0.97f, topLead + 0.006f, 0.018f, finWidth * 0.36f),
                (bodyCenterY + height, topLead, 0.022f, finWidth * 0.30f)
            ]);

            var rootLead = profile.TTail ? 0.126f : 0.166f;
            var rootTrail = profile.TTail ? 0.023f : 0.047f;
            var tipLead = profile.TTail ? 0.046f : 0.062f;
            var thickness = wingThickness * 0.96f;
            for (int side = -1; side <= 1; side += 2)
            {
                Loft(side, [
                    (0, rootLead, rootTrail, thickness),
                    (0.22f, rootLead - 0.021f, rootTrail - 0.009f, thickness * 0.90f),
                    (0.94f, tipLead + 0.010f, 0.009f, thickness * 0.40f),
                    (1, tipLead, 0.012f, thickness * 0.30f)
                ]);
            }

            // A symmetric airfoil with a rounded leading edge and sharp trailing edge.
            // Keep one material-6 primitive per stabilizer for airport status colours.
            void Loft(int side, ReadOnlySpan<(float Station, float Lead, float Trail, float Thickness)> sections)
            {
                ReadOnlySpan<(float Chord, float Offset)> contour =
                [
                    (0, 0), (0.055f, 0.30f), (0.30f, 0.50f), (0.73f, 0.24f),
                    (1, 0), (0.73f, -0.24f), (0.30f, -0.50f), (0.055f, -0.30f)
                ];
                var primitive = BeginPrimitive(indices, primitives, side == 0 ? 2 : 6);
                int first = positions.Count / 3;
                foreach (var section in sections)
                {
                    foreach (var point in contour)
                    {
                        var offset = section.Thickness * point.Offset;
                        // Reverse the thickness axis on the right to keep winding outward.
                        positions.Add(side == 0 ? offset : side * halfSpan * section.Station);
                        positions.Add(side == 0 ? section.Station : mount + rise * section.Station - side * offset);
                        positions.Add(rearTip + modelLength * Lerp(section.Lead, section.Trail, point.Chord));
                    }
                }

                int n = contour.Length;
                int last = first + (sections.Length - 1) * n;
                for (int row = first; row < last; row += n)
                {
                    for (int i = 0; i < n; i++)
                    {
                        int a = row + i;
                        int b = row + (i + 1) % n;
                        Triangle(a, b, b + n);
                        Triangle(a, b + n, a + n);
                    }
                }
                for (int i = 1; i < n - 1; i++)
                {
                    Triangle(first, first + i + 1, first + i);
                    Triangle(last, last + i, last + i + 1);
                }
                primitive.IndexCount = indices.Count - primitive.StartIndex;
            }

            void Triangle(int a, int b, int c)
            {
                indices.Add(checked((ushort)a));
                indices.Add(checked((ushort)b));
                indices.Add(checked((ushort)c));
            }
        }
    }
}
