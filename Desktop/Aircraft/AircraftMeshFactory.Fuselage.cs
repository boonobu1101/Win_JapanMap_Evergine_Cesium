namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
    internal static partial class Detail
    {
        // Nose stations are measured in body diameters, so stretching a fuselage does
        // not also stretch the flight deck. The tail cone rises above the cabin axis.
        private static FuselageSection[] FuselageSections(AircraftShapeProfile profile,
            float width, float height, float centerY, float nose, float length)
        {
            float tail = nose - length;
            float round = profile.NoseRoundness;
            float droop = profile.CockpitWindows switch
            {
                CockpitWindowStyle.Dreamliner => .148f,
                CockpitWindowStyle.A350 => .120f,
                CockpitWindowStyle.BusinessJet => .135f,
                _ => .090f
            };
            float lift = profile.RearEngines ? .30f : .22f;
            FuselageSection Ring(float z, float y, float w, float h)
                => new(0, centerY + height * y, z, width * w, height * h);

            return
            [
                Ring(tail, lift, .064f, .08f),
                Ring(tail + length * .035f, lift * .89f, .31f, .35f),
                Ring(tail + length * .085f, lift * .56f, .66f, .68f),
                Ring(tail + length * .145f, lift * .17f, .925f, .922f),
                Ring(tail + length * .204f, 0, 1, 1),
                Ring(nose - width * 1.64f, 0, 1, 1),
                Ring(nose - width * 1.21f, 0, .984f, .986f),
                Ring(nose - width * .94f, -.012f, .94f, .94f),
                Ring(nose - width * .70f, -.030f, .832f + round * .05f, .858f),
                Ring(nose - width * .49f, -droop * .58f, .704f + round * .06f, .702f),
                Ring(nose - width * .31f, -droop * .86f, .546f + round * .074f, .526f),
                Ring(nose - width * .15f, -droop, .352f + round * .075f, .344f),
                Ring(nose - width * .055f, -droop, .186f + round * .06f, .198f),
                Ring(nose - width * .012f, -droop, .084f + round * .02f, .090f),
                Ring(nose, -droop, .022f, .022f)
            ];
        }

        private static void AppendCockpitWindows(List<float> positions, List<ushort> indices,
            CockpitWindowStyle style, FuselageSection[] sections, float diameter)
        {
            // Wrap the panes around the same elliptic sections as the shell.
            // Angles run from the crown toward each side of the flight deck.
            var (panes, start, sweep, depth, arc, gap) = style switch
            {
                CockpitWindowStyle.A350 => (3, .46f, .67f, .29f, 1.35f, .009f),
                CockpitWindowStyle.Dreamliner => (2, .43f, .65f, .245f, 1.22f, .033f),
                CockpitWindowStyle.Airbus => (3, .52f, .60f, .245f, 1.29f, .038f),
                CockpitWindowStyle.BusinessJet => (2, .59f, .64f, .31f, 1.34f, .032f),
                CockpitWindowStyle.Embraer => (2, .50f, .62f, .26f, 1.26f, .035f),
                _ => (3, .47f, .62f, .23f, 1.30f, .035f)
            };

            foreach (int side in new[] { -1, 1 })
            {
                for (int pane = 0; pane < panes; pane++)
                {
                    // A single chord between the front and rear edges cuts through the
                    // curved nose. Follow the shell in both directions across each pane.
                    const int across = 5, along = 3;
                    for (int i = 0; i <= across; i++)
                    {
                        float fraction = i / (float)across;
                        float angle = (pane + fraction) * arc / panes + gap * (.5f - fraction);
                        float t = angle / arc;
                        float offset = start + sweep * t * t;
                        for (int j = 0; j <= along; j++)
                        {
                            float u = j / (float)along;
                            int index = positions.Count / 3;
                            Vertex(offset + depth * u, angle * (1 - .13f * u));
                            if (i == 0 || j == 0) continue;

                            // The shorter diagonal follows the sweep of the windshield.
                            ushort d = checked((ushort)index);
                            ushort c = (ushort)(d - 1);
                            ushort b = (ushort)(d - along - 1);
                            ushort a = (ushort)(b - 1);
                            if (side > 0) indices.AddRange([a, c, b, b, c, d]);
                            else indices.AddRange([a, b, c, b, d, c]);
                        }
                    }
                }

                void Vertex(float distance, float angle)
                {
                    float z = sections[^1].Z - distance * diameter;
                    int j = sections.Length - 1;
                    while (j > 1 && sections[j - 1].Z > z) j--;
                    var a = sections[j - 1];
                    var b = sections[j];
                    float t = (z - a.Z) / (b.Z - a.Z);
                    // Leave a small radial clearance for the facets between stations.
                    const float glazingRadius = .512f;
                    float x = Lerp(a.Sx, b.Sx, t) * glazingRadius * MathF.Sin(angle);
                    float y = Lerp(a.Cy, b.Cy, t) + Lerp(a.Sy, b.Sy, t) * glazingRadius * MathF.Cos(angle);
                    positions.AddRange([side * x, y, z]);
                }
            }
        }
    }
}
