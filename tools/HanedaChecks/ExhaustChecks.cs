using System.Numerics;
using Win_JapanMap.Aircraft;

internal static partial class Program
{
    private static void TestExhausts()
    {
        string[] shapes = [
            AircraftType3DModelResolver.LegacyShapeKey,
            AircraftType3DModelResolver.GenericAirlinerShapeKey,
            "b737-800", "b737-max8", "a320ceo", "a320neo", "a321ceo", "a321neo", "e190",
            "b767-300er", "a330-300", "a350-900", "b777-300er", "b787-8", "b787-9", "b787-10",
            "b777-200", "b777f", "b777-300", "a350-1000",
            AircraftType3DModelResolver.LegacyWidebodyKey, "global-6000"
        ];
        foreach (var shape in shapes)
        foreach (var level in Enum.GetValues<AircraftMeshLevel>())
        {
            var model = AircraftMeshFactory.NativeGeometry(shape, false, level);
            bool legacy = shape == AircraftType3DModelResolver.LegacyShapeKey;
            if (legacy && level == AircraftMeshLevel.Simple)
            {
                Check(model.Exhausts.Length == 0, "No outlets on legacy silhouette");
                continue;
            }
            Check(model.Exhausts.Length == 2, $"Engine count {shape}/{level}");
            var left = model.Exhausts[0];
            var right = model.Exhausts[1];
            Check(right.X > 0 && left == new Vector3(-right.X,right.Y,right.Z),
                $"Symmetric exhaust centres {shape}/{level}");
            foreach (var outlet in model.Exhausts)
            {
                var rear = new Vector4(outlet, legacy ? 3 : 5);
                Check(model.Triangles.Contains(rear), $"Exhaust must coincide with mesh cap {shape}/{level}");
                if (!legacy)
                {
                    // Both centres are present in the nacelle mesh. Select the
                    // back cap, not the spinner at the air intake.
                    Check(model.Triangles.Any(v => v.X == outlet.X && v.Y == outlet.Y && v.Z > outlet.Z && v.W == 1),
                        $"Exhaust behind intake {shape}/{level}");
                }
            }
        }
        Console.WriteLine($"PASS aircraft exhausts match {shapes.Length} mesh profiles at all precisions");
    }
}
