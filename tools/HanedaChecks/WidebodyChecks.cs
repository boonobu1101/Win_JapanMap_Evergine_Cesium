using System.Numerics;
using CommonGeoRenderer;
using Win_AirMap.Models;
using Win_JapanMap.Aircraft;

internal static partial class Program
{
    private static void TestWidebodies()
    {
        (string Code, float Length, float Span, float TailSpan, float NoseOffset, float Wheelbase, int Axles)[] cases =
        [
            ("B772", 63.73f, 60.93f, 21.47f, 5.72f, 25.89f, 3),
            ("B773", 73.86f, 60.93f, 21.47f, 5.72f, 31.22f, 3),
            ("B77L", 63.73f, 64.80f, 21.47f, 5.72f, 25.89f, 3),
            ("B77W", 73.86f, 64.80f, 21.47f, 5.72f, 31.22f, 3),
            ("B788", 56.72f, 60.12f, 19.80f, 5.37f, 22.78f, 2),
            ("B789", 62.81f, 60.12f, 19.80f, 5.37f, 25.83f, 2),
            ("B78X", 68.28f, 60.12f, 19.80f, 5.37f, 28.91f, 2),
            ("A359", 66.80f, 64.75f, 18.79f, 4.63f, 28.66f, 2),
            ("A35K", 73.79f, 64.75f, 18.79f, 4.63f, 32.48f, 3)
        ];
        var adapter = new GeoAircraftAdapter();
        foreach (var item in cases)
        foreach (bool high in new[] { false, true })
        {
            string code = item.Code;
            var flight = new RenderedAircraft { Key=code, TypeCode=code, Flight="ANA793", Lat=35.55,
                Lon=139.78, AltitudeFt=1200, DisplayState=AircraftDisplayState.FinalApproach };
            var style = new FlightStyle { HighPrecisionModels=high, AircraftCabinLights=true, AirlineLivery=true };
            var model = adapter.ConvertFrame([flight], true, style).Single().Model;
            var vertices = model.Triangles;
            float metres = model.LengthMetres / model.Length;
            void Near(float actual, float expected, string what) =>
                Check(Math.Abs(actual - expected) < .04f, $"{code}/{high} {what} {actual} vs {expected}");
            Near(model.LengthMetres, item.Length, "length");
            Near((vertices.Max(v => v.X) - vertices.Min(v => v.X)) * metres, item.Span, "span");
            Near(vertices.Where(v => v.W == 6).Max(v => v.X) * metres * 2, item.TailSpan, "tail span");
            Check(vertices.All(v => float.IsFinite(v.X + v.Y + v.Z) && v.W is >= 0 and <= 7) &&
                model.PaintTexels!.All(p => p.X is >= 0 and < 512 && p.Y is >= 0 and < 256), "Mesh data " + code);
            var (start, end, stride) = model.CabinWindows;
            if (code == "B77L")
                Check(stride == 0 && start == end, "No passenger window lights on 777F");
            else
                Check(start > 0 && end > start && end < vertices.Length && stride > 0 &&
                    (end-start) % (2*stride) == 0 && (end-start)/stride >= 80, "Cabin window pairs " + code);
            for (int i = start; i < end; i++)
                Check(vertices[i].W == 5 && model.PaintTexels![i] == Vector2.Zero, "Unpainted cabin glazing " + code);
            var lamp = model.WingLampRatio!.Value * model.Length;
            Check(vertices.Any(v => v.W == 4 && Vector3.Distance(new(v.X, v.Y, v.Z), lamp) * metres < .14f),
                "Navigation lamp " + code);
            float tip = vertices.Where(v => v.W == 1 && v.X * metres > item.Span/2 - .1f).Max(v => v.Y);
            Check(((tip - lamp.Y) * metres > 1) == code.StartsWith("A35", StringComparison.Ordinal),
                "Curved winglet " + code);

            var gear = adapter.ConvertFrame([flight], true, style with { AircraftGear=true }).Single().Model;
            var contactZ = gear.Triangles.Skip(vertices.Length)
                .Where(v => v.W == 5 && Math.Abs(v.Y-gear.Bottom) < .00001f)
                .Select(v => MathF.Round(v.Z * metres, 3)).Distinct().OrderDescending().ToArray();
            Check(contactZ.Length == item.Axles + 1, "Main and nose gear contact stations " + code);
            Near(vertices.Max(v => v.Z)*metres - contactZ[0], item.NoseOffset, "nose gear");
            Near(contactZ[0] - contactZ.Skip(1).Average(), item.Wheelbase, "wheelbase");
        }
        foreach (var (family, type) in new[] { ("B777", "B77W"), ("B787", "B789"), ("A350", "A359") })
            Check(AircraftType3DModelResolver.ResolveShapeKey(family) == AircraftType3DModelResolver.ResolveShapeKey(type),
                "Family-only orbit model " + family);
        foreach (var code in "B744 B748 BLCF A388".Split())
            Check(AircraftType3DModelResolver.ResolveShapeKey(code) == AircraftType3DModelResolver.LegacyWidebodyKey,
                "Unchanged four-engine fallback " + code);
        Console.WriteLine("PASS nine widebodies at two precision levels, dimensions, lights, windows and gear stations");
    }
}
