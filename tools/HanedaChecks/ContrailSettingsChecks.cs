using System.Text.Json;
using Win_JapanMap.Settings;

internal static partial class Program
{
    private static void TestContrailSettings()
    {
        var legacy = JsonSerializer.Deserialize<AirportTourSettings>("""{"LargeAircraftOrbitEnableBit":true}""")!;
        foreach (var settings in new[] { new AirportTourSettings(), legacy })
            Check(settings.LargeAircraftContrailEnableBit && settings.LargeAircraftSwayEnableBit &&
                settings.LargeAircraftContrailPercent == 65 && settings.LargeAircraftContrailAltitudeFt == 26000,
                "Large aircraft effects defaults");

        legacy.LargeAircraftContrailEnableBit = false;
        legacy.LargeAircraftContrailPercent = 42;
        legacy.LargeAircraftContrailAltitudeFt = 31000;
        var copy = JsonSerializer.Deserialize<AirportTourSettings>(JsonSerializer.Serialize(legacy))!;
        Check(copy.LargeAircraftOrbitEnableBit && !copy.LargeAircraftContrailEnableBit && copy.LargeAircraftSwayEnableBit &&
            copy.LargeAircraftContrailPercent == 42 && copy.LargeAircraftContrailAltitudeFt == 31000,
            "Contrail settings round trip");

        copy.LargeAircraftContrailEnableBit = true;
        copy.LargeAircraftSwayEnableBit = false;
        copy.LargeAircraftContrailPercent = 101;
        copy.LargeAircraftContrailAltitudeFt = 60001;
        var still = JsonSerializer.Deserialize<AirportTourSettings>(JsonSerializer.Serialize(copy))!;
        Check(still.LargeAircraftContrailEnableBit && !still.LargeAircraftSwayEnableBit &&
            still.LargeAircraftContrailPercent == 100 && still.LargeAircraftContrailAltitudeFt == 60000,
            "Independent aircraft sway and contrail upper limits");
        still.LargeAircraftContrailPercent = -1;
        still.LargeAircraftContrailAltitudeFt = -1;
        Check(still.LargeAircraftContrailPercent == 0 && still.LargeAircraftContrailAltitudeFt == 0,
            "Contrail lower limits");
        Console.WriteLine("PASS large aircraft contrail and sway defaults, JSON and limits");
    }
}
