namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
    // Loft the nose from its own datum and the tail from the other end. Only
    // the cylindrical cabin stretches. Approximate stations from ACAP side
    // and plan views, in metres above/below the centre of the cabin section.
    private static FuselageSection[] WidebodySections(AircraftShapeProfile profile, float nose, float tail,
        float center, float scale)
    {
        FuselageSection Ring(float z, float radius, float crown, float keel) =>
            new(0, center + (crown + keel) * .5f * scale, z, 2 * radius * scale, (crown - keel) * scale);
        FuselageSection Aft(float d, float radius, float crown, float keel) =>
            Ring(tail + d * scale, radius, crown, keel);
        FuselageSection Fore(float d, float radius, float crown, float keel) =>
            Ring(nose - d * scale, radius, crown, keel);
        FuselageSection Cabin(float z) =>
            Ring(z, profile.Diameter / 2, profile.BodyHeight / 2, -profile.BodyHeight / 2);

        return profile.Family switch
        {
            // 777: deep, narrow blade at the tail and a distinct break at the windshield.
            WidebodyFamily.B777 => [
                Aft(0,.08f,2.06f,.63f), Aft(1.5f,.27f,2.13f,.49f), Aft(3,.62f,2.24f,.16f),
                Aft(5,1.18f,2.42f,-.35f), Aft(8,1.91f,2.71f,-1.05f), Aft(12,2.57f,3,-1.98f),
                Aft(15,2.90f,3.09f,-2.56f), Cabin(tail + 19*scale), Cabin(nose - 10*scale),
                Fore(8.4f,3.06f,3.02f,-3.07f), Fore(6.8f,2.91f,2.87f,-3.01f),
                Fore(5.4f,2.63f,2.57f,-2.84f), Fore(4,2.25f,2.17f,-2.53f),
                Fore(3,1.93f,1.84f,-2.27f), Fore(2.12f,1.60f,1.46f,-1.99f),
                Fore(1.55f,1.33f,1.05f,-1.82f), Fore(1.05f,1.10f,.49f,-1.62f),
                Fore(.65f,.87f,.29f,-1.41f), Fore(.32f,.62f,.10f,-1.20f),
                Fore(.12f,.37f,-.14f,-.96f), Fore(.03f,.18f,-.36f,-.74f), Fore(0,.04f,-.51f,-.59f)
            ],
            // Dreamliner: low radome and a long continuous crown.
            WidebodyFamily.B787 => [
                Aft(0,.19f,1.27f,.88f), Aft(.8f,.33f,1.43f,.67f), Aft(2,.59f,1.63f,.33f),
                Aft(4,1.06f,1.81f,-.29f), Aft(7,1.68f,2.13f,-1.11f), Aft(10,2.19f,2.53f,-1.83f),
                Aft(13.5f,2.64f,2.85f,-2.50f), Aft(16,2.83f,2.96f,-2.88f),
                Cabin(tail + 18*scale), Cabin(nose - 10*scale),
                Fore(8.2f,2.84f,2.84f,-2.95f), Fore(6.4f,2.67f,2.60f,-2.85f),
                Fore(5,2.43f,2.31f,-2.75f), Fore(3.9f,2.15f,1.99f,-2.68f),
                Fore(3.1f,1.91f,1.66f,-2.57f), Fore(2.42f,1.69f,1.19f,-2.44f),
                Fore(1.73f,1.43f,.61f,-2.28f), Fore(1.05f,1.09f,.03f,-2.06f),
                Fore(.55f,.80f,-.44f,-1.82f), Fore(.22f,.52f,-.78f,-1.58f),
                Fore(.06f,.28f,-.97f,-1.37f), Fore(0,.04f,-1.13f,-1.21f)
            ],
            // A350: fuller lower lobe, longer droop and an upswept tail cone.
            _ => [
                Aft(0,.16f,2.08f,1.77f), Aft(1,.33f,2.11f,1.49f), Aft(3,.70f,2.13f,.88f),
                Aft(5,1.13f,2.24f,.16f), Aft(8,1.80f,2.44f,-.60f), Aft(11,2.34f,2.77f,-1.38f),
                Aft(14,2.78f,3,-2.18f), Aft(17,2.94f,3.04f,-2.85f),
                Cabin(tail + 19*scale), Cabin(nose - 10*scale),
                Fore(8.4f,2.93f,2.98f,-3.02f), Fore(6.8f,2.76f,2.81f,-3),
                Fore(5.4f,2.46f,2.54f,-2.95f), Fore(4.2f,2.13f,2.11f,-2.87f),
                Fore(3.3f,1.82f,1.73f,-2.77f), Fore(2.84f,1.69f,1.45f,-2.69f),
                Fore(1.98f,1.41f,.54f,-2.54f), Fore(1.20f,1.08f,-.06f,-2.32f),
                Fore(.62f,.77f,-.60f,-2.08f), Fore(.25f,.49f,-.98f,-1.86f),
                Fore(.07f,.26f,-1.21f,-1.63f), Fore(0,.04f,-1.38f,-1.46f)
            ]
        };
    }

    // The volume enclosing the wing box and gear wells is visible under the
    // fuselage, especially during an overhead pass. Both ends are embedded.
    private static void AddWingBodyFairing(List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
        AircraftShapeProfile profile, float scale, AircraftMeshLevel level)
    {
        float width = profile.Diameter * scale;
        float height = profile.BodyHeight * scale;
        FuselageSection Ring(float z, float w, float y, float h) =>
            new(0, y * height, z * scale, width * w, height * h);
        float lead = profile.WingRootLead;
        float trail = profile.WingRootTrail;
        AddSectionedEllipticPrism(positions, indices, primitives, [
            Ring(trail-8, .48f,.20f,.28f), Ring(trail-5, .84f,.19f,.44f),
            Ring(trail-2, 1.05f,.18f,.50f), Ring(trail+1, 1.17f,.18f,.52f),
            Ring(lead-4, 1.13f,.19f,.51f), Ring(lead, .98f,.20f,.48f),
            Ring(lead+2, .77f,.21f,.39f), Ring(lead+4,.44f,.20f,.27f)
        ], 0, level == AircraftMeshLevel.HighPrecision ? 20 : 12);
    }

    // Metres from the nose to the centreline of each door. See Boeing ACAP
    // section 2.7 and Airbus AC A350 2-7-0. B77L uses JapanMap's 777F label.
    private static (float Forward, float Aft, float[] Entries) WidebodyDoors(AircraftShapeProfile profile) =>
        profile.Family switch
        {
            WidebodyFamily.B777 when profile.CabinWindowCount == 0 => (11.80f, 41.70f, [6.74f]),
            WidebodyFamily.B777 when profile.Length < 70 => (11.80f, 41.69f, [6.74f, 17.07f, 36.32f, 49.53f]),
            WidebodyFamily.B777 => (11.80f, 51.83f, [6.74f, 17.07f, 32.92f, 46.46f, 59.67f]),
            WidebodyFamily.B787 when profile.Length < 60 => (11f, 37.21f, [6.30f, 15.32f, 32.39f, 43.56f]),
            WidebodyFamily.B787 when profile.Length < 65 => (11f, 43.31f, [6.30f, 18.36f, 35.43f, 49.66f]),
            WidebodyFamily.B787 => (11f, 46.36f, [6.30f, 21.41f, 38.48f, 55.14f]),
            WidebodyFamily.A350 when profile.Length < 70 => (11.68f, 47.30f, [6.82f, 18.86f, 37.93f, 52.55f]),
            _ => (11.68f, 54.28f, [6.82f, 23.30f, 42.38f, 59.53f])
        };

    // Cabin lights consume one constant index stride per pane. Project each
    // rounded outline onto the local shell; no buried side walls are needed.
    private static (int Start, int End, int Stride) AddWidebodyGlazing(
        List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
        AircraftShapeProfile profile, FuselageSection[] body, float center, float scale, AircraftMeshLevel level)
    {
        float nose = body[^1].Z;
        bool fine = level == AircraftMeshLevel.HighPrecision;
        bool dreamliner = profile.Family == WidebodyFamily.B787;
        bool singleAisle = profile.Airliner != AirlinerFamily.None && profile.Diameter < 5f;
        float halfWidth = singleAisle ? .126f : dreamliner ? .145f : .135f;
        float halfHeight = singleAisle ? .172f : dreamliner ? .235f : .190f;
        float sill = profile.IsCivil ? profile.BodyHeight * .122f : dreamliner ? .74f : .70f;
        var (forward, aft, doors) = profile.Entries is { } exits
            ? (exits[0] + (singleAisle ? 2.5f : 4.3f), exits[^1] - (singleAisle ? 2.7f : 4.5f), exits)
            : WidebodyDoors(profile);
        bool Hatch(int j) => profile.IsCivil && j > 0 && j < doors.Length - 1 &&
            (doors[j] - doors[j-1] < 1.15f || doors[j+1] - doors[j] < 1.15f
             || (doors.Length == 3 && singleAisle));
        int count = level == AircraftMeshLevel.Simple ? profile.CabinWindowCount / 2 : profile.CabinWindowCount;
        int points = fine ? 12 : 8;
        int start = indices.Count;
        if (count > 1)
        {
            var glass = BeginPrimitive(indices, primitives, 5);
            for (int i = 0; i < count; i++)
            {
                float d = Lerp(doors[0] + 1.10f, doors[^1] - 1.10f, (float)i / (count-1));
                bool gap = false;
                for (int j = 1; j < doors.Length - 1; j++)
                    if (Math.Abs(d - doors[j]) < (Hatch(j) ? .47f : .78f)) gap = true;
                if (!gap) Pane(d);
            }
            void Pane(float d)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    int first = positions.Count / 3;
                    for (int k = 0; k < points; k++)
                    {
                        var (sin, cos) = MathF.SinCos((k + .5f) * MathF.Tau / points);
                        SidePoint(side, d + halfWidth * cos, sill + halfHeight * (.67f * sin + .33f * MathF.Sign(sin)));
                    }
                    for (int k = 2; k < points; k++) Tri(side, first, first + k - 1, first + k);
                }
            }
            if (fine)
                for (int j = 1; j < doors.Length - 1; j++)
                    if (Hatch(j)) Pane(doors[j]);
            glass.IndexCount = indices.Count - start;
        }
        int end = indices.Count;
        if (fine)
        {
            var frames = BeginPrimitive(indices, primitives, 7);
            for (int j = 0; j < doors.Length; j++)
            {
                var (y, width, height) = Hatch(j) ? (sill - .19f, .65f, 1.04f)
                    : singleAisle ? (.26f, .86f, 1.82f) : (.49f, 1.05f, 1.97f);
                Frame(-1, doors[j], y, width, height);
                Frame(1, doors[j], y, width, height);
            }
            float cargoY = singleAisle ? -profile.BodyHeight * .25f : -1.38f;
            Frame(1, forward, cargoY, singleAisle ? 1.46f : 2.70f, singleAisle ? .94f : 1.70f);
            Frame(1, aft, cargoY, singleAisle ? 1.46f : 2.70f, singleAisle ? .94f : 1.70f);
            if (count == 0) Frame(-1, 41.20f, .97f, 3.72f, 3.05f);
            frames.IndexCount = indices.Count - frames.StartIndex;
        }
        AppendWideCockpit(positions, indices, primitives, profile, body, scale);
        return end == start ? default : (start, end, (points-2)*3);

        void Frame(int side, float d, float y, float width, float height)
        {
            const float radius = .155f, inner = .122f;
            int first = positions.Count / 3;
            int rows = height > 2 ? 10 : 6;
            for (int k = 0; k < 12; k++)
            {
                var (sin, cos) = MathF.SinCos((k / 3 + (k % 3) * .5f) * MathF.PI / 2);
                float dx = (k < 3 || k >= 9 ? 1 : -1) * (width * .5f - radius);
                float dy = (k < 6 ? 1 : -1) * (height * .5f - radius);
                SidePoint(side, d + dx + radius*cos, y + dy + radius*sin);
                SidePoint(side, d + dx + inner*cos, y + dy + inner*sin);
                // A straight chord between corners would vanish inside the hull.
                if (k is 5 or 11)
                {
                    for (int n = 1; n < rows; n++)
                    {
                        float h = y + dy * (1 - 2f*n/rows);
                        SidePoint(side, d + dx + radius*cos, h);
                        SidePoint(side, d + dx + inner*cos, h);
                    }
                }
            }
            int pairs = (positions.Count / 3 - first) / 2;
            for (int k = 0; k < pairs; k++)
            {
                int a = first + k * 2, b = first + (k + 1) % pairs * 2;
                Tri(side, a, b, b+1);
                Tri(side, a, b+1, a+1);
            }
        }

        void Tri(int side, int a, int b, int c)
        {
            indices.Add(checked((ushort)a));
            indices.Add(checked((ushort)(side > 0 ? b : c)));
            indices.Add(checked((ushort)(side > 0 ? c : b)));
        }

        void SidePoint(int side, float fromNose, float above)
        {
            float y = center + above * scale;
            float z = nose - fromNose * scale;
            var ring = ShellAt(body, z);
            float dy = (y - ring.Cy) * 2 / ring.Sy;
            float x = ring.Sx * .5f * MathF.Sqrt(Math.Max(0, 1-dy*dy));
            positions.Add(side * (x + .014f * scale));
            positions.Add(y);
            positions.Add(z);
        }
    }

    private static FuselageSection ShellAt(FuselageSection[] body, float z)
    {
        int i = 1;
        while (i < body.Length - 1 && body[i].Z < z) i++;
        var a = body[i-1];
        var b = body[i];
        float t = (z - a.Z) / (b.Z - a.Z);
        return new(0, Lerp(a.Cy,b.Cy,t), z, Lerp(a.Sx,b.Sx,t), Lerp(a.Sy,b.Sy,t));
    }

    private static void AppendWideCockpit(List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
        AircraftShapeProfile profile, FuselageSection[] body, float scale)
    {
        // Distances of the centre post and outer edges from the nose, then
        // wrap angle measured from the crown. The A350 has a continuous mask.
        var family = profile.Family;
        var (lower, upper, aft, arc) = family switch
        {
            _ when profile.Airliner is AirlinerFamily.B737Classic or AirlinerFamily.B737NG or AirlinerFamily.B737Max
                => (1.43f, 2.04f, 3.39f, 1.31f),
            _ when profile.Airliner is AirlinerFamily.B757 or AirlinerFamily.B767 => (1.35f, 2.10f, 3.65f, 1.25f),
            _ when profile.Airliner == AirlinerFamily.A320 => (1.76f, 2.38f, 3.77f, 1.30f),
            _ when profile.Airliner == AirlinerFamily.EJet => (1.55f, 2.16f, 3.52f, 1.36f),
            WidebodyFamily.B777 => (1.06f,1.57f,3.61f,1.22f),
            WidebodyFamily.B787 => (1.52f,2.36f,3.95f,1.18f),
            _ => (1.94f,2.88f,4.62f,1.20f)
        };
        bool mask = family == WidebodyFamily.A350;
        int panes = family == WidebodyFamily.B787 || profile.Airliner == AirlinerFamily.EJet ? 2 : 3;
        if (mask) Band(5, 1, .023f);
        Band(mask ? 7 : 5, panes, mask ? .048f : .026f);

        void Band(int material, int count, float clearance)
        {
            bool border = count == 1;
            var primitive = BeginPrimitive(indices, primitives, material);
            int across = border ? 16 : 12 / count;
            const int rows = 3;
            for (int side = -1; side <= 1; side += 2)
            for (int pane = 0; pane < count; pane++)
            for (int i = 0; i <= across; i++)
            {
                float t = (pane + (float)i / across) / count;
                if (!border) t += (.5f - (float)i / across) * .031f;
                float sweep = t*t;
                for (int j = 0; j <= rows; j++)
                {
                    float u = (float)j / rows;
                    if (mask && !border) u = .13f + .74f*u;
                    float corner = (j == 0 || j == rows) && i == across && pane == count-1 ? .045f : 0;
                    float angle = (t - corner) * arc * (1-.19f*u);
                    float back = aft + .16f*u - (mask && !border ? .12f : 0);
                    float distance = Lerp(Lerp(lower,upper,u), back, sweep);
                    var ring = ShellAt(body, body[^1].Z - distance * scale);
                    int d = positions.Count / 3;
                    var (sin,cos) = MathF.SinCos(angle);
                    positions.Add(side * (ring.Sx * .5f + clearance*scale) * sin);
                    positions.Add(ring.Cy + (ring.Sy * .5f + clearance*scale) * cos);
                    positions.Add(ring.Z);
                    if (i == 0 || j == 0) continue;
                    int a = d-rows-2, b = a+1, c = d-1;
                    if (side > 0) AddQuadIndices(indices, a,c,d,b);
                    else AddQuadIndices(indices, a,b,d,c);
                }
            }
            primitive.IndexCount = indices.Count - primitive.StartIndex;
        }
    }
}
