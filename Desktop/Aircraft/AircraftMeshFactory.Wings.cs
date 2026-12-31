namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
    // Fraction along the exposed wing, measured from the root to the full semi-span.
    // Navigation lights sit at the start of the winglet, not at its upper extremity.
    private static float WingLightFraction(WingtipStyle style) => style switch
    {
        WingtipStyle.Curved => .94f,
        WingtipStyle.Blended or WingtipStyle.Split or WingtipStyle.Sharklet => .96f,
        WingtipStyle.SmallWinglet => .98f,
        _ => 1f
    };

    private static float WingRise(float spanFraction, float modelLength, WingtipStyle style)
    {
        var t = Math.Clamp(spanFraction, 0f, WingLightFraction(style));
        var flex = style switch
        {
            WingtipStyle.Curved => .034f,
            WingtipStyle.Raked => .030f,
            _ => .008f
        };
        return modelLength * t * (.029f + flex * t * t);
    }

    private static float WingRise(float spanFraction, AircraftShapeProfile profile, float modelLength)
    {
        if (profile.Family == WidebodyFamily.None)
            return WingRise(spanFraction, modelLength, profile.Wingtip);

        // Body stretches share one wing. Scale the dihedral and representative
        // in-flight flex with exposed semi-span, independently of body length.
        var t = Math.Clamp(spanFraction, 0f, WingLightFraction(profile.Wingtip));
        var span = (profile.Span * .5f - profile.Diameter * .38f) * modelLength / profile.Length;
        var slope = profile.Family switch
        {
            WidebodyFamily.B787 => .071f + .115f * t * t,
            WidebodyFamily.A350 => .081f + .063f * t * t,
            _ => .078f + .045f * t * t
        };
        return span * t * slope;
    }

    private static void AddDetailedWing(
        List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
        float side, float rootX, float halfSpan, float rootLeadZ, float rootTrailZ,
        float tipLeadZ, float tipTrailZ, float wingY, float wingThickness, float modelLength,
        WingtipStyle style, AircraftShapeProfile profile, AircraftMeshLevel level)
    {
        var primitive = BeginPrimitive(indices, primitives, 1);
        var span = halfSpan - rootX;
        var junction = WingLightFraction(style);
        var tipY = wingY + WingRise(junction, profile, modelLength);
        var tipChord = tipLeadZ - tipTrailZ;
        var tipCenter = (tipLeadZ + tipTrailZ) * .5f;
        var tipThickness = wingThickness * .38f;
        var scale = modelLength / profile.Length;
        bool wide = profile.Family != WidebodyFamily.None;
        bool fine = wide && level == AircraftMeshLevel.HighPrecision;
        int count = fine ? 12 : 8;
        List<int>? panels = fine ? new(12) : null;
        var previous = -1;

        if (wide)
        {
            WidePanels();
            Cap();
            primitive.IndexCount = indices.Count - primitive.StartIndex;
            if (panels != null) PanelJoints(panels);
            return;
        }

        // Start inside the fuselage, then narrow behind the engine pylon station.
        Section(rootX * .38f, wingY, rootLeadZ, rootTrailZ, wingThickness * 2.4f);
        Section(rootX, wingY, rootLeadZ, rootTrailZ, wingThickness * 2.4f);
        Station(.35f, .010f, .045f, 1.7f);
        Station(.68f, .009f, .020f, 1.05f);
        if (style is WingtipStyle.Raked or WingtipStyle.Curved)
        {
            // A raked tip sweeps aft progressively rather than ending in an upright plate.
            Station(.82f, .012f, .012f, .76f);
            Station(.90f, .009f, .007f, .56f);
            if (style == WingtipStyle.Raked)
                Station(.965f, .0045f, .003f, .44f);
        }
        else
        {
            Station(.86f, .003f, .008f, .67f);
        }
        Section(rootX + junction * span, tipY, tipLeadZ, tipTrailZ, tipThickness);

        // Rotate the airfoil thickness around the leading edge as it turns upward.
        // The horizontal budget for the bend is already included in the published span.
        switch (style)
        {
            case WingtipStyle.Curved:
                Tip(.36f, .008f, .003f, .90f, .72f);
                Tip(.68f, .021f, .010f, .70f, 1.05f);
                Tip(.89f, .038f, .020f, .44f, 1.29f);
                Tip(1, .051f, .031f, .15f, 1.43f);
                break;
            case WingtipStyle.Sharklet:
                Tip(.33f, .005f, .002f, .94f, .91f);
                Tip(.62f, .022f, .010f, .77f, 1.34f);
                Tip(1, .061f, .034f, .26f, 1.47f);
                break;
            case WingtipStyle.Blended:
                Tip(.43f, .004f, .001f, .98f, .75f);
                Tip(.76f, .015f, .006f, .86f, 1.30f);
                Tip(1, .058f, .025f, .32f, 1.51f);
                break;
            case WingtipStyle.SmallWinglet:
                Tip(.45f, .004f, .001f, .95f, 1.02f);
                Tip(1, .035f, .018f, .30f, 1.42f);
                break;
            case WingtipStyle.Split:
                Tip(.44f, .012f, .004f, .84f, 1.05f);
                Tip(1, .059f, .029f, .26f, 1.37f);
                Cap();
                Tip(-.04f, 0, .001f, .83f, -.75f);
                Tip(.54f, -.012f, .007f, .62f, -1.04f);
                Tip(.97f, -.030f, .018f, .19f, -1.25f);
                break;
            case WingtipStyle.Fence:
                Cap();
                Tip(0, -.018f, .011f, .34f, 1.57f);
                Tip(0, 0, 0, 1.30f, 1.57f);
                Tip(0, .023f, .012f, .26f, 1.57f);
                break;
        }
        Cap();
        primitive.IndexCount = indices.Count - primitive.StartIndex;

        void WidePanels()
        {
            // Approximate planforms from Boeing D6-58329, D6-58329-2, D6-58333
            // section 2.2 and Airbus A350 AC 2-2-0. Each panel gives metres
            // from centreline, leading/trailing Z, thickness and fairing scale.
            var rootThickness = (profile.Family == WidebodyFamily.B787 ? 1.63f : 1.86f) * scale;
            Section(rootX * .38f, wingY, rootLeadZ, rootTrailZ, rootThickness);
            Section(rootX, wingY, rootLeadZ, rootTrailZ, rootThickness);
            switch (profile.Family)
            {
                case WidebodyFamily.B777:
                    Panel(7.5f, 8.65f, -1.65f, 1.32f, 1.16f);
                    Panel(10f, 6.95f, -1.81f, 1.10f);
                    Panel(13.2f, 4.78f, -2.78f, .90f, 1f);
                    Panel(18.5f, 1.12f, -4.65f, .66f, .84f);
                    Panel(26f, -4.03f, -7.35f, .35f);
                    if (style == WingtipStyle.Raked)
                    {
                        // The LR/ER adds nearly two metres beyond the earlier tip.
                        Panel(30.38f, -6.99f, -9.12f, .21f);
                        Panel(31.37f, -7.74f, -9.86f, .16f);
                        Panel(32f, -8.76f, -10.28f, .11f);
                    }
                    tipThickness = (style == WingtipStyle.Raked ? .075f : .19f) * scale;
                    break;
                case WidebodyFamily.B787:
                    Panel(7.35f, 7.78f, -1.19f, 1.17f, 1.02f);
                    Panel(9.9f, 6f, -1.37f, .92f);
                    Panel(12.4f, 4.25f, -2.07f, .78f, .90f);
                    Panel(17.7f, .62f, -4.23f, .54f, .75f);
                    Panel(24f, -3.78f, -6.88f, .32f);
                    Panel(26f, -5.16f, -7.75f, .25f);
                    Panel(28f, -6.94f, -8.78f, .17f);
                    Panel(29.3f, -8.66f, -9.86f, .10f);
                    tipThickness = .052f * scale;
                    break;
                case WidebodyFamily.A350:
                    Panel(3.50f, 12.22f, -.93f, 1.73f);
                    Panel(7.80f, 8.79f, -1.05f, 1.31f, 1f);
                    Panel(10.5f, 6.78f, -1.34f, 1.06f);
                    Panel(12.65f, 5.28f, -1.98f, .91f, .88f);
                    Panel(17f, 2.22f, -3.69f, .69f, .77f);
                    Panel(23f, -1.98f, -6.10f, .45f);
                    Panel(28f, -5.48f, -8.22f, .28f);
                    tipThickness = .19f * scale;
                    break;
            }
            Section(rootX + junction * span, tipY, tipLeadZ, tipTrailZ, tipThickness);
            if (profile.Family == WidebodyFamily.A350)
            {
                // Blend the upturned tip into the swept wing beyond the lamp.
                Tip(.32f, .24f / profile.Length, .42f / profile.Length, .93f, .54f);
                Tip(.64f, .74f / profile.Length, 1.10f / profile.Length, .80f, .91f);
                Tip(.88f, 1.54f / profile.Length, 1.86f / profile.Length, .72f, 1.22f);
                Tip(1, 2.54f / profile.Length, 2.36f / profile.Length, .20f, 1.43f);
            }
        }

        void PanelJoints(List<int> rings)
        {
            // Follow the actual airfoil contours. Thin seams separate the metal
            // leading edge, spoiler line and individual trailing-edge panels.
            var seams = BeginPrimitive(indices, primitives, 7);
            for (int row = 2; row < rings.Count; row++)
            {
                int a = rings[row-1], b = rings[row];
                if (positions[b*3] * side > .95f * halfSpan) break;
                // Indices into the 12-point high-precision section below.
                Line(a+3, b+3, 1, false);
                Line(a+6, b+6, 1, false);
                Line(b+8, a+8, -1, false);
                if (row < 3) continue;
                Line(b+6, b+7, 1, true);
                Line(b+7, b+8, -1, true);
            }
            seams.IndexCount = indices.Count - seams.StartIndex;

            void Line(int a, int b, int face, bool chordwise)
            {
                int first = positions.Count / 3;
                Pair(a*3);
                Pair(b*3);
                Triangle(first, first+2, first+3);
                Triangle(first, first+3, first+1);

                void Pair(int p)
                {
                    for (int s = -1; s <= 1; s += 2)
                    {
                        float half = s * .015f * scale;
                        positions.Add(positions[p] + (chordwise ? side * half : 0));
                        positions.Add(positions[p+1] + face * .009f * scale);
                        positions.Add(positions[p+2] + (chordwise ? 0 : -half));
                    }
                }
            }
        }

        void Panel(float x, float lead, float trail, float thickness, float fairing = 0)
        {
            float t = (x * scale - rootX) / span;
            float y = wingY + WingRise(t, profile, modelLength);
            Section(x * scale, y, lead * scale, trail * scale, thickness * scale);
            if (fairing > 0 && level != AircraftMeshLevel.Simple)
                FlapFairing(x * scale, y, trail * scale, fairing * scale);
        }

        void FlapFairing(float x, float y, float trail, float size)
        {
            // Closed, tapered housings attached to the underside of the flap.
            // Reuse the wing material and draw batch, also for shadow geometry.
            int segments = fine ? 7 : 5;
            int nose = positions.Count / 3;
            Vertex(0, -.11f, 2.75f);
            for (int ring = 0; ring < 2; ring++)
            {
                float r = ring == 0 ? .27f : .19f;
                for (int i = 0; i < segments; i++)
                {
                    var (sin, cos) = MathF.SinCos(MathF.Tau * i / segments);
                    Vertex(r * cos, r * sin - .26f, ring == 0 ? 1.25f : .05f);
                }
            }
            int tail = positions.Count / 3;
            Vertex(0, -.19f, -.90f);
            for (int i = 0; i < segments; i++)
            {
                int a = nose + 1 + i, b = nose + 1 + (i + 1) % segments;
                Triangle(nose, a, b);
                Triangle(a, a + segments, b + segments);
                Triangle(a, b + segments, b);
                Triangle(tail, b + segments, a + segments);
            }

            void Vertex(float dx, float dy, float dz)
            {
                positions.Add(side * (x + size * dx));
                positions.Add(y + size * dy);
                positions.Add(trail + size * dz);
            }
        }

        void Station(float t, float lead, float trail, float thickness)
        {
            Section(rootX + t * span, wingY + WingRise(t, modelLength, style),
                Lerp(rootLeadZ, tipLeadZ, t) + lead * modelLength,
                Lerp(rootTrailZ, tipTrailZ, t) + trail * modelLength, wingThickness * thickness);
        }

        void Tip(float bend, float rise, float sweep, float chordRatio, float tilt)
        {
            var center = tipCenter - sweep * modelLength;
            var halfChord = tipChord * chordRatio * .5f;
            Section(halfSpan - span * (1 - junction) * (1 - bend), tipY + modelLength * rise,
                center + halfChord, center - halfChord, tipThickness * MathF.Sqrt(chordRatio), tilt);
        }

        void Section(float x, float y, float lead, float trail, float thickness, float tilt = 0)
        {
            var ring = positions.Count / 3;
            if (tilt == 0) panels?.Add(ring);
            var (sin, cos) = MathF.SinCos(tilt);
            if (wide && tilt > 0)
                x = MathF.Min(x, halfSpan - .39f * thickness * sin);
            // Rounded leading edge, cambered upper surface, shallow belly and sharp trailing edge.
            Point(0, 0);
            if (fine) Point(.012f, .20f);
            Point(.045f, .35f);
            if (fine) Point(.14f, .53f);
            Point(.27f, .61f);
            if (fine) Point(.44f, .56f);
            Point(.66f, .33f);
            Point(1, -.02f);
            Point(.65f, -.19f);
            Point(.27f, -.39f);
            if (fine) Point(.14f, -.37f);
            Point(.045f, -.29f);
            if (previous < 0)
            {
                for (var i = 1; i < count - 1; i++)
                    Triangle(ring, ring + i, ring + i + 1);
            }
            else
            {
                for (var i = 0; i < count; i++)
                {
                    var next = (i + 1) % count;
                    Triangle(previous + i, ring + i, ring + next);
                    Triangle(previous + i, ring + next, previous + next);
                }
            }
            previous = ring;

            void Point(float chordFraction, float elevation)
            {
                var offset = elevation * thickness;
                positions.Add(side * (x - offset * sin));
                positions.Add(y + offset * cos);
                positions.Add(Lerp(lead, trail, chordFraction));
            }
        }

        void Cap()
        {
            for (var i = 1; i < count - 1; i++)
                Triangle(previous, previous + i + 1, previous + i);
            previous = -1;
        }

        void Triangle(int a, int b, int c)
        {
            indices.Add(checked((ushort)a));
            indices.Add(checked((ushort)(side > 0 ? b : c)));
            indices.Add(checked((ushort)(side > 0 ? c : b)));
        }
    }
}
