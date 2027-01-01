#if GEO_PREVIEW
using System.Numerics;
using CommonGeoRenderer;
using Win_AirMap.Models;
using Win_AirMap.Services;

namespace Win_JapanMap.Aircraft;

internal sealed partial class GeoAircraftAdapter
{
    private readonly Dictionary<(AircraftVisualProfile Profile, AirlineType Paint), Vector4[]> palettes = new();

    private readonly record struct Identity(string Type, string Flight, string Registration, string Company,
        bool Ground, bool ByType, bool Forced, bool Fr24);
    private readonly record struct ModelChoice(AircraftRenderingPresentation Presentation,
        bool SupportsDetails, bool GenericForDetails);
    private readonly Dictionary<Identity, ModelChoice> presentations = new();
    private static readonly AircraftRenderingPresentation InspectionVehicle = new(AirlineType.Ground,
        new("#ffcc12","#b8c2ca","#e32a15","#233745","#fff6d9","#ff8b12"),
        "airport-vehicle", "airport-vehicle", false, false);

    private ModelChoice Resolve(RenderedAircraft a, bool byType)
    {
        bool fr24 = a.Key.StartsWith("FR24:", StringComparison.OrdinalIgnoreCase) ||
                    a.SourceText.AsSpan().Contains("FR24", StringComparison.OrdinalIgnoreCase);
        var id = new Identity(a.TypeCode, a.Flight, a.Reg, a.CompanyText, a.IsGround, byType, a.IsForceShown, fr24);
        if (presentations.TryGetValue(id, out var cached)) return cached;
        if (presentations.Count >= 4096) presentations.Clear();
        var p = AircraftType3DModelResolver.ResolvePresentation(a.TypeCode, a.Flight,
            a.Reg, a.CompanyText, a.IsGround, byType, a.IsForceShown, fr24);
        // Ground paint and shape eligibility depend only on identity. Keep live
        // airline overrides, gear position and the user's style out of this cache.
        if (a.IsGround && !p.UsesAirliner3DModel)
        {
            var airline = AirlineClassifier.Classify(a.Flight, a.CompanyText, false);
            p = p with { AirlineType = airline, VisualProfile = AircraftMeshFactory.GetProfile(airline, false) };
        }
        bool supportsDetails = !p.IsHelicopterLabelOnly &&
            (byType || !AircraftType3DModelResolver.IsHelicopterType(a.TypeCode));
        bool generic = supportsDetails && !p.UsesAirliner3DModel &&
            (!byType || string.IsNullOrWhiteSpace(a.TypeCode)) &&
            !AircraftType3DModelResolver.ShouldPreserveLegacyFixedWing(a.TypeCode, a.Flight, a.Reg, a.IsForceShown);
        return presentations[id] = new(p, supportsDetails, generic);
    }

    private static Vector4 Colour(string hex)
    {
        if (!uint.TryParse(hex.AsSpan().TrimStart('#'), System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out uint rgb)) rgb = 0xffffff;
        return new((rgb >> 16 & 255)/255f, (rgb >> 8 & 255)/255f, (rgb & 255)/255f, 1);
    }

    // ADS-B does not report the switches. Use speed and runway state, keeping
    // stationary stands dark even if the previous runway state is still set.
    internal static AircraftForwardLight ForwardLight(RenderedAircraft a)
    {
        if (!a.IsGround)
            return a.AltitudeFt is <= 10000 ? AircraftForwardLight.Landing : AircraftForwardLight.Off;
        if (a.GroundSpeedKt is < 1) return AircraftForwardLight.Off;
        if (a.DisplayState is AircraftDisplayState.LandingRoll or AircraftDisplayState.TakeoffRoll ||
            a.GroundSpeedKt >= 40) return AircraftForwardLight.Landing;
        return a.GroundSpeedKt >= 1 ? AircraftForwardLight.Taxi : AircraftForwardLight.Off;
    }

    private static AircraftGeometry Geometry(RenderedAircraft a, ModelChoice choice,
        FlightStyle? style, bool detail)
    {
        if (ReferenceEquals(choice.Presentation,InspectionVehicle)) return AircraftMeshFactory.AirportVehicle.Model;
        bool high = style?.HighPrecisionModels ?? true;
        string shape = choice.Presentation.AircraftShapeKey;
        if (detail && style != null)
        {
            // The old untyped model has no separate glazing or gear stations.
            // Use one neutral airliner when those features require them, without
            // identifying a type for aircraft with missing FR24 metadata.
            if (choice.GenericForDetails && (style.AircraftCabinLights || style.AircraftGear))
                shape = AircraftType3DModelResolver.GenericAirlinerShapeKey;

            bool gear = style.AircraftGear && (a.IsGround ||
                a.DisplayState == AircraftDisplayState.FinalApproach &&
                a.AltitudeFt - (a.RunwaySurfaceAltitudeFt ?? 0) <= 1500);
            return AircraftMeshFactory.Detail.Geometry(shape, high, gear);
        }
        return AircraftMeshFactory.Detail.Geometry(shape, high, false);
    }

    internal AircraftPose[] ConvertFrame(IReadOnlyList<RenderedAircraft> frame, bool byType, FlightStyle? style = null)
    {
        bool enabled = style != null && (style.AircraftHeadlights || style.AircraftCabinLights ||
            style.AircraftGear || style.AirlineLivery);
        if (frame.Count == 0) return [];
        var poses = new AircraftPose[frame.Count];
        int count = 0;
        for (int i = 0; i < frame.Count; i++)
        {
            var a = frame[i];
            var surface = JapanAircraftClassifier.SurfaceKind(a);
            bool vehicle = surface == AircraftObjectClassification.AirportVehicle;
            bool ground = a.IsGround || vehicle;
            if (surface == AircraftObjectClassification.GroundObject || (ground && style?.Ground == false) ||
                !double.IsFinite(a.Lat + a.Lon) || Math.Abs(a.Lat) > 85 || Math.Abs(a.Lon) > 180 ||
                a.DisplayOpacity <= 0 || a.PositionOpacity <= 0 || !double.IsFinite(a.PositionOpacity) ||
                (!ground && a.AltitudeFt == null)) continue;
            double feet = ground ? a.RunwaySurfaceAltitudeFt ?? a.AltitudeFt ?? 0 : a.AltitudeFt!.Value;
            if (!double.IsFinite(feet)) continue;
            // A vehicle and parked aircraft may share the same blank type and
            // registration. Keep vehicles out of the airliner fallback cache.
            var choice = vehicle ? new ModelChoice(InspectionVehicle,false,false) : Resolve(a, byType);
            var p = choice.Presentation;
            if (p.IsHelicopterLabelOnly && style?.Labels != true) continue;
            bool detail = enabled && choice.SupportsDetails;
            var model = Geometry(a, choice, style, detail);
            var airline = p.AirlineType;
            var v = p.VisualProfile;
            if (airline is AirlineType.Generic or AirlineType.Ground) airline = a.AirlineType;
            var paint = detail && style?.AirlineLivery == true ? AirlinePaint.For(airline) : null;
            var key = (v, paint == null ? AirlineType.Generic : airline);
            if (!palettes.TryGetValue(key, out var palette))
            {
                var wing = paint?.Wing ?? Colour(v.WingColor);
                palettes[key] = palette = [paint?.Body ?? Colour(v.FuselageColor), wing,
                    paint?.Tail ?? Colour(v.TailColor), paint?.Engine ?? Colour(v.AccentColor),
                    Colour(v.LightColor), Colour("#081018"),
                    string.IsNullOrWhiteSpace(v.HorizontalTailColor) ? wing : Colour(v.HorizontalTailColor)];
            }
            poses[count++] = new(a.Key, a.Lon, a.Lat, feet * .3048,
                a.TrackDeg is double track && double.IsFinite(track) ? track : 0, ground, model, palette)
            {
                PositionOpacity = (float)Math.Min(1, a.PositionOpacity),
                RunwayMetres = a.RunwaySurfaceAltitudeFt * .3048,
                Taxiing = ground && a.GroundSpeedKt is >= 1,
                Livery = paint?.Livery,
                ForwardLight = style?.AircraftHeadlights != true ? AircraftForwardLight.Off :
                    detail ? ForwardLight(a) : vehicle && a.GroundSpeedKt is >= 1
                        ? AircraftForwardLight.Taxi : AircraftForwardLight.Off,
                Decoration = style == null ? null : Decorate(a,p,style)
            };
        }
        if (count == 0) return [];
        if (count != poses.Length) Array.Resize(ref poses, count);
        return poses;
    }
}
#endif
