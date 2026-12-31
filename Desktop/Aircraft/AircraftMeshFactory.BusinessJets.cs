using System.Numerics;

namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
    // Representative variants. Overall dimensions and wheel layouts from FAA ACD
    // (October 2024), corrected where manufacturer three-views differ. The cabin,
    // mount and wing stations are visual approximations, all in metres from nose.
    private readonly record struct JetPlan(
        float Length, float Span, float Height, float Diameter, float Depth, float TailSpan,
        float RootLead, float RootTrail, float TipLead, float TipTrail,
        float EngineAt, float Lateral, float EngineY, float Radius, float Cowl,
        float TipRise, int PortWindows, float First, float Last, float DeckStart, float ConeEnd);

    private static JetPlan JetDimensions(string code) => code switch
    {
        // HondaJet Elite II, over-wing nacelles after the wing's maximum thickness.
        // General arrangement: M. Fujino, Development of the HondaJet, ICAS 2004, fig. 2.
        "HDJT" => new(12.99f,12.12f,4.54f,1.72f,1.79f,4.37f, 5.44f,7.50f,6.20f,7.06f,
            7.96f,1.56f,1.39f,.39f,2.80f, .96f,3,4.81f,6.32f,1.75f,11.48f),

        // Cessna Specification & Description, fig. I (CJ4, Latitude, Mustang).
        "C510" => new(12.37f,13.16f,4.09f,1.59f,1.59f,5.26f, 5.20f,7.51f,6.41f,7.19f,
            7.99f,1.21f,1.12f,.41f,2.32f, 0,3,4.55f,5.98f,1.98f,10.86f),
        "C25A" => new(14.54f,15.19f,4.27f,1.61f,1.64f,5.92f, 6.26f,9.13f,7.76f,8.66f,
            9.62f,1.31f,1.13f,.42f,2.46f, 0,6,4.00f,6.69f,1.91f,12.56f),
        "C25C" => new(16.26f,15.49f,4.69f,1.63f,1.68f,6.73f, 6.40f,9.81f,8.42f,9.54f,
            10.55f,1.34f,1.19f,.44f,2.73f, 0,5,5.10f,7.55f,1.94f,13.92f),
        "C560" => new(14.91f,16.49f,4.57f,1.65f,1.69f,6.04f, 6.57f,9.14f,7.79f,8.78f,
            10.02f,1.34f,1.14f,.45f,2.75f, 0,7,4.05f,7.51f,1.82f,13.31f),
        "C68A" => new(18.99f,22.05f,6.37f,2.19f,2.25f,8.41f, 7.56f,11.70f,10.81f,12.20f,
            12.88f,1.76f,1.42f,.57f,3.36f, .45f,5,5.77f,8.66f,1.94f,17.82f),

        // Pilatus PC-24 factsheet, p. 3. The large cargo door is on the port side.
        "PC24" => new(16.80f,17.00f,5.30f,1.86f,1.84f,6.80f, 6.45f,9.25f,8.57f,9.58f,
            12.06f,1.48f,1.40f,.49f,2.74f, 0,6,5.43f,8.95f,1.86f,14.99f),

        // Bombardier Challenger 650, Global 6000 and Global 7500.
        "CL60" => new(20.85f,19.60f,6.30f,2.69f,2.54f,7.74f, 8.47f,12.74f,12.41f,13.77f,
            14.59f,2.10f,1.57f,.68f,3.49f,1.05f,7,6.13f,10.96f,1.97f,18.42f),
        "GLEX" => new(30.30f,28.70f,7.80f,2.69f,2.70f,10.40f, 12.02f,19.38f,19.96f,21.57f,
            22.09f,2.50f,1.74f,.87f,4.14f,1.39f,12,6.82f,17.12f,2.58f,27.65f),
        "GL7T" => new(33.71f,31.79f,8.20f,2.71f,2.76f,11.14f, 13.30f,21.31f,22.14f,23.91f,
            24.48f,2.54f,1.85f,.93f,4.46f,1.74f,14,7.03f,19.33f,2.62f,30.33f),

        // G-IV, G650ER and the winglet-equipped Falcon 2000 series.
        "GLF4" => new(26.91f,23.71f,7.44f,2.50f,2.50f,9.12f, 10.58f,16.88f,16.59f,18.07f,
            19.36f,2.19f,1.59f,.78f,4.02f,1.28f,6,6.28f,13.88f,2.17f,23.66f),
        "GLF6" => new(30.40f,30.35f,7.82f,2.76f,2.74f,10.89f, 11.63f,18.45f,20.33f,22.05f,
            21.84f,2.42f,1.79f,.89f,4.15f,1.49f,8,6.68f,16.68f,2.41f,27.47f),
        "F2TH" => new(20.23f,21.38f,7.11f,2.60f,2.54f,8.02f, 8.11f,12.84f,13.47f,14.91f,
            14.32f,2.06f,1.57f,.67f,3.30f,1.47f,9,5.65f,11.84f,1.93f,18.85f),
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "Unknown business aircraft")
    };

    private static AircraftShapeProfile BusinessProfile(string code)
    {
        var jet = JetDimensions(code);
        float nose = jet.Length * .522f;
        float finHeight = jet.Height + BusinessGear(code).GroundY - .52f * jet.Depth;
        return new(jet.Length, jet.Span, jet.Diameter, nose-jet.RootLead, nose-jet.RootTrail,
            nose-jet.TipLead, nose-jet.TipTrail, jet.TailSpan, finHeight, nose-jet.EngineAt,
            jet.Lateral, jet.Radius, jet.Cowl, jet.TipRise == 0 ? WingtipStyle.Classic : WingtipStyle.SmallWinglet,
            RearEngines: code != "HDJT", TTail: code is not ("C68A" or "C560" or "F2TH"),
            CabinWindowCount: jet.PortWindows, CockpitWindows: CockpitWindowStyle.BusinessJet, BusinessCode: code);
    }

    private static float BusinessBodyHeight(AircraftShapeProfile profile) => JetDimensions(profile.BusinessCode!).Depth;
    private static float BusinessWingHeight(AircraftShapeProfile profile) => JetWingRoot(JetDimensions(profile.BusinessCode!));
    private static float JetWingRoot(JetPlan jet) => .095f * jet.Depth;

    private static GearFootprint BusinessGear(string code)
    {
        // Approximate wheel centre spacing from front views where available.
        // HA-420 POM (ERA22LA150 fig. 2), PC-24 factsheet and Cessna fig. I.
        var jet = JetDimensions(code);
        var (track, nose, wheelbase, ground, mainTire, noseTire) = code switch
        {
            "HDJT" => (3.04f,1.52f,5.43f,-.63f,.445f,.406f),
            "C510" => (3.61f,1.61f,4.37f,-.65f,.48f,.36f),
            "C25A" => (4.85f,1.71f,5.43f,-.74f,.54f,.39f),
            "C25C" => (3.76f,1.60f,6.45f,-.84f,.55f,.40f),
            "C560" => (5.36f,1.79f,6.13f,-.78f,.57f,.42f),
            "C68A" => (3.05f,1.87f,8.23f,-1.04f,.60f,.44f),
            "PC24" => (3.30f,1.69f,6.92f,-1.24f,.64f,.48f),
            "CL60" => (3.96f,2.65f,7.99f,-1.11f,.71f,.49f),
            "GLEX" => (4.88f,3.02f,15.15f,-1.31f,.82f,.60f),
            "GL7T" => (4.88f,3.93f,13.47f,-1.40f,.86f,.61f),
            "GLF4" => (4.91f,2.67f,11.61f,-1.22f,.76f,.54f),
            "GLF6" => (5.33f,2.95f,13.72f,-1.26f,.82f,.56f),
            "F2TH" => (5.06f,2.29f,7.41f,-1.13f,.69f,.49f),
            _ => throw new ArgumentOutOfRangeException(nameof(code))
        };
        return new(track, mainTire, noseTire, .66f * mainTire, NoseOffset: nose, Wheelbase: wheelbase,
            GroundY: ground, MountY: JetWingRoot(jet) + .054f * (track - jet.Diameter),
            SingleWheels: code is "HDJT" or "C510" or "C25A" or "C25C" or "C560", SingleNoseWheel: code == "PC24");
    }

    private static (int Start, int End, int Stride) BuildBusinessModel(
        List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
        AircraftShapeProfile profile, AircraftMeshLevel level, out Vector3[] exhausts)
    {
        var jet = JetDimensions(profile.BusinessCode!);
        float length = level == AircraftMeshLevel.HighPrecision ? 8.95f : 8.20f;
        float scale = length / jet.Length;
        float nose = length * .522f;
        int segments = level switch { AircraftMeshLevel.HighPrecision => 36, AircraftMeshLevel.Detailed => 24, _ => 12 };
        var body = BusinessHull(profile, jet, nose, scale);
        AddSectionedEllipticPrism(positions, indices, primitives, body, 0, segments);
        AddBusinessSurfaces(positions, indices, primitives, profile, jet, nose, scale, level);
        exhausts = AddBusinessEngines(positions, indices, primitives, profile, jet, scale, level);
        var lamp = BusinessWingLamp(profile, length);
        float size = .049f * jet.Diameter * scale;
        for (int side = -1; side <= 1; side += 2)
            AddBox(positions, indices, primitives, side * lamp.X, lamp.Y, lamp.Z, size, size, size, 4);
        return BusinessGlazing(positions, indices, primitives, profile, jet, body, scale, level);
    }
}
