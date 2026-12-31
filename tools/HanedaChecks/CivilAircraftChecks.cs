using System.Numerics;
using CommonGeoRenderer;
using Win_AirMap.Models;
using Win_JapanMap.Aircraft;

internal static partial class Program
{
    private static void TestCivilAircraft()
    {
        (string Code, float Length, float Span)[] fleet =
        [
            ("B732",30.53f,28.35f), ("B736",31.24f,35.79f), ("B737",33.63f,35.79f),
            ("B738",39.47f,35.79f), ("B739",42.11f,35.79f), ("B37M",35.56f,35.92f),
            ("B38M",39.47f,35.92f), ("B39M",42.11f,35.92f), ("B3XM",43.79f,35.92f),
            ("A318",31.44f,34.1f), ("A319",33.84f,34.1f), ("A19N",33.84f,35.8f),
            ("A320",37.57f,34.1f), ("A20N",37.57f,35.8f), ("A321",44.51f,35.8f), ("A21N",44.51f,35.8f),
            ("E170",29.90f,26f), ("E75S",31.68f,26f), ("E75L",31.68f,28.65f), ("E190",36.24f,28.72f),
            ("E195",38.65f,28.72f), ("B752",47.32f,38.05f), ("B753",54.43f,38.05f),
            ("B762",48.51f,47.57f), ("B763",54.94f,47.57f), ("B764",61.37f,51.92f),
            ("A306",54.08f,44.84f), ("A332",59,60.3f), ("A333",63.67f,60.3f), ("A338",59,64), ("A339",63.67f,64),
            ("C172",8.28f,11f), ("C208",11.46f,15.88f), ("DA40",8.06f,11.63f), ("D228",16.56f,16.97f),
            ("BE20",13.36f,16.61f), ("B350",14.22f,17.65f), ("B190",17.62f,17.64f),
            ("DH8C",25.68f,27.43f), ("DH8D",32.83f,28.42f), ("AT46",22.67f,24.57f), ("AT76",27.166f,27.05f),
            ("HDJT",12.99f,12.12f), ("C510",12.37f,13.16f), ("C25A",14.54f,15.19f),
            ("C25C",16.26f,15.49f), ("C560",14.91f,16.49f), ("C68A",18.99f,22.05f), ("PC24",16.80f,17.00f),
            ("CL60",20.85f,19.60f), ("GLEX",30.30f,28.70f), ("GL7T",33.71f,31.79f),
            ("GLF4",26.91f,23.71f), ("GLF6",30.40f,30.35f), ("F2TH",20.23f,21.38f)
        ];
        var adapter = new GeoAircraftAdapter();
        var models = new HashSet<AircraftGeometry>(ReferenceEqualityComparer.Instance);
        foreach (var (code, length, span) in fleet)
        foreach (bool high in new[] { false, true })
        {
            var style = new FlightStyle { Ground = true, AircraftGear = true, HighPrecisionModels = high,
                AirlineLivery = true, AircraftCabinLights = true };
            RenderedAircraft Flight(bool ground, int altitude) => new()
            {
                Key=code, Flight="JA01AB", TypeCode=code, Lat=35.55, Lon=139.78, IsGround=ground,
                AltitudeFt=altitude, RunwaySurfaceAltitudeFt=200, DisplayState=AircraftDisplayState.FinalApproach
            };
            AircraftGeometry Mesh(int feet, bool ground=false) =>
                adapter.ConvertFrame([Flight(ground, feet)], true, style).Single().Model;
            var model = Mesh(1701);
            var gear = Mesh(1700);
            string id = $"{code}/{high}";
            bool fixedWheels = code is "C172" or "C208" or "DA40";
            bool propeller = fixedWheels || code is "D228" or "BE20" or "B350" or "B190" or "DH8C" or "DH8D" or "AT46" or "AT76";
            Check(models.Add(model) && ReferenceEquals(gear, Mesh(200,true)) &&
                ReferenceEquals(model, gear) == fixedWheels && model.TaxiLampRatio.HasValue == fixedWheels &&
                gear.TaxiLampRatio.HasValue, $"Shared gear states {id}");
            var vertices = model.Triangles;
            float metres = model.LengthMetres / model.Length;
            float width = (vertices.Max(v => v.X) - vertices.Min(v => v.X)) * metres;
            Check(Math.Abs(model.LengthMetres-length) < .01f && Math.Abs(width-span) < .05f,
                $"Physical size {id} length {model.LengthMetres} span {width}");
            Check(gear.Triangles.Length % 3 == 0 && gear.Triangles.All(v => float.IsFinite(v.X+v.Y+v.Z) && v.W is >= 0 and <= 7) &&
                gear.PaintTexels?.Length == gear.Triangles.Length &&
                gear.PaintTexels.All(v => v.X is >= 0 and < 512 && v.Y is >= 0 and < 256), $"Mesh {id}");
            var (start, end, stride) = model.CabinWindows;
            bool asymmetric = code is "GL7T" or "CL60" or "C68A" or "C25C";
            Check(code == "DA40" ? start == end && stride == 0
                : start > 0 && end <= vertices.Length && end > start && stride > 0 && (end-start) % stride == 0
                    && ((end-start)/stride % 2 != 0) == asymmetric, $"Cabin lights {id}");
            for (int i = start; i < end; i++)
                Check(vertices[i].W == 5 && gear.PaintTexels![i] == Vector2.Zero, $"Window material {id}");
            var lamp = model.WingLampRatio!.Value * model.Length;
            Check(model.LandingLampRatio.HasValue && lamp.X * metres > span * .40f &&
                vertices.Any(v => v.W == 4 && Vector3.Distance(new(v.X, v.Y, v.Z), lamp)*metres < .14f), $"Wing lights {id}");
            Check(model.Exhausts.Length == (propeller ? 0 : 2) &&
                model.Exhausts.All(e => vertices.Contains(new Vector4(e,5))), $"Exhaust caps {id}");
            var bare = AircraftMeshFactory.NativeGeometry(AircraftType3DModelResolver.ResolveShapeKey(code), false,
                high ? AircraftMeshLevel.HighPrecision : AircraftMeshLevel.Detailed);
            float clearance = (bare.Bottom - gear.Bottom) * metres;
            Check(clearance > .035f && Math.Abs(gear.Triangles.Min(v => v.Y)-gear.Bottom) < .0001f,
                $"Ground clearance {id} {clearance}");
            int stations = gear.Triangles.Skip(bare.Triangles.Length)
                .Where(v => v.W == 5 && Math.Abs(v.Y-gear.Bottom) < .00001f)
                .Select(v => MathF.Round(v.Z*metres,3)).Distinct().Count();
            bool bogie = code is "B752" or "B753" or "B762" or "B763" or "B764" or "A306" or "A332" or "A333" or "A338" or "A339";
            Check(stations == (bogie ? 3 : 2), $"Tyre contact {id} {stations}");
            Check(!AircraftType3DModelResolver.ResolvePresentation(code,"JA01AB","","",false,false,false)
                .UsesTypeSpecific3DModel, $"Type-specific switch off {id}");
        }
        Check(AircraftType3DModelResolver.ResolveShapeKey("B767") == AircraftType3DModelResolver.ResolveShapeKey("B763")
            && AircraftType3DModelResolver.ResolveShapeKey("E175") == AircraftType3DModelResolver.ResolveShapeKey("E75S")
            && AircraftType3DModelResolver.ResolveShapeKey("C130") == AircraftType3DModelResolver.LegacyShapeKey
            && !AircraftType3DModelResolver.ResolvePresentation("BE20","RCH123","","",false,true,false).UsesTypeSpecific3DModel,
            "Family and military fallback");
        Console.WriteLine($"PASS {fleet.Length} civil types, two detail levels, dimensions, gear, lights and exhausts");
    }
}
