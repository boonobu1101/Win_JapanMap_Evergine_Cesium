using System.Collections.Concurrent;
using System.Numerics;
using CommonGeoRenderer;

namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
    // Approximate dimensions in metres, rounded from the landing gear footprints in
    // the airport planning manuals. Stations follow the wings of our representative meshes.
    private readonly record struct GearFootprint(float Track, float MainDiameter, float NoseDiameter,
        float TwinSpacing, int Axles = 1, float AxlePitch = 0, float NoseOffset = 0, float Wheelbase = 0,
        float GroundY = 0, float MountY = 0, bool SingleWheels = false, bool SingleNoseWheel = false);

    private static readonly Dictionary<string, GearFootprint> MobileGearFootprints = WithCivilGear(new(StringComparer.OrdinalIgnoreCase)
    {
        // JapanMap also supports a neutral FR24 airliner with no reported type.
        [AircraftType3DModelResolver.GenericAirlinerShapeKey] = new(9.8f, 1.25f, .98f, 1.25f, 2, 1.65f),
        [AircraftType3DModelResolver.LegacyWidebodyKey] = new(10.97f, 1.32f, 1.09f, 1.40f, 3, 1.46f),
        ["a350-900"]    = new(10.60f, 1.40f, 1.05f, 1.74f, 2, 2.04f, 4.63f, 28.66f),
        ["a350-1000"]   = new(10.73f, 1.40f, 1.05f, 1.40f, 3, 1.47f, 4.63f, 32.48f),
        ["b777-200"]    = new(10.97f, 1.32f, 1.09f, 1.40f, 3, 1.46f, 5.72f, 25.89f),
        ["b777-300"]    = new(10.97f, 1.32f, 1.09f, 1.40f, 3, 1.46f, 5.72f, 31.22f),
        ["b777f"]       = new(10.97f, 1.32f, 1.09f, 1.40f, 3, 1.46f, 5.72f, 25.89f),
        ["b777-300er"]  = new(10.97f, 1.32f, 1.09f, 1.40f, 3, 1.46f, 5.72f, 31.22f),
        ["b787-8"]      = new(9.80f, 1.27f, 1.02f, 1.30f, 2, 1.46f, 5.37f, 22.78f),
        ["b787-9"]      = new(9.80f, 1.37f, 1.02f, 1.52f, 2, 1.51f, 5.37f, 25.83f),
        ["b787-10"]     = new(9.80f, 1.37f, 1.02f, 1.52f, 2, 1.51f, 5.37f, 28.91f)
    });

    private static readonly ConcurrentDictionary<AircraftGeometry, AircraftGeometry> MobileGearCache =
        new(ReferenceEqualityComparer.Instance);

    internal static AircraftGeometry RunwayFollowGeometry(string shapeKey, AircraftMeshLevel level)
    {
        // Use the same mesh throughout touchdown/rotation. For the generic aircraft
        // use a twin-wheel footprint sized to the existing airframe, without fans.
        bool typed = MobileGearFootprints.ContainsKey(shapeKey);
        var source = NativeGeometry(typed ? shapeKey : AircraftType3DModelResolver.LegacyShapeKey, typed, level);
        return MobileGearCache.GetOrAdd(source, static (model, key) =>
            BuildMobileLandingGear(model, TypeSpecificProfiles[key], MobileGearFootprints[key]),
            typed ? shapeKey : "b737-800");
    }

    internal const double MobileNoseGearRatio = .385;

    private static AircraftGeometry BuildMobileLandingGear(AircraftGeometry model, AircraftShapeProfile shape,
        GearFootprint gear)
    {
        const int metal = 1, lens = 4, rubber = 5, fanMetal = 7;
        bool wide = shape.Family != WidebodyFamily.None;
        bool typed = model.WingLampRatio.HasValue;
        bool civil = typed && shape.IsCivil;
        bool measured = wide || civil;
        bool small = shape.PropellerCode != null || shape.BusinessCode != null;
        float noseStation = measured ? .522f - gear.NoseOffset / shape.Length : (float)MobileNoseGearRatio;
        var lamp = new Vector3(0, -.022f, noseStation + .004f);
        var scale = model.Length / shape.Length;
        var added = new List<Vector4>(3800);

        // The original lowest point is usually a nacelle. Leave clearance there and below
        // the nose lamp even on the smaller rear-engined model. All tires meet one plane.
        float ground = civil ? gear.GroundY : wide ? model.Bottom / scale - .75f : Math.Min(model.Bottom / scale - shape.Diameter * .095f,
            lamp.Y * shape.Length - 1.18f * gear.NoseDiameter);
        if (civil) lamp.Y = (ground + gear.NoseDiameter * 1.14f) / shape.Length;
        float noseZ = noseStation * shape.Length;
        var nose = new Vector3(0, ground + gear.NoseDiameter * .475f, noseZ);
        // The generic mesh has fixed wing and nose heights in model coordinates.
        float mount = small ? shape.BodyHeight * .52f : civil ? shape.BodyHeight * .21f
            : typed ? shape.Diameter * .13f : .30f / scale;
        var noseTop = new Vector3(0, mount, noseZ);
        if (gear.SingleWheels || gear.SingleNoseWheel) Tire(nose, gear.NoseDiameter, 1, single: true);
        else Axle(nose, gear.NoseDiameter, gear.NoseDiameter * .68f);
        Strut(nose, noseTop, gear.NoseDiameter);
        Tube(new(0, lamp.Y * shape.Length, noseZ), lamp * shape.Length,
            gear.NoseDiameter * .15f, gear.NoseDiameter * .12f, true);

        float halfTrack = gear.Track * .5f;
        float root = shape.Diameter * .38f;
        float t = (halfTrack - root) / (shape.Span * .5f - root);
        float wingY = small ? gear.MountY : typed ? shape.WingHeight + WingRise(t, shape, shape.Length) : .24f / scale;
        float mainZ = measured ? noseZ - gear.Wheelbase : Lerp(Lerp(shape.WingRootTrail, shape.WingTipTrail, t),
            Lerp(shape.WingRootLead, shape.WingTipLead, t), .33f);
        float mainY = ground + gear.MainDiameter * .475f;
        float mountX = shape.PropellerCode switch
        {
            "C172" or "C208" => shape.Diameter * .27f,
            "DA40" => .80f,
            "AT46" or "AT76" => 1.50f,
            "D228" => 1.15f,
            _ => halfTrack
        };
        // Turboprops with nacelle gear have no diagonal brace to the fuselage.
        float braceX = shape.PropellerCode is "DH8D" or "DH8C" or "BE20" or "B350" or "B190"
            ? mountX - .25f : root;
        for (int side = -1; side <= 1; side += 2)
        {
            if (!gear.SingleWheels)
                Brace(nose, noseTop, new(side * root * .48f, noseTop.Y, noseZ - shape.Diameter * .47f), gear.NoseDiameter);
            var pivot = new Vector3(side * halfTrack, mainY, mainZ);
            var top = new Vector3(side * mountX, wingY, mainZ);
            Strut(pivot, top, gear.MainDiameter);
            if (!gear.SingleWheels)
                Brace(pivot, top, new(side * braceX, wingY, mainZ + shape.Diameter * .24f), gear.MainDiameter);
            var span = Vector3.UnitZ * ((gear.Axles - 1) * gear.AxlePitch * .5f);
            if (gear.Axles > 1)
                Tube(pivot - span, pivot + span, gear.MainDiameter * .13f, gear.MainDiameter * .13f);
            if (gear.SingleWheels)
                Tire(pivot, gear.MainDiameter, side, single: true);
            else
                for (int i = 0; i < gear.Axles; i++)
                    Axle(pivot - span + Vector3.UnitZ * (gear.AxlePitch * i), gear.MainDiameter, gear.TwinSpacing);
            if (wide)
            {
                // Open nose-wheel doors and the short panels on the main legs.
                // The large wheel-bay doors close again after extension.
                Door(new(side * .47f, noseTop.Y, noseZ), .96f, 1.28f);
                Door(top + Vector3.UnitX * (side * .39f), 1.45f, 1.15f);
                Brace(pivot, top, new(side * root, wingY, mainZ - shape.Diameter * .31f), gear.MainDiameter);
                Scissor(pivot, top, gear.MainDiameter);
            }
            else if (civil && !gear.SingleWheels)
            {
                if (!small)
                {
                    Door(new(side * .48f * gear.NoseDiameter, noseTop.Y, noseZ),
                        mount - ground - gear.NoseDiameter * 1.04f, gear.NoseDiameter * 1.24f);
                    Door(top + Vector3.UnitX * (side * gear.TwinSpacing * .27f),
                        (wingY - mainY) * .57f, gear.MainDiameter * .81f);
                }
                Scissor(pivot, top, gear.MainDiameter);
            }
            else if (typed && !civil) Fan(side);
        }

        if (measured && !gear.SingleWheels) Scissor(nose, noseTop, gear.NoseDiameter);
        var vertices = new Vector4[model.Triangles.Length + added.Count];
        model.Triangles.CopyTo(vertices, 0);
        added.CopyTo(vertices, model.Triangles.Length);
        // Zero texel addresses on the new vertices select the palette, never the livery.
        var texels = new Vector2[vertices.Length];
        model.PaintTexels!.CopyTo(texels, 0);
        return model with { Triangles = vertices, PaintTexels = texels, Bottom = ground * scale, TaxiLampRatio = lamp };

        void Triangle(Vector3 a, Vector3 b, Vector3 c, int colour)
        {
            added.Add(new(a * scale, colour));
            added.Add(new(b * scale, colour));
            added.Add(new(c * scale, colour));
        }

        void Strip(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int colour)
        {
            Triangle(a, b, c, colour);
            Triangle(a, c, d, colour);
        }

        void Door(Vector3 mount, float depth, float chord)
        {
            var end = mount - depth * Vector3.UnitY;
            var half = chord * .5f * Vector3.UnitZ;
            Strip(mount + half, mount - half, end - .80f * half, end + .66f * half, metal);
        }

        void Scissor(Vector3 axle, Vector3 top, float diameter)
        {
            var joint = Vector3.Lerp(axle, top, .33f) - Vector3.UnitZ * (.32f * diameter);
            float radius = diameter * .044f;
            Tube(Vector3.Lerp(axle, top, .22f), joint, radius, radius);
            Tube(Vector3.Lerp(axle, top, .44f), joint, radius, radius);
        }

        void Fan(int side)
        {
            // Match AddNacellePair's recessed black face at 0.34 engine lengths.
            // Twist each static blade between spinner and lip to catch the light.
            const float pitch = MathF.Tau / 18;
            float span = (shape.EngineLateral - root) / (shape.Span * .5f - root);
            float cy = shape.RearEngines ? shape.Diameter * 1.02f * .59f :
                shape.Diameter * .108f + WingRise(span, shape.Length, shape.Wingtip) - 1.42f * shape.EngineRadius;
            var center = new Vector3(side * shape.EngineLateral, cy, shape.EngineLongitudinal + shape.EngineLength * .34f);
            for (int i = 0; i < 18; i++)
            {
                Strip(Point(.154f, i, .012f), Point(.755f, i + .45f, .082f),
                    Point(.755f, i + 1.04f, .018f), Point(.154f, i + .74f, .028f), fanMetal);
            }

            Vector3 Point(float radius, float phase, float depth)
            {
                var (sin, cos) = MathF.SinCos(phase * pitch);
                float y = radius * sin;
                if (shape.Wingtip == WingtipStyle.Blended && y < -.57f)
                    y = -.57f + (y + .57f) * .58f;
                return center + shape.EngineRadius * new Vector3(radius * cos, y, depth);
            }
        }

        void Strut(Vector3 axle, Vector3 top, float diameter)
        {
            var collar = Vector3.Lerp(axle, top, .36f);
            var sleeve = Vector3.Lerp(axle, top, .40f);
            Tube(axle, collar, diameter * .085f, diameter * .085f);
            Tube(collar, sleeve, diameter * .085f, diameter * .135f);
            Tube(sleeve, top, diameter * .135f, diameter * .135f);
        }

        void Brace(Vector3 axle, Vector3 top, Vector3 mount, float diameter)
            => Tube(Vector3.Lerp(axle, top, .5f), mount, diameter * .05f, diameter * .05f);

        void Tube(Vector3 a, Vector3 b, float radiusA, float radiusB, bool light = false)
        {
            const int segments = 6;
            if (Vector3.DistanceSquared(a, b) < 1e-9f) return;
            var axis = Vector3.Normalize(b - a);
            var u = Vector3.Normalize(Vector3.Cross(axis, Math.Abs(axis.Y) < .9f ? Vector3.UnitY : Vector3.UnitZ));
            var v = Vector3.Cross(axis, u);
            var radial = u;
            for (int i = 1; i <= segments; i++)
            {
                var (sin, cos) = MathF.SinCos(i % segments * MathF.Tau / segments);
                var next = u * cos + v * sin;
                Strip(a + radial * radiusA, a + next * radiusA, b + next * radiusB, b + radial * radiusB, metal);
                if (light) Triangle(b, b + radial * radiusB, b + next * radiusB, lens);
                radial = next;
            }
        }

        void Axle(Vector3 center, float diameter, float spacing)
        {
            var offset = Vector3.UnitX * (spacing * .5f);
            Tube(center - offset, center + offset, diameter * .085f, diameter * .085f);
            Tire(center + offset, diameter, 1);
            Tire(center - offset, diameter, -1);
        }

        // Streamlined fairings on the fixed DA40 gear. Their lower edges
        // leave the tyre contact patch and part of the sidewall visible.
        void WheelFairing(Vector3 axle, float diameter)
        {
            ReadOnlySpan<(float Z, float Width, float Height)> rings =
            [
                (-1.14f,.03f,.08f), (-.82f,.19f,.27f), (-.38f,.28f,.40f),
                (.05f,.30f,.44f), (.39f,.25f,.37f), (.56f,.13f,.22f), (.60f,.01f,.04f)
            ];
            const int steps = 12;
            for (int i = 1; i < rings.Length; i++)
            for (int j = 0; j < steps; j++)
                Strip(Point(rings[i-1],j), Point(rings[i-1],j+1), Point(rings[i],j+1), Point(rings[i],j), 0);

            Vector3 Point((float Z, float Width, float Height) ring, int j)
            {
                var (s,c) = MathF.SinCos(j % steps * MathF.Tau / steps);
                return axle + diameter * new Vector3(c*ring.Width, .13f+s*ring.Height, ring.Z);
            }
        }

        void Tire(Vector3 center, float diameter, int side, bool single = false)
        {
            if (shape.PropellerCode == "DA40") WheelFairing(center, diameter);
            // Flank, tread, rounded outer shoulder, sidewall and a recessed metal hub.
            int segments = measured ? 12 : 8;
            var width = Vector3.UnitX * (side * diameter * .19f);
            var inner = center - width * .76f;
            var outer = center + width * .76f;
            Vector3 Radius(int i)
            {
                var (sin, cos) = MathF.SinCos(i % segments * MathF.Tau / segments);
                return new Vector3(0, -Math.Min(.95f, cos), -side * sin) * (diameter * .5f);
            }
            var r = Radius(0);
            for (int i = 1; i <= segments; i++)
            {
                var s = Radius(i);
                if (single)
                {
                    Strip(inner + s, inner + r, inner + r * .46f, inner + s * .46f, rubber);
                    Triangle(inner, inner + s * .46f, inner + r * .46f, metal);
                }
                else Triangle(inner, inner + s, inner + r, rubber);
                Strip(inner + r, inner + s, outer + s, outer + r, rubber);
                var shoulderA = center + width + r * .83f;
                var shoulderB = center + width + s * .83f;
                var hubA = outer + r * .46f;
                var hubB = outer + s * .46f;
                Strip(outer + r, outer + s, shoulderB, shoulderA, rubber);
                Strip(shoulderA, shoulderB, hubB, hubA, rubber);
                Triangle(outer, hubA, hubB, metal);
                r = s;
            }
        }
    }
}
