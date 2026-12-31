namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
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

        if (profile.Airliner != AirlinerFamily.None)
        {
            var (root, lead, trail, panel, tip, at, up) = AirlinerTail(profile.Airliner);
            float Station(float metres) => metres / profile.Length;
            float cap = height + bodyCenterY;
            float extension = profile.Airliner is AirlinerFamily.B737NG or AirlinerFamily.B737Max ? .51f : .28f;
            Loft(0, [
                (bodyCenterY + bodyHeight * .18f, Station(root * (1+extension)), Station(root*.17f), finWidth),
                (bodyCenterY + bodyHeight * .47f, Station(root * (1+extension)), Station(root*.17f), finWidth*.88f),
                (bodyCenterY + bodyHeight * .54f, Station(root * 1.11f), Station(root*.16f), finWidth*.80f),
                (bodyCenterY + bodyHeight * .65f, Station(root), Station(root*.15f), finWidth*.74f),
                (cap - height * .038f, Station(lead+.34f), Station(trail), finWidth*.32f),
                (cap - height * .011f, Station(lead+.09f), Station(trail+.01f), finWidth*.29f),
                (cap, Station(lead-.09f), Station(trail+.08f), finWidth*.25f)
            ]);
            mount = bodyCenterY + at * dimensionScale;
            rise = up * dimensionScale;
            for (int side = -1; side <= 1; side += 2)
                Loft(side, [
                    (0, Station(panel), Station(panel*.36f), bodyHeight*.133f),
                    (.18f, Station(panel*.86f), Station(panel*.30f), bodyHeight*.107f),
                    (.91f, Station(tip + panel*.078f), Station(.21f), bodyHeight*.043f),
                    (.986f, Station(tip+.07f), Station(0), bodyHeight*.023f),
                    (1, Station(tip-.09f), Station(.05f), bodyHeight*.016f)
                ]);
            return;
        }

        if (profile.Family != WidebodyFamily.None)
        {
            // The shorter and stretched airframes share these tail surfaces.
            // Chord endpoints below are metres forward of the tail cone.
            var (foot, finLead, finTrail, stabilizer, tip, at, up) = profile.Family switch
            {
                WidebodyFamily.B777 => (12.2f, 3.90f, 1.00f, 11.60f, 2.0f, 1.00f, 1.30f),
                WidebodyFamily.B787 => (11.9f, 4.25f, 1.10f, 10.50f, 1.9f, .76f, 1.05f),
                _ => (11.4f, 3.80f, .60f, 10.55f, 1.6f, 1.30f, 1.18f)
            };
            mount = bodyCenterY + at * dimensionScale;
            rise = up * dimensionScale;
            float Chord(float metres) => metres / profile.Length;
            Loft(0, [
                (bodyCenterY + bodyHeight * .16f, Chord(foot + 4), Chord(2.1f), finWidth),
                (bodyCenterY + bodyHeight * .49f, Chord(foot + 4), Chord(2.05f), finWidth * .94f),
                (bodyCenterY + bodyHeight * .53f, Chord(foot + 1.3f), Chord(2), finWidth * .91f),
                (bodyCenterY + bodyHeight * .64f, Chord(foot), Chord(1.95f), finWidth * .86f),
                (bodyCenterY + height * .96f, Chord(finLead + .42f), Chord(finTrail), finWidth * .32f),
                (bodyCenterY + height * .99f, Chord(finLead + .08f), Chord(finTrail + .03f), finWidth * .28f),
                (bodyCenterY + height, Chord(finLead - .15f), Chord(finTrail + .18f), finWidth * .24f)
            ]);
            for (int side = -1; side <= 1; side += 2)
            {
                Loft(side, [
                    (0, Chord(stabilizer), Chord(3.4f), dimensionScale * .84f),
                    (.18f, Chord(stabilizer - 1.44f), Chord(2.88f), dimensionScale * .74f),
                    (.90f, Chord(tip + .94f), Chord(.41f), dimensionScale * .23f),
                    (.98f, Chord(tip + .13f), Chord(.14f), dimensionScale * .15f),
                    (1, Chord(tip - .13f), Chord(.18f), dimensionScale * .10f)
                ]);
            }
            return;
        }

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
