namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
    internal static partial class Detail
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

        private static void AddDetailedWing(
            List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
            float side, float rootX, float halfSpan, float rootLeadZ, float rootTrailZ,
            float tipLeadZ, float tipTrailZ, float wingY, float wingThickness, float modelLength,
            WingtipStyle style)
        {
            var primitive = BeginPrimitive(indices, primitives, 1);
            var span = halfSpan - rootX;
            var junction = WingLightFraction(style);
            var tipY = wingY + WingRise(junction, modelLength, style);
            var tipChord = tipLeadZ - tipTrailZ;
            var tipCenter = (tipLeadZ + tipTrailZ) * .5f;
            var tipThickness = wingThickness * .38f;
            const int count = 8;
            var previous = -1;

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
                var (sin, cos) = MathF.SinCos(tilt);
                // Rounded leading edge, cambered upper surface, shallow belly and sharp trailing edge.
                Point(0, 0);
                Point(.045f, .35f);
                Point(.27f, .61f);
                Point(.66f, .33f);
                Point(1, -.02f);
                Point(.65f, -.19f);
                Point(.27f, -.39f);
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
}
