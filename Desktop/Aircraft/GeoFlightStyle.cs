#if GEO_PREVIEW
using CommonGeoRenderer;
using System.Numerics;
using Win_AirMap.Models;


namespace Win_JapanMap.Aircraft;

internal sealed partial class GeoAircraftAdapter
{
    internal static FlightStyle Style(AircraftDisplayOptions options, AppSettings app, bool airport = false)
    {
        var wide = airport ? options.Airport : options.Wide;
        var sky = Colour(app.SkyColor);
        var rendering = DesktopApp.Rendering;
        return new()
        {
            AircraftSize=(float)(airport?app.AirportAircraftSize:app.WideAircraftSize),
            GroundSize=(float)(airport?app.AirportGroundAircraftSize:app.WideGroundAircraftSize),
            FarPixels=(float)(airport?app.AirportAircraftFarSizePixels:app.WideAircraftFarSizePixels),
            AircraftHeadlights=rendering.AircraftHeadlightsEnableBit,
            AircraftCabinLights=rendering.AircraftCabinLightsEnableBit,
            AircraftGear=rendering.AircraftGearEnableBit,
            AirlineLivery=rendering.AirlineLiveryEnableBit,
            Atmosphere=rendering.AtmosphereEnableBit,
            StarrySky=rendering.StarrySkyEnableBit,
            StarCount=rendering.StarCount,
            Haze=rendering.Haze,
            TerrainHaze=rendering.TerrainHaze,
            TaxiwayLights=rendering.TaxiwayLightsEnableBit,
            BuildingCulling=rendering.BuildingCullingEnableBit,
            CacheBackground=rendering.CacheBackgroundEnableBit,
            AdaptivePreload=rendering.AdaptivePreloadEnableBit,
            TaxiwaySpread=rendering.TaxiwaySpreadPercent / 100f,
            TaxiwayDimming=rendering.TaxiwayDimmingPercent / 100f,
            MapQualityPercent=DesktopApp.Scenery.MapQualityEnableBit ? DesktopApp.Scenery.SsaaPercent : 0,
            BatchGroundLights=DesktopApp.Scenery.AviationLightBatchEnableBit,
            BuildingWindows=DesktopApp.Scenery.Lighting,
            GroundShadows=wide.GroundShadowsEnableBit,
            HighPrecisionModels=wide.HighPrecisionPolygonsEnableBit,
            AltitudeLines=wide.AltitudeLinesEnableBit,
            AltitudeScale=(float)Math.Clamp(app.AltitudeScale,1,20),
            TerrainScale=app.TerrainVisible && (airport?app.EnableAirportGsiTerrain:app.EnableWideGsiTerrain)
                ? (float)app.TerrainExaggeration:0,
            Imagery=app.ImageryVisible,
            Temperature=(float)(airport?app.AirportMapTemperature:app.WideMapTemperature),
            Tint=(float)(airport?app.AirportMapTint:app.WideMapTint),
            Ground = wide.ShowGroundEnableBit, Models = wide.ShowModelsEnableBit,
            Labels = wide.ShowLabelsEnableBit, StableLabels = wide.StableLabelsEnableBit,
            Readable = options.ReadableLabelsEnableBit, Lights = wide.AviationLightsEnableBit,
            GeographicFont = app.GeographicLabelFontSize,
            GeographicLabelLimit = app.FineMapLabelCount,
            Trails = wide.ShowTrailsEnableBit, Font = (float)(airport ? app.AirportInfoFontSize : app.WideInfoFontSize),
            TrailWidth = (float)(airport ? app.AirportTrailWidthScale : app.WideTrailWidthScale), TrailBrightness = (float)app.TrailBrightness,
            Amd = app.UseAmdCompatibleTrails, Departure = (float)app.DepartureTrailColorBlend,
            Landing = (float)app.LandingTrailColorBlend, Taxi = (float)app.GroundTrailColorBlend,
            Night = app.NightLightingEnableBit, ForceNight = app.NightLightingForceNightEnableBit,
            Auto = app.SkyBrightnessAuto, Sky = new(sky.X,sky.Y,sky.Z),
            Brightness = (float)app.SkyBrightness, DaySky = (float)app.SkyBrightnessDay,
            NightSky = (float)app.SkyBrightnessNight, Gain = (float)(airport ? app.AirportMapGain : app.WideMapGain),
            MinGain = (float)(airport ? app.AirportMapGainMin : app.WideMapGainMin), Contrast = (float)(airport ? app.AirportMapContrast : app.WideMapContrast),
            Saturation = (float)(airport ? app.AirportMapSaturation : app.WideMapSaturation), Gamma = (float)(airport ? app.AirportMapGamma : app.WideMapGamma),
            Darkness = (float)app.NightUnlitDarknessPercent / 100,
            City = (float)app.NightCityLightIntensityPercent / 100, Airport = (float)app.NightAirportLightIntensityPercent / 100,
            CitySpread = (float)app.NightCityLightSpreadPercent / 100, AirportSpread = (float)app.NightAirportLightSpreadPercent / 100,
            Dimming = (float)app.NightDistanceDimmingPercent / 100
        };
    }

    private sealed class History(IReadOnlyList<RenderedTrackPoint> points, FlightStyle style,
        AircraftDisplayState state, Vector4 color, bool scheduled, double? vertical) : ITrail
    {
        public long PositionVersion => (points as RenderedTrackSnapshot)?.Version ?? 0;
        public int Count => points.Count;
        public TrailPoint this[int index]
        {
            get
            {
                var p = points[index];
                bool departure = state is AircraftDisplayState.DepartureCandidate or AircraftDisplayState.TakeoffRoll
                    or AircraftDisplayState.ClimbOut || state == AircraftDisplayState.UnknownAirborne && (p.VRateFtMin ?? vertical) > 100;
                bool ground = p.IsGround && !scheduled;
                var tint = ground ? new Vector4(1,.761f,.278f,1) : color;
                float mix = ground ? style.Taxi : departure ? style.Departure : style.Landing;
                var rgb = Vector4.Lerp(Vector4.One,tint,mix) * style.TrailBrightness;
                float age = (index+1f) / points.Count;
                rgb.W = style.Amd ? .78f + age*.12f : .14f + age*.68f;
                return new(p.Lon,p.Lat,(p.AltitudeFt ?? 0)*.3048,p.IsGround,rgb);
            }
        }
    }

    private sealed record Label(long Slot, string Source, string Identity, bool Readable, string Text,
        int PrimaryRows, string? Altitude, string? Speed, bool Estimated = false);
    private readonly Dictionary<string,Label> labels = new();

    private static string StripSource(string value)
    {
        var line = value.Trim();
        return line.StartsWith("FR24:",StringComparison.OrdinalIgnoreCase) ||
               line.StartsWith("FR24 ",StringComparison.OrdinalIgnoreCase)
            ? line[5..].TrimStart() : line;
    }

    private static bool Operational(string line,string state) =>
        line.Equals(state,StringComparison.OrdinalIgnoreCase) ||
        line.Equals("possible go-around",StringComparison.OrdinalIgnoreCase) ||
        line.Length >= 3 && (line.Length == 3 || !char.IsLetterOrDigit(line[3])) &&
        line[..3].ToUpperInvariant() is "ARR" or "DEP" or "GND" or "ETA" or "ETD" or "STA" or "STD" or "ATA" or "ATD";

    internal static string BuildReadableAircraftDetails(RenderedAircraft aircraft)
    {
        var lines = aircraft.DetailsText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var typeName = AircraftTypeDisplayNameResolver.Resolve(aircraft.TypeCode);
        return string.Join('\n', lines.Select(line =>
            string.Equals(line, aircraft.TypeCode, StringComparison.OrdinalIgnoreCase) ? typeName :
            string.Equals(line, aircraft.TypeCode + "★", StringComparison.OrdinalIgnoreCase)
                || string.Equals(line, aircraft.TypeCode + "（予定）", StringComparison.OrdinalIgnoreCase) ? typeName + "★" : line));
    }

    // Live data and older recordings both use separate "Alt:" and "Spd:" lines.
    private static string? CompactMeasurement(string line, string? cached)
    {
        var value = line.AsSpan(4).Trim();
        if (value.IsEmpty || value.SequenceEqual("--")) return null;
        return cached ?? value.ToString().Replace(" ", "");
    }

    private Label LabelFor(RenderedAircraft a, bool readable, uint phase, bool vehicle)
    {
        long slot = (Environment.TickCount64 + phase*61)/1000;
        if (vehicle)
        {
            // Many vehicles broadcast the identical TEST callsign. Keep the
            // address visible instead of showing a row of indistinguishable cars.
            var name = StripSource(a.Flight);
            if (name.Length == 0 || name.StartsWith("TEST",StringComparison.OrdinalIgnoreCase)
                || name is "GND" or "GRND" or "VEH" || name.AsSpan().Trim('@').IsEmpty)
                name = StripSource(string.IsNullOrWhiteSpace(a.ICAO) ? a.Key : a.ICAO);
            if (labels.TryGetValue(a.Key,out var previous) && previous.Slot == slot &&
                previous.Source == "airport-vehicle" && previous.Identity == name && previous.Readable == readable)
                return previous;
            var speed = a.GroundSpeedKt is { } kt && double.IsFinite(kt) && kt >= 0 ? $"{kt:0}kt" : null;
            var text = $"点検車 {name}" + (speed == null ? "" : "\n" + speed);
            if (labels.Count>=4096) labels.Clear();
            return labels[a.Key] = new(slot,"airport-vehicle",name,readable,text,1,null,speed);
        }

        var raw = string.IsNullOrWhiteSpace(a.DetailsText) ? a.Label : a.DetailsText;
        var identity = !string.IsNullOrWhiteSpace(a.Flight) ? a.Flight : !string.IsNullOrWhiteSpace(a.ICAO) ? a.ICAO : a.Key;
        labels.TryGetValue(a.Key,out var old);
        if (old?.Slot != slot || old.Identity != identity || old.Readable != readable || old.Estimated != a.IsPositionEstimated) old = null;
        if (old?.Source == raw && old != null) return old;
        string? alt=null, spd=null;
        var source = readable && !string.IsNullOrWhiteSpace(a.DetailsText)
            ? BuildReadableAircraftDetails(a) : raw;
        var primary = new List<string>();
        var details = new List<string>();
        bool header = true;
        foreach (string item in source.Replace("（予定）","★").Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
        {
            string line=StripSource(item);
            if (line.Length == 0) continue;
            bool isAlt=line.StartsWith("Alt:",StringComparison.OrdinalIgnoreCase);
            bool isSpeed=line.StartsWith("Spd:",StringComparison.OrdinalIgnoreCase);
            if (isAlt || isSpeed)
            {
                header=false;
                if (isAlt) alt=CompactMeasurement(line,old?.Altitude);
                else spd=CompactMeasurement(line,old?.Speed);
                continue;
            }
            if (!readable) { primary.Add(line); continue; }
            if (Operational(line,a.DisplayStateText)) { header=false; continue; }
            if (line.Contains("->") || line.Contains('[')) header=false;
            if (header && primary.Count < (primary.FirstOrDefault()=="政府専用機" ? 3 : 2)) primary.Add(line);
            else if (details.Count==0) details.Add(line);
        }
        if (primary.Count==0) primary.Add(StripSource(identity));
        if (a.IsPositionEstimated) primary[0] += "（推定）";
        var measurements = alt == null ? spd : spd == null ? alt : $"{alt} {spd}";
        if (measurements != null) (readable ? details : primary).Add(measurements);
        if (labels.Count>=4096) labels.Clear();
        return labels[a.Key]=new(slot,raw,identity,readable,string.Join('\n',primary.Concat(details)),primary.Count,alt,spd,a.IsPositionEstimated);
    }
    private AircraftDecoration Decorate(RenderedAircraft a, AircraftRenderingPresentation model, FlightStyle style)
    {
        var color = Colour(!string.IsNullOrWhiteSpace(a.DisplayColor) ? a.DisplayColor :
            a.IsGround ? "#ffc247" : a.VRateFtMin > 100 ? "#2ee66b" : "#38d6ff");
        uint phase = FlightLighting.Phase(a.Key);
        var layout = AircraftMeshFactory.GetAviationLightLayout(model.AircraftShapeKey);
        var label = style.Labels ? LabelFor(a,style.Readable,phase,ReferenceEquals(model,InspectionVehicle)) : null;
        bool scheduled = a.DisplayState is not (AircraftDisplayState.Ground or AircraftDisplayState.UnknownAirborne or AircraftDisplayState.FilteredOut);
        ITrail? Trail(IReadOnlyList<RenderedTrackPoint> points) => style.Trails && points.Count > 0
            ? new History(points,style,a.DisplayState,color,scheduled,a.VRateFtMin) : null;
        return new(label?.Text ?? "",color,Trail(a.GeoTrackPoints),null,
            new((float)layout.WingtipForwardRatio,(float)layout.WingtipHalfSpanRatio,
                (float)layout.BeaconForwardRatio,(float)layout.FuselageHalfHeightRatio),
            phase,(float)Math.Clamp(a.DisplayOpacity,.1,1),model.IsHelicopterLabelOnly,label?.PrimaryRows ?? 1);
    }
}
#endif
