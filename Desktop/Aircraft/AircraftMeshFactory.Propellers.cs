using System.Numerics;
using CommonGeoRenderer;

namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
    // Representative variants. Overall dimensions from the manufacturers' three-views
    // (Skyhawk 172S, Caravan 208, DA40 NG, Do228 NXT, King Air, 1900D, Q300/Q400,
    // ATR -600) and the FAA Aircraft Characteristics Database. Local stations are
    // approximations in metres aft of the nose, including the spinner on singles.
    private static AircraftShapeProfile PropellerProfile(string code)
    {
        return code switch
        {
            //            Length   span  width   wing LE/chord   tip LE/chord  tail span/height  nacelle front/X/radius/length   panes
            "C172" => Shape(8.28f, 11.00f, 1.14f, 2.12f, 1.63f, 2.37f, 1.06f, 3.45f, 2.71f, 0, 0, .48f, 1.62f, 2),
            "C208" => Shape(11.46f, 15.88f, 1.70f, 3.54f, 1.95f, 3.96f, 1.05f, 4.76f, 4.52f, 0, 0, .59f, 2.86f, 5),
            "DA40" => Shape(8.06f, 11.63f, 1.23f, 2.24f, 1.30f, 2.48f, .63f, 3.20f, 1.97f, 0, 0, .42f, 1.56f, 0),
            "D228" => Shape(16.56f, 16.97f, 1.60f, 6.07f, 2.33f, 6.28f, 1.02f, 6.28f, 4.86f, 4.17f, 2.94f, .48f, 4.63f, 9),
            "BE20" => Shape(13.36f, 16.61f, 1.67f, 4.59f, 2.34f, 5.30f, .79f, 5.50f, 4.52f, 3.10f, 2.62f, .47f, 3.91f, 5),
            "B350" => Shape(14.22f, 17.65f, 1.67f, 4.99f, 2.34f, 5.74f, .79f, 5.50f, 4.36f, 3.48f, 2.62f, .47f, 3.91f, 7),
            "B190" => Shape(17.62f, 17.64f, 1.65f, 6.32f, 2.53f, 7.03f, .82f, 5.68f, 4.72f, 4.54f, 2.78f, .54f, 4.24f, 9),
            "DH8C" => Shape(25.68f, 27.43f, 2.69f, 9.80f, 2.69f, 10.65f, 1.13f, 8.70f, 7.49f, 7.04f, 3.98f, .58f, 8.04f, 18),
            "DH8D" => Shape(32.83f, 28.42f, 2.69f, 13.32f, 2.90f, 14.31f, 1.14f, 9.27f, 8.34f, 10.42f, 4.40f, .65f, 8.91f, 27),
            "AT46" => Shape(22.67f, 24.57f, 2.57f, 8.06f, 2.90f, 9.00f, 1.11f, 7.76f, 7.59f, 5.91f, 4.05f, .58f, 5.34f, 13),
            "AT76" => Shape(27.166f, 27.05f, 2.57f, 10.15f, 2.90f, 11.14f, 1.10f, 7.76f, 7.65f, 8.03f, 4.05f, .58f, 5.34f, 19),
            _ => throw new ArgumentOutOfRangeException(nameof(code))
        };

        AircraftShapeProfile Shape(float length, float span, float diameter, float lead, float chord,
            float tip, float tipChord, float tail, float height, float engine, float lateral, float radius,
            float engineLength, int panes)
        {
            float z = .522f * length;
            float fin = height + PropellerGear(code).GroundY - .52f * PropellerHeight(code);
            return new(length, span, diameter, z-lead, z-lead-chord, z-tip, z-tip-tipChord,
                tail, fin, z-engine, lateral, radius, engineLength,
                code is "B350" or "B190" or "DA40" ? WingtipStyle.SmallWinglet : WingtipStyle.Classic,
                TTail: code is not ("C172" or "C208" or "D228"), CabinWindowCount: panes, PropellerCode: code);
        }
    }

    private static bool FixedPropellerGear(string code) => code is "C172" or "C208" or "DA40";

    private static GearFootprint PropellerGear(string code) => code switch
    {
        // Main axle tracks are centre-to-centre, not the outer wheel spans.
        "C172" => new(2.56f, .42f, .36f, 0, NoseOffset: 1.19f, Wheelbase: 1.65f, GroundY: -.56f, MountY: .30f, SingleWheels: true),
        "C208" => new(3.56f, .70f, .57f, 0, NoseOffset: 1.57f, Wheelbase: 3.54f, GroundY: -.96f, MountY: .35f, SingleWheels: true),
        "DA40" => new(2.97f, .36f, .31f, 0, NoseOffset: 1.11f, Wheelbase: 1.77f, GroundY: -.42f, MountY: .33f, SingleWheels: true),
        "D228" => new(3.51f, .68f, .50f, 0, NoseOffset: 2.26f, Wheelbase: 5.81f, GroundY: -.97f, MountY: .24f, SingleWheels: true),
        "BE20" => new(5.24f, .56f, .43f, .43f, NoseOffset: 1.24f, Wheelbase: 4.57f, GroundY: -.79f, MountY: .44f, SingleNoseWheel: true),
        "B350" => new(5.24f, .58f, .45f, .45f, NoseOffset: 1.24f, Wheelbase: 4.97f, GroundY: -.79f, MountY: .44f, SingleNoseWheel: true),
        "B190" => new(5.56f, .63f, .50f, .47f, NoseOffset: .60f, Wheelbase: 7.25f, GroundY: -.89f, MountY: .49f),
        "DH8C" => new(7.96f, .84f, .54f, .56f, NoseOffset: 1.90f, Wheelbase: 10.21f, GroundY: -.80f, MountY: 2.20f),
        "DH8D" => new(8.80f, .91f, .56f, .60f, NoseOffset: 1.85f, Wheelbase: 13.99f, GroundY: -.80f, MountY: 2.20f),
        "AT46" => new(4.10f, .84f, .54f, .55f, NoseOffset: 1.80f, Wheelbase: 8.78f, GroundY: -.72f, MountY: .23f),
        "AT76" => new(4.10f, .87f, .56f, .57f, NoseOffset: 1.80f, Wheelbase: 10.77f, GroundY: -.72f, MountY: .23f),
        _ => throw new ArgumentOutOfRangeException(nameof(code))
    };

    private static float PropellerBodyHeight(AircraftShapeProfile profile) => PropellerHeight(profile.PropellerCode!);

    private static float PropellerHeight(string code) => code switch
    {
        "C172" => 1.37f, "C208" => 1.86f, "DA40" => 1.30f, "D228" => 1.87f,
        "BE20" or "B350" => 1.79f, "B190" => 2.11f, "DH8C" or "DH8D" => 2.67f,
        _ => 2.74f
    };

    private static float PropellerWingHeight(AircraftShapeProfile profile) => profile.PropellerCode switch
    {
        "DA40" => .31f, "BE20" or "B350" => .38f, "B190" => .43f,
        "DH8C" or "DH8D" => 2.59f, "AT46" or "AT76" => 2.86f,
        _ => .95f * profile.BodyHeight
    };

    private static float PropellerTipRise(string code) => code switch
    {
        "C172" => .13f, "C208" => .17f, "DA40" => .38f, "D228" => .26f,
        "BE20" or "B350" or "B190" => .81f, "DH8C" or "DH8D" => .54f,
        _ => .22f
    };

    private static Vector3 PropellerWingLamp(AircraftShapeProfile profile, float length)
    {
        float pad = profile.Wingtip == WingtipStyle.SmallWinglet ? .14f : .05f;
        return new Vector3(profile.Span * .5f - pad,
            profile.WingHeight + PropellerTipRise(profile.PropellerCode!),
            Lerp(profile.WingTipLead, profile.WingTipTrail, .28f)) * (length / profile.Length);
    }

    private static (float Knee, float Bend, float Lead) PropellerWingPlan(AircraftShapeProfile profile)
    {
        bool beech = profile.PropellerCode is "BE20" or "B350" or "B190";
        float knee = profile.PropellerCode is "C208" or "C172" ? .48f : beech ? .31f : .38f;
        return (knee, beech ? .12f : .33f, Lerp(profile.WingRootLead, profile.WingTipLead, beech ? .12f : .08f));
    }

    private static Vector3 PropellerLandingLamp(AircraftShapeProfile profile)
    {
        // Interpolate on the same outboard wing panel as the leading edge.
        float t = profile.EngineLateral > 0 ? .43f : .62f;
        var (knee, bend, mid) = PropellerWingPlan(profile);
        float u = (t-knee) / (.88f-knee);
        return new Vector3(profile.Span * .5f * t,
            profile.WingHeight + PropellerTipRise(profile.PropellerCode!) * Lerp(bend, .79f, u),
            Lerp(mid, profile.WingTipLead, .77f*u) + .03f) / profile.Length;
    }

    private static (int Start, int End, int Stride) BuildPropellerModel(
        List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
        AircraftShapeProfile profile, AircraftMeshLevel level, out AircraftPropeller[] propellers)
    {
        // Use metres throughout construction. Scale just once, into the same units
        // as every other mesh. No jet exhausts or fan discs on propeller aircraft.
        int first = positions.Count;
        float scale = (level == AircraftMeshLevel.HighPrecision ? 8.95f : 8.20f) / profile.Length;
        propellers = new AircraftPropeller[profile.EngineLateral > 0 ? 2 : 1];
        var model = new PropellerMesh(positions, indices, primitives, profile, level, propellers, scale);
        var windows = model.Build();
        for (int i = first; i < positions.Count; i++) positions[i] *= scale;
        return windows;
    }

    private sealed class PropellerMesh(List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
        AircraftShapeProfile profile, AircraftMeshLevel level, AircraftPropeller[] propellers, float scale)
    {
        private string Code => profile.PropellerCode!;
        private bool Dash => Code is "DH8C" or "DH8D";
        private bool Atr => Code is "AT46" or "AT76";
        private bool Beech => Code is "BE20" or "B350" or "B190";
        private bool Fine => level == AircraftMeshLevel.HighPrecision;
        private float Nose => .522f * profile.Length;
        private float Tail => Nose - profile.Length;
        private float Height => profile.BodyHeight;
        private float Axis => .52f * Height;
        private float Squareness => Code switch { "D228" => .43f, "C208" => .29f, "C172" => .17f, _ => 0 };

        public (int Start, int End, int Stride) Build()
        {
            var body = Hull();
            AddSectionedEllipticPrism(positions, indices, primitives, body, 0,
                Fine ? 32 : level == AircraftMeshLevel.Simple ? 12 : 20, Squareness);
            TailSurfaces();
            for (int side = -1; side <= 1; side += 2)
            {
                Wing(side);
                if (profile.EngineLateral > 0) Powerplant(side);
                if (Atr || Code == "D228") GearSponson(side);
                if (Code is "C172" or "C208") Strut(side);
                var lamp = PropellerWingLamp(profile, profile.Length);
                float size = Math.Min(.09f, profile.Span * .004f);
                AddBox(positions, indices, primitives, side * lamp.X, lamp.Y, lamp.Z, size, size, size, 4);
            }
            if (profile.EngineLateral == 0) Powerplant(0);
            return Windows(body);
        }

        // Station, fraction of full width, keel and crown heights relative to
        // the cabin section. The port and starboard windows use this same hull.
        private FuselageSection[] Hull()
        {
            FuselageSection At(float d, float w, float low, float high) =>
                new(0, (low+high)*.5f*Height, Nose-d, w*profile.Diameter, (high-low)*Height);
            FuselageSection Aft(float d, float w, float low, float high) =>
                At(profile.Length-d, w, low, high);
            FuselageSection Cabin(float d) => At(d, 1, .02f, 1.02f);

            if (Code == "C172") return [
                Aft(.48f, .08f, .46f, .58f), Aft(1.21f, .18f, .42f, .64f),
                At(4.40f, .63f, .25f, .70f), At(3.72f, .89f, .11f, .95f),
                Cabin(3.35f), Cabin(2.35f), At(1.95f, .95f, .04f, .86f),
                At(1.57f, .89f, .06f, .64f), At(1.11f, .87f, .10f, .64f),
                At(.58f, .82f, .17f, .63f), At(.39f, .66f, .25f, .60f), At(.32f, .35f, .35f, .56f)
            ];
            if (Code == "C208") return [
                Aft(.34f, .09f, .65f, .75f), Aft(1.95f, .32f, .46f, .84f),
                At(7.52f, .80f, .17f, .93f), Cabin(6.72f), Cabin(3.45f),
                At(2.92f, .94f, .06f, .88f), At(2.45f, .86f, .09f, .65f),
                At(1.27f, .66f, .14f, .63f), At(.72f, .46f, .19f, .61f), At(.48f, .29f, .23f, .56f)
            ];
            if (Code == "DA40") return [
                Aft(.35f, .09f, .32f, .43f), Aft(1.64f, .20f, .27f, .49f),
                At(4.46f, .47f, .16f, .58f), At(3.94f, .72f, .10f, .75f),
                At(3.52f, .94f, .04f, .91f), Cabin(2.91f), Cabin(2.47f),
                At(2.13f, .96f, .04f, .97f), At(1.55f, .85f, .11f, .70f),
                At(.78f, .73f, .21f, .66f), At(.49f, .54f, .31f, .65f), At(.36f, .34f, .38f, .60f)
            ];
            if (Code == "D228") return [
                Aft(.36f, .06f, .62f, .76f), Aft(2.02f, .28f, .49f, .83f),
                Aft(4.45f, .83f, .19f, .98f), Cabin(11.23f), Cabin(3.98f),
                At(3.04f, .93f, .06f, .94f), At(1.95f, .75f, .09f, .64f),
                At(1.25f, .59f, .11f, .53f), At(.32f, .29f, .17f, .38f), At(0, .06f, .24f, .30f)
            ];

            if (Beech)
            {
                float stretch = Code == "B190" ? .40f : 0;
                return [
                    Aft(.84f, .08f, .51f, .62f), Aft(2.24f, .27f, .34f, .75f),
                    Aft(3.90f, .70f, .17f, .93f), Cabin(profile.Length-5.35f),
                    Cabin(3.18f+stretch), At(2.76f+stretch, .98f, .04f, .98f),
                    At(2.28f+stretch, .92f, .05f, .87f), At(1.77f+stretch, .77f, .08f, .66f),
                    At(.96f, .61f, .13f, .58f), At(.42f, .47f, .17f, .52f),
                    At(.12f, .29f, .24f, .44f), At(0, .04f, .31f, .36f)
                ];
            }

            // The Dash 8 tailplane projects well beyond the fuselage cone.
            float end = Code == "DH8D" ? 1.79f : Dash ? 1.38f : 0;
            return [
                Aft(end, .06f, .64f, .72f), Aft(end+1.35f, .27f, .47f, .82f),
                Aft(end+3.85f, .65f, .22f, .94f), Aft(end+5.72f, .92f, .06f, 1.01f),
                Cabin(profile.Length-end-7.02f), Cabin(4.80f), At(3.81f, .98f, .03f, 1.01f),
                At(3.02f, .92f, .055f, .975f), At(2.40f, .84f, .075f, .87f),
                At(1.80f, .72f, .10f, .68f), At(1.15f, .59f, .12f, .57f),
                At(.58f, .45f, .14f, .48f), At(.19f, .30f, .18f, .38f),
                At(.05f, .15f, .205f, .316f), At(0, .04f, .24f, .27f)
            ];
        }

        private void GearSponson(int side)
        {
            var gear = PropellerGear(Code);
            float z = Nose - gear.NoseOffset - gear.Wheelbase;
            float x = side * (.50f * profile.Diameter);
            float k = Atr ? 1 : .82f;
            FuselageSection Ring(float d, float w, float y, float h) =>
                new(x, k*y, z+k*d, k*w, k*h);
            AddSectionedEllipticPrism(positions, indices, primitives, [
                Ring(-2.33f, .08f, .34f, .11f), Ring(-1.00f, .80f, .26f, .66f),
                Ring(-.44f, 1.18f, .25f, .78f), Ring(.48f, 1.16f, .25f, .78f),
                Ring(1.04f, .89f, .28f, .71f), Ring(2.44f, .18f, .34f, .12f)
            ], 1, Fine ? 16 : 10);
        }

        private void Wing(int side)
        {
            bool winglet = profile.Wingtip == WingtipStyle.SmallWinglet;
            float span = .5f * profile.Span;
            float y = profile.WingHeight, rise = PropellerTipRise(Code);
            float lead = profile.WingRootLead, trail = profile.WingRootTrail;
            float tip = profile.WingTipLead, back = profile.WingTipTrail;
            float gauge = (lead - trail) * .147f;
            var (knee, bend, mid) = PropellerWingPlan(profile);
            float finish = Lerp(trail, back, .12f);
            float stop = winglet ? span - .14f : span;
            var wing = BeginPrimitive(indices, primitives, 1);
            var prev = -1;
            Section(side, ref prev, 0, y, lead, trail, gauge);
            Section(side, ref prev, span*knee, y+rise*bend, mid, finish, gauge*.84f);
            Section(side, ref prev, span*.88f, y+rise*.79f, Lerp(mid, tip, .77f),
                Lerp(finish, back, .74f), gauge*.48f);
            Section(side, ref prev, stop-.07f, y+rise, tip, back, gauge*.34f);
            Section(side, ref prev, stop, y+rise, tip-.055f, back+.02f, gauge*.23f);
            if (winglet)
            {
                float h = Code == "DA40" ? .36f : .78f;
                Section(side, ref prev, stop+.09f, y+rise+h*.21f, tip-.12f, back-.04f, .06f);
                Section(side, ref prev, span, y+rise+h, tip-.74f*h, back-.22f*h, .026f);
            }
            Cap(prev);
            End(wing);

            // Two streamlined flap-track fairings below the commuter wing.
            if (!Fine || !(Atr || Dash || Code == "D228")) return;
            foreach (float t in (ReadOnlySpan<float>)[.52f, .71f])
            {
                float x = side * t * span;
                float z = Lerp(finish, back, (t-knee)/(1-knee));
                float h = y + rise*t - .09f;
                AddSectionedEllipticPrism(positions, indices, primitives,
                    [new(x,h,z-.40f,.02f,.02f), new(x,h,z,.14f,.24f),
                     new(x,h,z+.36f,.19f,.28f), new(x,h,z+1.03f,.025f,.02f)], 1, 8);
            }
        }

        private void Strut(int side)
        {
            float x = profile.Diameter*.34f, outboard = profile.Span*.235f;
            float z = Lerp(profile.WingRootLead, profile.WingRootTrail, .26f);
            var strip = BeginPrimitive(indices, primitives, 1);
            int prev = -1;
            Section(side, ref prev, x, Height*.21f, z-.35f, z-.51f, .09f);
            Section(side, ref prev, outboard, profile.WingHeight+.035f, z+.09f, z-.08f, .07f);
            Cap(prev);
            End(strip);
        }

        private void TailSurfaces()
        {
            // All chord endpoints here are metres forward from the aft extremity.
            var (foot, post, topLead, topTrail, chord, sweep) = Code switch
            {
                "C172" => (1.90f, .53f, .59f, 0f, 1.07f, .30f),
                "C208" => (3.38f, .42f, 1.21f, 0f, 1.64f, .34f),
                "DA40" => (1.77f, .40f, 1.06f, .41f, .91f, .22f),
                "D228" => (3.97f, .44f, 1.40f, 0f, 2.01f, .40f),
                "B190" => (4.60f, 1.49f, 1.94f, .38f, 1.79f, .68f),
                "BE20" or "B350" => (3.44f, 1.06f, 1.60f, .50f, 1.55f, .56f),
                "DH8D" => (5.23f, 2.61f, 3.02f, .58f, 3.76f, .54f),
                "DH8C" => (4.96f, 2.06f, 2.65f, .52f, 3.26f, .54f),
                _ => (4.81f, .89f, 2.41f, .21f, 2.63f, .56f)
            };
            float high = Axis + profile.FinHeight;
            float mount = profile.TTail ? high - chord*.063f : Height * (Code == "C172" ? .57f : .72f);
            float thickness = profile.Diameter * .15f;
            int prev = -1;
            var fin = BeginPrimitive(indices, primitives, 2);
            Section(0, ref prev, 0, Axis, Tail+foot*1.42f, Tail+post, thickness);
            Section(0, ref prev, 0, .81f*Height, Tail+foot*1.31f, Tail+post, thickness*.95f);
            Section(0, ref prev, 0, .93f*Height, Tail+foot, Tail+post, thickness*.87f);
            Section(0, ref prev, 0, high-.04f, Tail+topLead+.05f, Tail+topTrail, thickness*.46f);
            Section(0, ref prev, 0, high, Tail+topLead, Tail+topTrail+.03f, thickness*.25f);
            Cap(prev);
            End(fin);

            var stabilizer = BeginPrimitive(indices, primitives, 6);
            float span = profile.TailSpan * .5f;
            float shift = profile.TTail ? 0 : chord*.29f;
            for (int side = -1; side <= 1; side += 2)
            {
                prev = -1;
                Section(side, ref prev, 0, mount, Tail+shift+chord, Tail+shift, chord*.12f);
                Section(side, ref prev, span*.92f, mount, Tail+shift+chord*(1-sweep*.91f),
                    Tail+shift+chord*.03f, chord*.058f);
                Section(side, ref prev, span, mount, Tail+shift+chord*(1-sweep),
                    Tail+shift+chord*.05f, chord*.031f);
                Cap(prev);
                if (Code == "B190")
                {
                    // The 1900D carries low horizontal stabilizing strakes in
                    // addition to the T-tail.
                    prev = -1;
                    Section(side, ref prev, .20f, Axis-.21f, Tail+4.1f, Tail+2.76f, .11f);
                    Section(side, ref prev, 1.94f, Axis-.23f, Tail+3.2f, Tail+2.80f, .06f);
                    Cap(prev);
                }
            }
            End(stabilizer);
        }

        // Common airfoil for wings, tail surfaces and the Cessna lift struts.
        // A zero side turns the thickness axis sideways for the vertical fin.
        private void Section(int side, ref int previous, float x, float y, float lead, float trail, float thickness)
        {
            int ring = positions.Count/3;
            ReadOnlySpan<(float Chord, float Depth)> contour =
            [
                (0,0), (.056f,.32f), (.31f,.50f), (.69f,.25f),
                (1,0), (.69f,-.24f), (.31f,-.45f), (.056f,-.28f)
            ];
            for (int i=0; i<contour.Length; i++)
            {
                // Reverse winding when mirroring the cambered airfoil.
                var p = contour[side > 0 && i > 0 ? contour.Length-i : i];
                float delta = p.Depth*thickness;
                positions.Add(side == 0 ? x + delta : side*x);
                positions.Add(side == 0 ? y : y + delta);
                positions.Add(Lerp(lead, trail, p.Chord));
            }
            if (previous < 0)
                for (int i=1; i<7; i++) Triangle(ring, ring+i+1, ring+i);
            else
                for (int i=0; i<8; i++)
                {
                    int j=(i+1)%8;
                    AddQuadIndices(indices, previous+i, previous+j, ring+j, ring+i);
                }
            previous = ring;
        }

        private void Cap(int ring)
        {
            for (int i=1; i<7; i++) Triangle(ring, ring+i, ring+i+1);
        }

        private void Triangle(int a, int b, int c)
        {
            indices.Add(checked((ushort)a));
            indices.Add(checked((ushort)b));
            indices.Add(checked((ushort)c));
        }

        private void End(MeshPrimitive p) => p.IndexCount = indices.Count - p.StartIndex;

        private void Powerplant(int side)
        {
            // Propeller radius, blade count and shaft height above the mesh datum.
            // Both sides of a twin use the same blade count and shaft height.
            var (radius, blades, axis) = Code switch
            {
                "C172" => (.965f, 2, .69f),
                "C208" => (1.345f, 3, .81f),
                "DA40" => (.95f, 3, .74f),
                "D228" => (1.25f, 5, 1.46f),
                "BE20" or "B350" => (1.19f, 4, .74f),
                "B190" => (1.40f, 4, .86f),
                "DH8C" => (1.981f, 4, 2.01f),
                "DH8D" => (2.055f, 6, 2.29f),
                _ => (1.965f, 6, 2.12f)
            };
            float x = side*profile.EngineLateral;
            float nose = profile.EngineLongitudinal;
            float hub = radius * .142f;
            float shaft = nose - hub*1.78f;

            if (side != 0)
            {
                float r = profile.EngineRadius, length = profile.EngineLength;
                float mount = profile.WingHeight + PropellerTipRise(Code)*.21f;
                FuselageSection Ring(float t, float w, float y, float h) =>
                    new(x, y, nose-length*t, w*r, h*r);
                // Raised trailing fairing on the Dash 8 covers the retracted
                // main gear. The King Air exhaust cowling merges with the low wing.
                AddSectionedEllipticPrism(positions, indices, primitives, [
                    Ring(1, .12f, mount, .15f), Ring(.89f, .85f, mount, .84f),
                    Ring(.69f, 1.60f, (mount+axis)*.5f, 1.72f),
                    Ring(.49f, 1.86f, (mount+axis)*.5f, 2.08f),
                    Ring(.33f, 1.90f, axis, 1.99f), Ring(.20f, 1.62f, axis-.04f, 1.84f),
                    Ring(hub*2.5f/length, 1.08f, axis-.11f, 1.38f)
                ], 3, Fine ? 22 : 14);
                // Lower intake lip distinct from the aft-facing exhaust.
                float face = nose - hub*2.5f;
                AddEllipticPrism(positions, indices, primitives, x, axis-r*.52f,
                    face-.03f, face+.02f, r*.71f, r*.38f, 5, 12);
            }
            else
            {
                // A pair of dark cooling ducts on the front of the cowling.
                for (int s=-1; s<=1; s+=2)
                    AddEllipticPrism(positions, indices, primitives, s*profile.Diameter*.17f, axis-.055f,
                        nose-profile.EngineRadius*1.38f, nose-profile.EngineRadius*.80f,
                        profile.EngineRadius*.46f, profile.EngineRadius*.19f, 5, 10);
            }
            AddSectionedEllipticPrism(positions, indices, primitives, [
                new(x, axis, nose-hub*3.30f, hub*1.49f, hub*1.49f),
                new(x, axis, nose-hub*1.94f, hub*1.95f, hub*1.95f),
                new(x, axis, nose-hub*1.42f, hub*2, hub*2),
                new(x, axis, nose-hub*.74f, hub*1.61f, hub*1.61f),
                new(x, axis, nose-hub*.22f, hub*.92f, hub*.92f),
                new(x, axis, nose, hub*.16f, hub*.16f)
            ], 1, Fine ? 20 : 12);

            int bladeStart = indices.Count;
            var rotor = BeginPrimitive(indices, primitives, 5);
            int first = positions.Count/3;
            float width = blades >= 5 ? .086f : .062f;
            for (int i=0; i<blades; i++)
            {
                var (sin,cos) = MathF.SinCos(MathF.Tau*i/blades + .34f + side*.11f);
                Station(.10f, .46f, -.016f, .040f);
                if (Fine) Station(.38f, .96f, -.012f, .028f);
                Station(.69f, 1, .014f, .019f);
                Station(.926f, .80f, .06f, .009f);
                Station(.990f, .59f, .072f, .005f);
                Station(.999f, .18f, .076f, .004f);

                void Station(float distance, float size, float bend, float twist)
                {
                    Edge(size, -twist);
                    Edge(0, .009f);
                    Edge(-size, twist);
                    Edge(0, -.013f);

                    void Edge(float amount, float depth)
                    {
                        float offset = bend + amount*width;
                        positions.Add(x + radius*(distance*cos - offset*sin));
                        positions.Add(axis + radius*(distance*sin + offset*cos));
                        positions.Add(shaft + radius*depth);
                    }
                }
            }
            // Blade tips use the existing silver palette slot.
            int stride = (positions.Count/3-first)/blades;
            for (int pass=0; pass<2; pass++)
            {
                if (pass == 1) rotor = BeginPrimitive(indices, primitives, 1);
                for (int i=0; i<blades; i++)
                {
                    int root = first + i*stride, split = root + stride-12;
                    int from = pass == 0 ? root : split;
                    int to = pass == 0 ? split : root + stride-4;
                    for (int a=from; a<to; a+=4)
                    for (int j=0; j<4; j++)
                    {
                        int k=(j+1)%4;
                        AddQuadIndices(indices, a+j, a+k, a+4+k, a+4+j);
                    }
                    if (pass == 1) AddQuadIndices(indices, to, to+1, to+2, to+3);
                }
                End(rotor);
            }
            propellers[side > 0 ? 1 : 0] = new(bladeStart, indices.Count,
                new Vector2(x, axis) * scale, radius * scale, blades);
        }

        private (int Start, int End, int Stride) Windows(FuselageSection[] body)
        {
            var glass = BeginPrimitive(indices, primitives, 5);
            // Distances to the lower and upper windshield sills and last
            // cockpit post. The DA40 has an uninterrupted two-part canopy.
            var (lower, upper, aft, panes) = Code switch
            {
                "C172" => (1.55f, 2.13f, 2.84f, 2),
                "C208" => (2.44f, 3.20f, 3.80f, 2),
                "DA40" => (1.55f, 2.46f, 3.88f, 1),
                "D228" => (1.90f, 2.81f, 3.83f, 3),
                "BE20" or "B350" => (1.78f, 2.47f, 3.32f, 2),
                "B190" => (2.16f, 2.87f, 3.77f, 2),
                _ => (1.78f, 2.44f, 3.72f, 3)
            };
            for (int side=-1; side<=1; side+=2)
            {
                if (Code == "DA40")
                {
                    Canopy(side, lower, upper-.04f, .38f);
                    Canopy(side, upper+.045f, aft, .24f);
                    continue;
                }
                for (int pane=0; pane<panes; pane++)
                {
                    int columns = Fine ? 6 : 4;
                    int rows = Code is "C208" or "D228" ? (Fine ? 8 : 6) : (Fine ? 4 : 3);
                    for (int i=0; i<=columns; i++)
                    for (int j=0; j<=rows; j++)
                    {
                        float u=(pane+.021f+.958f*i/columns)/panes;
                        float v=(float)j/rows;
                        float d=Lerp(Lerp(lower, upper, v), aft-.05f*v, u*u);
                        float angle=u*Lerp(1.40f, 1.00f, v);
                        SurfacePoint(side, d, angle);
                        Connect(side, i, j, rows);
                    }
                }
            }

            // Passenger glazing alone receives the packed cabin light IDs.
            int start = indices.Count;
            int n = profile.CabinWindowCount;
            var (front, rear, width, height) = Code switch
            {
                "C172" => (3.26f, 3.88f, .235f, .29f),
                "C208" => (4.23f, 6.89f, .245f, .25f),
                "D228" => (4.65f, 11.11f, .217f, .23f),
                "BE20" or "B350" => (3.75f, profile.Length-5.54f, .165f, .205f),
                "B190" => (4.69f, 10.70f, .16f, .175f),
                "DH8D" => (6.09f, 20.88f, .158f, .160f),
                "DH8C" => (5.73f, 15.89f, .158f, .160f),
                "AT46" => (6.10f, 14.15f, .155f, .162f),
                _ => (6.10f, 18.69f, .155f, .162f)
            };
            int points = Fine ? 12 : 8;
            for (int i=0; i<n; i++)
            {
                float d = Lerp(front, rear, (float)i/(n-1));
                for (int side=-1; side<=1; side+=2)
                {
                    int first = positions.Count/3;
                    float angle = Code == "C172" && i == 1 ? .94f : 1.31f;
                    SurfacePoint(side, d, angle);
                    for (int k=0; k<points; k++)
                    {
                        var (sin,cos)=MathF.SinCos((k+.5f)*MathF.Tau/points);
                        // The Beech portholes are oval. Other cabins use a rounded rectangle.
                        if (!Beech)
                        {
                            cos = MathF.CopySign(MathF.Sqrt(Math.Abs(cos)), cos);
                            sin = MathF.CopySign(MathF.Sqrt(Math.Abs(sin)), sin);
                        }
                        SurfacePoint(side, d+width*cos, angle-height*sin);
                        int a = first+1+k, b = first+1+(k+1)%points;
                        Triangle(first, side > 0 ? a : b, side > 0 ? b : a);
                    }
                }
            }
            End(glass);
            int endGlass = indices.Count;

            // The ATR's forward hold and the Dash 8's aft hold are on the
            // port side. Keep door outlines out of the lit cabin pane range.
            if (Fine && (Dash || Atr || Code is "C208" or "D228"))
            {
                var frames = BeginPrimitive(indices, primitives, 7);
                if (Code == "C208")
                {
                    Frame(-1, 5.89f, 1.33f, 1.38f);
                    Frame(1, 6.89f, .74f, 1.30f);
                }
                else if (Code == "D228")
                {
                    Frame(-1, 11.99f, .82f, 1.50f);
                    Frame(1, 11.10f, .75f, 1.46f);
                    Frame(1, 4.65f, .74f, 1.48f);
                }
                else if (Dash)
                {
                    Frame(-1, 4.95f, .76f, 1.65f);
                    Frame(1, 4.95f, .61f, 1.37f);
                    float door = Code == "DH8D" ? 21.88f : 16.98f;
                    Frame(-1, door, .61f, 1.65f);
                    Frame(1, door, .61f, 1.37f);
                    Frame(-1, door+1.56f, 1.30f, 1.50f);
                }
                else
                {
                    Frame(-1, 4.85f, 1.27f, 1.53f);
                    Frame(1, 4.85f, .66f, 1.43f);
                    Frame(-1, rear+1.04f, .80f, 1.75f);
                    Frame(1, rear+1.04f, .70f, 1.50f);
                }
                End(frames);
            }
            return n == 0 ? default : (start, endGlass, 3*points);

            void Frame(int side, float d, float w, float h)
            {
                // Project both long edges onto the curved hull. A single
                // top-to-bottom segment would pass through the cabin.
                int first = positions.Count/3;
                for (int edge=1; edge>=-1; edge-=2)
                for (int j=-4; j<=4; j++)
                {
                    bool corner = Math.Abs(j) == 4;
                    float halfWidth = .5f*w - (corner ? .065f : 0);
                    float row = edge*j*.25f;
                    SurfacePoint(side, d+edge*halfWidth, 1.49f-row*MathF.Asin(h/Height));
                    SurfacePoint(side, d+edge*(halfWidth-.027f), 1.49f-row*MathF.Asin((h-.054f)/Height));
                }
                int count = positions.Count/3-first;
                for (int j=0; j<count; j+=2)
                {
                    int a = first+j, b = first+(j+2)%count;
                    if (side > 0) AddQuadIndices(indices, a, b, b+1, a+1);
                    else AddQuadIndices(indices, a, a+1, b+1, b);
                }
            }

            void SurfacePoint(int side, float d, float angle)
            {
                var ring = ShellAt(body, Nose-d);
                var (sin,cos) = MathF.SinCos(angle);
                float offset = profile.Diameter * (d < aft ? .014f : .008f);
                positions.Add(side*(ring.Sx*.5f+offset)*CabinCurve(sin, Squareness));
                positions.Add(ring.Cy+(ring.Sy*.5f+offset)*CabinCurve(cos, Squareness));
                positions.Add(ring.Z);
            }

            void Canopy(int side, float fore, float back, float sweep)
            {
                const int count = 8;
                for (int i=0; i<=count; i++)
                for (int j=0; j<=count; j++)
                {
                    float t=(float)i/count;
                    float d=Lerp(fore+sweep*t*t, back, (float)j/count);
                    SurfacePoint(side, d, t*1.56f);
                    Connect(side, i, j, count);
                }
            }

            void Connect(int side, int i, int j, int rows)
            {
                if (i == 0 || j == 0) return;
                int end = positions.Count/3-1, a = end-rows-2;
                if (side > 0) AddQuadIndices(indices, a, end-1, end, a+1);
                else AddQuadIndices(indices, a, a+1, end, end-1);
            }
        }
    }
}
