#if GEO_PREVIEW
using System.Numerics;
using CommonGeoRenderer;
using Win_AirMap.Models;
using Win_AirMap.Services;

namespace Win_JapanMap.Aircraft;

internal sealed partial class GeoAircraftAdapter
{
    private readonly Dictionary<(string Shape, bool Ground, bool HighPrecision), AircraftGeometry> models = new();
    private readonly Dictionary<AircraftVisualProfile, Vector4[]> palettes = new();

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

    internal AircraftPose[] ConvertFrame(IReadOnlyList<RenderedAircraft> frame, bool byType, FlightStyle? style = null)
    {
        var poses = new List<AircraftPose>(frame.Count);
        foreach (var a in frame)
        {
            if (!double.IsFinite(a.Lat + a.Lon) || Math.Abs(a.Lat) > 85 || Math.Abs(a.Lon) > 180 ||
                a.DisplayOpacity <= 0 || (!a.IsGround && a.AltitudeFt == null)) continue;
            double feet = a.IsGround ? a.RunwaySurfaceAltitudeFt ?? a.AltitudeFt ?? 0 : a.AltitudeFt!.Value;
            if (!double.IsFinite(feet)) continue;
            var p = Resolve(a, byType);
            if ((p.IsHelicopterLabelOnly && style?.Labels != true) || (a.IsGround && style?.Ground == false)) continue;
            var key = (p.AircraftShapeKey, false, style?.HighPrecisionModels ?? true);
            if (!models.TryGetValue(key, out var model))
                models[key] = model = AircraftMeshFactory.NativeGeometry(key.Item1, key.Item2,key.Item3);
            var v = a.IsGround && !p.UsesAirliner3DModel
                ? AircraftMeshFactory.GetProfile(AirlineClassifier.Classify(a.Flight,a.CompanyText,false),false)
                : p.VisualProfile;
            if (!palettes.TryGetValue(v, out var palette))
                palettes[v] = palette = [Colour(v.FuselageColor), Colour(v.WingColor), Colour(v.TailColor),
                    Colour(v.AccentColor), Colour(v.LightColor), Colour("#081018"),
                    Colour(string.IsNullOrWhiteSpace(v.HorizontalTailColor) ? v.WingColor : v.HorizontalTailColor)];
            poses.Add(new(a.Key, a.Lon, a.Lat, feet * .3048,
                a.TrackDeg is double track && double.IsFinite(track) ? track : 0, a.IsGround, model, palette)
            {
                RunwayMetres = a.RunwaySurfaceAltitudeFt * .3048,
                Decoration = style == null ? null : Decorate(a,p,style)
            });
        }
        return poses.ToArray();
    }
}
#endif
