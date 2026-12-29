#if GEO_PREVIEW
using System.Numerics;
using CommonGeoRenderer;
using Win_AirMap.Models;
using Win_AirMap.Services;

namespace Win_JapanMap.Aircraft;

internal sealed partial class GeoAircraftAdapter
{
    private readonly Dictionary<(string Shape, bool HighPrecision), AircraftGeometry> models = new();
    private readonly Dictionary<(AircraftVisualProfile Profile, AirlineType Paint), Vector4[]> palettes = new();

    private readonly record struct Identity(string Type, string Flight, string Registration, string Company,
        bool Ground, bool ByType, bool Forced, bool Fr24);
    private readonly Dictionary<Identity, AircraftRenderingPresentation> presentations = new();

    private AircraftRenderingPresentation Resolve(RenderedAircraft a, bool byType)
    {
        bool fr24 = a.Key.StartsWith("FR24:", StringComparison.OrdinalIgnoreCase) ||
                    a.SourceText.AsSpan().Contains("FR24", StringComparison.OrdinalIgnoreCase);
        var id = new Identity(a.TypeCode, a.Flight, a.Reg, a.CompanyText, a.IsGround, byType, a.IsForceShown, fr24);
        if (presentations.TryGetValue(id, out var cached)) return cached;
        if (presentations.Count >= 4096) presentations.Clear();
        return presentations[id] = AircraftType3DModelResolver.ResolvePresentation(a.TypeCode, a.Flight,
            a.Reg, a.CompanyText, a.IsGround, byType, a.IsForceShown, fr24);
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

    private AircraftGeometry Geometry(RenderedAircraft a, AircraftRenderingPresentation p,
        FlightStyle? style, bool byType, bool detail)
    {
        bool high = style?.HighPrecisionModels ?? true;
        string shape = p.AircraftShapeKey;
        if (detail && style != null)
        {
            // The old untyped model has no separate glazing or gear stations.
            // Use one neutral airliner when those features require them, without
            // identifying a type for aircraft with missing FR24 metadata.
            if (!p.UsesAirliner3DModel && (style.AircraftCabinLights || style.AircraftGear) &&
                (!byType || string.IsNullOrWhiteSpace(a.TypeCode)) &&
                !AircraftType3DModelResolver.ShouldPreserveLegacyFixedWing(a.TypeCode, a.Flight, a.Reg, a.IsForceShown))
                shape = AircraftType3DModelResolver.GenericAirlinerShapeKey;

            bool gear = style.AircraftGear && (a.IsGround ||
                a.DisplayState == AircraftDisplayState.FinalApproach &&
                a.AltitudeFt - (a.RunwaySurfaceAltitudeFt ?? 0) <= 1500);
            return AircraftMeshFactory.Detail.Geometry(shape, high, gear);
        }
        var key = (shape, high);
        if (!models.TryGetValue(key, out var model))
            models[key] = model = AircraftMeshFactory.NativeGeometry(shape, false, high);
        return model;
    }

    internal AircraftPose[] ConvertFrame(IReadOnlyList<RenderedAircraft> frame, bool byType, FlightStyle? style = null)
    {
        bool enabled = style != null && (style.AircraftHeadlights || style.AircraftCabinLights ||
            style.AircraftGear || style.AirlineLivery);
        var poses = new List<AircraftPose>(frame.Count);
        foreach (var a in frame)
        {
            if (!double.IsFinite(a.Lat + a.Lon) || Math.Abs(a.Lat) > 85 || Math.Abs(a.Lon) > 180 ||
                a.DisplayOpacity <= 0 || (!a.IsGround && a.AltitudeFt == null)) continue;
            double feet = a.IsGround ? a.RunwaySurfaceAltitudeFt ?? a.AltitudeFt ?? 0 : a.AltitudeFt!.Value;
            if (!double.IsFinite(feet)) continue;
            var p = Resolve(a, byType);
            if ((p.IsHelicopterLabelOnly && style?.Labels != true) || (a.IsGround && style?.Ground == false)) continue;
            bool detail = enabled && !p.IsHelicopterLabelOnly &&
                (byType || !AircraftType3DModelResolver.IsHelicopterType(a.TypeCode));
            var model = Geometry(a, p, style, byType, detail);
            var airline = p.AirlineType;
            var v = p.VisualProfile;
            if (a.IsGround && !p.UsesAirliner3DModel)
            {
                airline = AirlineClassifier.Classify(a.Flight, a.CompanyText, false);
                v = AircraftMeshFactory.GetProfile(airline, false);
            }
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
            poses.Add(new(a.Key, a.Lon, a.Lat, feet * .3048,
                a.TrackDeg is double track && double.IsFinite(track) ? track : 0, a.IsGround, model, palette)
            {
                RunwayMetres = a.RunwaySurfaceAltitudeFt * .3048,
                Livery = paint?.Livery,
                ForwardLight = detail && style?.AircraftHeadlights == true ? ForwardLight(a) : AircraftForwardLight.Off,
                Decoration = style == null ? null : Decorate(a,p,style)
            });
        }
        return poses.ToArray();
    }
}
#endif
