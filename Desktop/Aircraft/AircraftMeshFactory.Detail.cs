using System.Collections.Concurrent;
using System.Numerics;
using CommonGeoRenderer;

namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
    internal static partial class Detail
    {
        // The cabin, gear and paint coordinates use the same shell, wing stations and
        // nacelle openings as Win_AirMap_Evergine. Keep the original mesh for all-off.
        private static readonly IReadOnlyDictionary<string, AircraftShapeProfile> Profiles =
            new Dictionary<string, AircraftShapeProfile>(StringComparer.OrdinalIgnoreCase)
            {
                [AircraftType3DModelResolver.GenericAirlinerShapeKey] = TypeSpecificProfiles[AircraftType3DModelResolver.GenericAirlinerShapeKey],
                ["b737-800"] = new(39.50f, 35.80f, 3.76f, 3.25f, -3.35f, -4.95f, -6.15f, 11.80f, 7.65f, 2.60f, 5.15f, 1.02f, 4.10f, WingtipStyle.Blended, CabinWindowCount: 34, CockpitWindows: CockpitWindowStyle.Boeing, NoseRoundness: 0.38f),
                ["b737-max8"] = new(39.47f, 35.92f, 3.76f, 3.25f, -3.35f, -4.95f, -6.15f, 11.80f, 7.65f, 2.90f, 5.20f, 1.12f, 4.25f, WingtipStyle.Split, CabinWindowCount: 34, CockpitWindows: CockpitWindowStyle.Boeing, NoseRoundness: 0.40f),
                ["a320ceo"] = new(37.57f, 34.10f, 3.95f, 3.2f, -3.55f, -4.3f, -5.4f, 12.45f, 7.35f, 1.80f, 5.05f, 0.86f, 3.45f, WingtipStyle.Fence, CabinWindowCount: 30, CockpitWindows: CockpitWindowStyle.Airbus, NoseRoundness: 0.55f),
                ["a320neo"] = new(37.57f, 35.80f, 3.95f, 3.2f, -3.55f, -4.65f, -5.75f, 12.45f, 7.35f, 2.00f, 5.25f, 1.06f, 4.15f, WingtipStyle.Sharklet, CabinWindowCount: 30, CockpitWindows: CockpitWindowStyle.Airbus, NoseRoundness: 0.55f),
                ["a321ceo"] = new(44.51f, 35.80f, 3.95f, 3.5f, -3.45f, -4.35f, -5.45f, 12.45f, 7.35f, 2.35f, 5.05f, 0.88f, 3.55f, WingtipStyle.Sharklet, CabinWindowCount: 38, CockpitWindows: CockpitWindowStyle.Airbus, NoseRoundness: 0.55f),
                ["a321neo"] = new(44.51f, 35.80f, 3.95f, 3.5f, -3.45f, -4.35f, -5.45f, 12.45f, 7.35f, 2.40f, 5.25f, 1.06f, 4.15f, WingtipStyle.Sharklet, CabinWindowCount: 38, CockpitWindows: CockpitWindowStyle.Airbus, NoseRoundness: 0.55f),
                ["e190"] = new(36.24f, 28.72f, 3.01f, 2.85f, -3.05f, -2.85f, -3.95f, 10.20f, 6.65f, 1.30f, 4.45f, 0.82f, 3.55f, WingtipStyle.SmallWinglet, CabinWindowCount: 27, CockpitWindows: CockpitWindowStyle.Embraer, NoseRoundness: 0.58f),
                ["b767-300er"] = new(54.90f, 47.60f, 5.03f, 5.95f, -5.3f, -6.75f, -8.55f, 16.90f, 10.30f, 3.80f, 7.75f, 1.32f, 5.30f, WingtipStyle.Classic, CabinWindowCount: 42, CockpitWindows: CockpitWindowStyle.Boeing, NoseRoundness: 0.48f),
                ["a330-300"] = new(63.66f, 60.30f, 5.64f, 6.65f, -5.25f, -9.55f, -11.25f, 19.40f, 11.70f, 5.80f, 10.00f, 1.56f, 5.90f, WingtipStyle.Fence, CabinWindowCount: 46, CockpitWindows: CockpitWindowStyle.Airbus, NoseRoundness: 0.58f),
                ["a350-900"] = new(66.80f, 64.75f, 5.96f, 7.75f, -5.85f, -11.8f, -13.6f, 19.00f, 11.55f, 6.20f, 10.80f, 1.90f, 6.30f, WingtipStyle.Curved, CabinWindowHeightRatio: 0.047f, CabinWindowCount: 50, CockpitWindows: CockpitWindowStyle.A350, NoseRoundness: 0.78f),
                ["b777-300er"] = new(73.90f, 64.80f, 6.19f, 8.1f, -5.7f, -12.8f, -14.5f, 21.50f, 12.35f, 7.00f, 11.40f, 2.08f, 7.40f, WingtipStyle.Raked, CabinWindowCount: 52, CockpitWindows: CockpitWindowStyle.Boeing, NoseRoundness: 0.68f),
                ["b787-8"] = new(56.72f, 60.12f, 5.77f, 7.8f, -4.9f, -11.6f, -12.4f, 21.60f, 12.48f, 7.25f, 9.905f, 1.65f, 6.65f, WingtipStyle.Raked, CabinWindowCount: 42, CockpitWindows: CockpitWindowStyle.Dreamliner, NoseRoundness: 0.95f),
                ["b787-9"] = new(62.81f, 60.12f, 5.77f, 7.8f, -4.9f, -11.6f, -12.4f, 21.60f, 12.48f, 7.25f, 9.905f, 1.65f, 6.65f, WingtipStyle.Raked, CabinWindowCount: 47, CockpitWindows: CockpitWindowStyle.Dreamliner, NoseRoundness: 0.95f),
                ["b787-10"] = new(68.28f, 60.12f, 5.77f, 7.8f, -4.9f, -11.6f, -12.4f, 21.60f, 12.48f, 7.25f, 9.905f, 1.65f, 6.65f, WingtipStyle.Raked, CabinWindowCount: 51, CockpitWindows: CockpitWindowStyle.Dreamliner, NoseRoundness: 0.95f),
                ["global-6000"] = new(30.30f, 28.70f, 2.69f, 3.35f, -2.9f, -4.95f, -5.95f, 10.40f, 5.95f, -8.90f, 2.48f, 0.74f, 3.75f, WingtipStyle.SmallWinglet, RearEngines: true, TTail: true, CabinWindowCount: 12, CockpitWindows: CockpitWindowStyle.BusinessJet, NoseRoundness: 0.82f)
            };

        private static readonly ConcurrentDictionary<(string Shape, AircraftMeshLevel Level, bool Gear), AircraftGeometry> Models = new();

        internal static AircraftGeometry Geometry(string shape, bool highPrecision, bool gear)
        {
            var level = highPrecision ? AircraftMeshLevel.HighPrecision : AircraftMeshLevel.Detailed;
            return Models.GetOrAdd((shape, level, gear), static key =>
            {
                bool typed = Profiles.TryGetValue(key.Shape, out var profile);
                if (key.Gear)
                {
                    var original = Geometry(key.Shape, key.Level == AircraftMeshLevel.HighPrecision, false);
                    return typed && GearFootprints.TryGetValue(key.Shape, out var footprint)
                        ? BuildLandingGear(original, profile, footprint) : original;
                }

                var positions = new List<float>();
                var indices = new List<ushort>();
                var primitives = new List<MeshPrimitive>();
                (int Start, int End, int Stride) windows = default;
                if (typed)
                    windows = BuildTypeSpecificAirModel(positions, indices, primitives, profile, key.Level);
                else
                    BuildAirModel(positions, indices, primitives, key.Level);
                var triangles = new List<Vector4>(indices.Count);
                foreach (var primitive in primitives)
                for (int i = primitive.StartIndex; i < primitive.StartIndex + primitive.IndexCount; i++)
                {
                    int p = indices[i] * 3;
                    triangles.Add(new(positions[p], positions[p + 1], positions[p + 2], primitive.MaterialIndex));
                }
                var length = triangles.Max(v => v.Z) - triangles.Min(v => v.Z);
                return new(triangles.ToArray(), length, triangles.Min(v => v.Y))
                {
                    CabinWindows = windows,
                    PaintTexels = LiveryCoordinates(triangles, profile, length, key.Level),
                    WingLampRatio = typed ? WingLamp(profile, length) / length : null,
                    LandingLampRatio = typed ? LandingLamp(profile) : null
                };
            });
        }

        private static (int Start, int End, int Stride) BuildTypeSpecificAirModel(
            List<float> positions,
            List<ushort> indices,
            List<MeshPrimitive> primitives,
            AircraftShapeProfile profile,
            AircraftMeshLevel level)
        {
            var modelLength = level == AircraftMeshLevel.HighPrecision ? 8.95f : 8.20f;
            var dimensionScale = modelLength / profile.Length;
            var frontTip = modelLength * 0.522f;
            var rearTip = frontTip - modelLength;
            var bodyWidth = profile.Diameter * dimensionScale;
            var bodyHeight = bodyWidth * (profile.RearEngines ? 1.02f : 1.08f);
            var bodyCenterY = bodyHeight * 0.52f;
            var segmentCount = level switch
            {
                AircraftMeshLevel.HighPrecision => 40,
                AircraftMeshLevel.Simple => 12,
                _ => 32
            };
            var sections = FuselageSections(profile, bodyWidth, bodyHeight, bodyCenterY, frontTip, modelLength);
            AddSectionedEllipticPrism(positions, indices, primitives, sections, 0, segmentCount);

            // Keep the cheatline on the cylindrical cabin, clear of the taper at each end.
            var cabinStart = rearTip + modelLength * (profile.RearEngines ? 0.27f : 0.21f);
            var cabinEnd = frontTip - bodyWidth * 1.68f;
            foreach (var side in new[] { -1, 1 })
            {
                AddBox(positions, indices, primitives, side * bodyWidth * 0.496f, bodyCenterY - bodyHeight * 0.045f,
                    (cabinStart + cabinEnd) / 2, bodyWidth * 0.014f, bodyHeight * 0.085f, cabinEnd - cabinStart, 3);
            }

            var halfSpan = profile.Span * dimensionScale / 2;
            var wingY = bodyCenterY - bodyHeight * 0.42f;
            var wingThickness = level == AircraftMeshLevel.HighPrecision ? 0.075f : 0.065f;
            var wingRootX = bodyWidth * 0.38f;
            var wingRootLeadZ = profile.WingRootLead * dimensionScale;
            var wingRootTrailZ = profile.WingRootTrail * dimensionScale;
            var wingTipLeadZ = profile.WingTipLead * dimensionScale;
            var wingTipTrailZ = profile.WingTipTrail * dimensionScale;
            AddDetailedWing(positions, indices, primitives, 1, wingRootX, halfSpan, wingRootLeadZ, wingRootTrailZ, wingTipLeadZ, wingTipTrailZ, wingY, wingThickness, modelLength, profile.Wingtip);
            AddDetailedWing(positions, indices, primitives, -1, wingRootX, halfSpan, wingRootLeadZ, wingRootTrailZ, wingTipLeadZ, wingTipTrailZ, wingY, wingThickness, modelLength, profile.Wingtip);
            AddEmpennage(positions, indices, primitives, profile, dimensionScale, bodyCenterY, bodyHeight,
                modelLength, rearTip, wingThickness);

            if (profile.RearEngines)
            {
                AddRearEngines(positions, indices, primitives, profile, dimensionScale, bodyCenterY, bodyHeight, level);
            }
            else
            {
                AddUnderwingEngines(positions, indices, primitives, profile, dimensionScale, wingY, level);
            }

            var windows = AddAircraftWindowDetails(positions, indices, primitives, profile, bodyWidth, bodyHeight,
                bodyCenterY, cabinStart, cabinEnd, sections, modelLength, level);

            var lamp = WingLamp(profile, modelLength);
            foreach (var side in new[] { -1, 1 })
            {
                AddBox(positions, indices, primitives, side * lamp.X, lamp.Y, lamp.Z, 0.045f, 0.045f, 0.045f, 4);
            }
            return windows;
        }

        private static System.Numerics.Vector3 LandingLamp(AircraftShapeProfile profile)
        {
            // Between the fuselage and the pylon, just forward of the first swept panel.
            const float fraction = .10f;
            float wingY = profile.Diameter * (profile.RearEngines ? 1.02f : 1.08f) * .10f;
            return new(Lerp(profile.Diameter * .38f, profile.Span / 2, fraction) / profile.Length,
                wingY / profile.Length + .003f,
                Lerp(profile.WingRootLead, profile.WingTipLead, fraction) / profile.Length + .006f);
        }

        private static System.Numerics.Vector3 WingLamp(AircraftShapeProfile profile, float length)
        {
            var scale = length / profile.Length;
            var root = profile.Diameter * 0.38f;
            var fraction = WingLightFraction(profile.Wingtip);
            var wingY = profile.Diameter * scale * (profile.RearEngines ? 1.02f : 1.08f) * 0.10f;
            return new(Lerp(root, profile.Span / 2, fraction) * scale,
                wingY + WingRise(fraction, length, profile.Wingtip),
                (profile.WingTipLead + profile.WingTipTrail) * 0.5f * scale);
        }

        private static (int Start, int End, int Stride) AddAircraftWindowDetails(
            List<float> positions,
            List<ushort> indices,
            List<MeshPrimitive> primitives,
            AircraftShapeProfile profile,
            float bodyWidth,
            float bodyHeight,
            float bodyCenterY,
            float cabinStart,
            float cabinEnd,
            FuselageSection[] sections,
            float modelLength,
            AircraftMeshLevel level)
        {
            // Batch glazing with the dark engine interiors.
            var primitive = primitives[^1].MaterialIndex == 5 ? primitives[^1] : BeginPrimitive(indices, primitives, 5);
            var windowCount = level == AircraftMeshLevel.Simple
                ? Math.Max((int)MathF.Ceiling(profile.CabinWindowCount / 2f), 1)
                : Math.Max(profile.CabinWindowCount, 1);
            var cabinLength = cabinEnd - cabinStart;
            var pitch = cabinLength / (windowCount + 1);
            var windowHeight = bodyHeight * profile.CabinWindowHeightRatio;
            var maxLength = profile.RearEngines ? 0.021f : 0.0105f;
            var windowLength = Math.Clamp(pitch * 0.48f, modelLength * 0.0042f, modelLength * maxLength);
            var windowY = bodyCenterY + bodyHeight * 0.12f;
            var sideX = bodyWidth * 0.496f;
            var depth = bodyWidth * 0.032f;

            int firstWindow = indices.Count, stride = 0;
            for (var i = 0; i < windowCount; i++)
            {
                if (ShouldLeaveCabinDoorGap(i, windowCount))
                {
                    continue;
                }

                var z = cabinStart + pitch * (i + 1);
                AppendRoundedSideWindow(positions, indices, -sideX, windowY, z, depth, windowHeight, windowLength);
                if (stride == 0) stride = indices.Count - firstWindow;
                AppendRoundedSideWindow(positions, indices, sideX, windowY, z, depth, windowHeight, windowLength);
            }

            int endWindows = indices.Count;
            AppendCockpitWindows(positions, indices, profile.CockpitWindows, sections, bodyWidth);

            primitive.IndexCount = indices.Count - primitive.StartIndex;
            return (firstWindow, endWindows, stride);
        }

        private static void AppendRoundedSideWindow(
            List<float> positions,
            List<ushort> indices,
            float outerX,
            float centerY,
            float centerZ,
            float depth,
            float height,
            float length)
        {
            var startVertex = checked((ushort)(positions.Count / 3));
            var innerX = outerX - MathF.CopySign(depth, outerX);
            var y0 = centerY - height / 2;
            var y1 = centerY + height / 2;
            var z0 = centerZ - length / 2;
            var z1 = centerZ + length / 2;
            var corner = Math.Min(height, length) * 0.28f;
            Span<WindowPoint> points =
            [
                new(y0 + corner, z0),
                new(y1 - corner, z0),
                new(y1, z0 + corner),
                new(y1, z1 - corner),
                new(y1 - corner, z1),
                new(y0 + corner, z1),
                new(y0, z1 - corner),
                new(y0, z0 + corner)
            ];

            foreach (var x in new[] { outerX, innerX })
            {
                foreach (var point in points)
                {
                    positions.AddRange([x, point.Y, point.Z]);
                }
            }

            // The inner rim is embedded in the cabin. Omit its invisible back face,
            // and reverse winding on the port side so both window faces point out.
            for (var i = 1; i < points.Length - 1; i++)
            {
                Triangle(startVertex, startVertex + i, startVertex + i + 1);
            }

            for (var i = 0; i < points.Length; i++)
            {
                var outer0 = startVertex + i;
                var outer1 = startVertex + (i + 1) % points.Length;
                var inner0 = outer0 + points.Length;
                var inner1 = outer1 + points.Length;
                Triangle(outer0, inner1, outer1);
                Triangle(outer0, inner0, inner1);
            }

            void Triangle(int a, int b, int c)
            {
                indices.Add(checked((ushort)a));
                indices.Add(checked((ushort)(outerX > 0 ? b : c)));
                indices.Add(checked((ushort)(outerX > 0 ? c : b)));
            }
        }

    }
}
