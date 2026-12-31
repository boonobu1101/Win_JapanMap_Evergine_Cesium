using System.IO;
using System.Text.Json;
using CommonGeoRenderer;
using Win_AirMap.Models;
using Win_AirMap.Services;
using Win_JapanMap.Aircraft;
using Rule = Win_AirMap.Models.AircraftVisibilityPreFilterResult;

internal static partial class Program
{
    private static void TestCivilAircraftVisibility()
    {
        // Frozen previous default. Don't build this fixture from the new lists.
        const string legacy = "B430|R22|R44|R66|B06|B06T|B407|B212|B412|BK17|EC20|EC25|EC30|EC35|EC45|" +
            "AS50|AS55|A109|A119|A139|A169|A189|AW109|AW119|AW139|AW169|AW189|H60|H160|S76|S92|" +
            "BALL|GLID|GYRO|SHIP|PARA|PPAR|ULAC|UAV|UHEL|B505|B429|AS32|AS65|" +
            "C30J|C130|C17|C5M|C68A|KC2|K35R|P1|P8|R135|E767|V22|B762|B350|B190|BE20|C560|D228|C208|" +
            "C525|E135|F2TH|F900|E35L|C700|C680|C510|H25B|LJ60|GA5C|GA6C|GA7C|GA8C|" +
            "PA27|SR20|TBM7|T206|DA40|DA42|BE36|BE58|BT36|G109|GLIM|US2|C25A";
        var civil = "C208 DA40 D228 BE20 B350 B190 C25A C510 C560 C68A F2TH B762".Split(' ');
        var folder = Directory.CreateTempSubdirectory("HanedaCivil-");
        string path = Path.Combine(folder.FullName, "settings.json");

        AppSettings Load(string pattern)
        {
            var json = JsonSerializer.Serialize(new { HelicopterTypeCodeRegex = pattern });
            File.WriteAllText(path, json);
            var settings = AppSettingsStore.Load(path);
            Check(File.ReadAllText(path) == json, "Load must not overwrite a saved profile");
            return settings;
        }

        static Rule Filter(AppSettings options, string type, string flight = "ANA793", string reg = "N123AB")
        {
            var state = new AircraftState { Key = "check", Flight = flight, Reg = reg, TypeCode = type };
            return AircraftVisibilityPreFilter.EvaluateSnapshot(state, flight, "", "", options);
        }

        try
        {
            var fresh = AppSettingsStore.Load(path);
            var migrated = Load("^(?:" + legacy + ")$");
            var imported = Load("^(?:" + string.Join("|", legacy.Split('|').Reverse()) + "|EC55|S61)$");
            foreach (var options in new[] { fresh, migrated, imported })
            {
                foreach (string type in civil)
                    Check(Filter(options, type) == Rule.Continue, "Civil type filtered " + type);
                Check(Filter(options, "EC35") == Rule.Hide && Filter(options, "C130") == Rule.Hide &&
                    Filter(options, "C525") == Rule.Hide, "Unchanged helicopter, military and other blocks");
                Check(Filter(options, "B350", "KANTO21") == Rule.Hide &&
                    Filter(options, "B350", "JF203", "58-1218") == Rule.Hide &&
                    Filter(options, "B77W", "JF001", "80-1111") == Rule.ForceShow,
                    "Military and Japanese government identity handling");
                Check(Load(options.HelicopterTypeCodeRegex).HelicopterTypeCodeRegex == options.HelicopterTypeCodeRegex,
                    "Type migration must be idempotent");
            }
            Check(Filter(imported, "EC55") == Rule.Hide && Filter(imported, "S61") == Rule.Hide,
                "Imported helicopter extensions");
            var individual = Load("^(?:C208)$");
            Check(Filter(individual, "C208") == Rule.Hide && Filter(individual, "DA40") == Rule.Continue,
                "Explicit type exclusion");
            foreach (var custom in new[] { @"^(?:B3\d{2}|C208)$", "^(?:" + legacy + "|C172)$",
                "^(?:" + legacy.Replace("|C130|", "|") + ")$" })
                Check(Load(custom).HelicopterTypeCodeRegex == custom, "Preserve a custom regular expression");

            // Exercise saved data through both visibility filters and the adapter.
            var replay = Path.Combine(folder.FullName, "derived.jsonl");
            var aircraft = civil.Concat(["C172", "EC35", "C130", "B350"]).Select((code, index) => new
            {
                Key = "check-" + index, TypeCode = code, Flight = "ANA793", Lat = 35.55, Lon = 139.78,
                AltitudeFt = 4300, IsMilitary = index == civil.Length + 3
            });
            File.WriteAllText(replay, JsonSerializer.Serialize(new { Kind = "derived", Aircraft = aircraft }));
            var frame = new DataPlaybackService().LoadDerivedFramesAsync(replay, imported, default)
                .GetAwaiter().GetResult().Single();
            var visible = JapanFlightVisibility.FilterVisibleAircraft(frame.Aircraft, false);
            Check(visible.Select(a => a.TypeCode).SequenceEqual(civil.Append("C172")),
                "Replay must retain civil aircraft and reject military use of a dual-use type");
            var poses = new GeoAircraftAdapter().ConvertFrame(visible, true, new FlightStyle
                { Models = true, Labels = true, AircraftGear = false });
            Check(poses.Length == visible.Count && poses.All(a => a.Model.WingLampRatio.HasValue &&
                a.Decoration is { LabelOnly: false }), "Visible typed polygons in replay");
            for (int i = 0; i < poses.Length; i++)
            {
                string code = visible[i].TypeCode;
                bool fixedGear = code is "C208" or "DA40" or "C172";
                Check(poses[i].Model.TaxiLampRatio.HasValue == fixedGear, "Airborne gear " + code);
            }
            Console.WriteLine("PASS 12 civil types, legacy/imported filters, military identity and fixed gear in replay");
        }
        finally { folder.Delete(recursive: true); }
    }
}
