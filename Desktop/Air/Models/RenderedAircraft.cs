using System.Numerics;

namespace Win_AirMap.Models;

public sealed class RenderedAircraft
{
    private static readonly AircraftVisualProfile DefaultProfile = new("#f4f6f7", "#d6dde1", "#7b8790", "#b6c2c9", "#ffffff");
    public string Key { get; init; } = "";
    public string ICAO { get; init; } = "";
    public string Flight { get; init; } = "";
    public string OriginAirportCode { get; init; } = "";
    public string DestinationAirportCode { get; init; } = "";
    // Separate received route from schedule and label enrichment.
    internal string? ReceivedFlight { get; init; }
    internal string RouteFlight => string.IsNullOrWhiteSpace(ReceivedFlight) ? Flight : ReceivedFlight;
    internal string ReceivedDestination { get; init; } = "";
    internal string ReceivedOrigin { get; init; } = "";
    public string DivertedToAirportCode { get; init; } = "";
    public string Reg { get; init; } = "";
    public string TypeCode { get; init; } = "";
    public string LabelMetadataSource { get; init; } = "";
    public string Category { get; init; } = "";
    // Resolved at ingestion, before optional flight metadata is applied.
    internal Win_JapanMap.Aircraft.AircraftObjectClassification? SurfaceKind { get; init; }
    public bool? IsMilitary { get; init; }
    public string CompanyText { get; init; } = "";
    public AirlineType AirlineType { get; init; } = AirlineType.Generic;
    public AircraftVisualProfile VisualProfile { get; init; } = DefaultProfile;
    public string AircraftModelKey { get; init; } = "Generic";
    public bool IsForceShown { get; init; }
    public AircraftDisplayState DisplayState { get; init; } = AircraftDisplayState.UnknownAirborne;
    public string DisplayStateText { get; init; } = "";
    public string DisplayColor { get; init; } = "#38d6ff";
    public double DisplayOpacity { get; init; } = 1;
    // Active runway extrapolation only. IsPositionEstimated also includes recovery.
    internal bool IsLandingForecast { get; init; }
    public bool IsPositionEstimated { get; init; }
    public bool AvoidNewTracking { get; init; }
    public double PositionOpacity { get; init; } = 1;
    internal bool CanStartTracking => !AvoidNewTracking && PositionOpacity > 0 && double.IsFinite(PositionOpacity);
    public bool IsScheduleMatched { get; init; }
    public string ScheduleFlightNumber { get; init; } = "";
    public string ScheduleRouteText { get; init; } = "";
    public string ScheduleTimeText { get; init; } = "";
    public double Lat { get; init; }
    public double Lon { get; init; }
    public Vector3 Position { get; init; }
    public double? AltitudeFt { get; init; }
    public double? RunwaySurfaceAltitudeFt { get; init; }
    public double? GroundSpeedKt { get; init; }
    public double? GroundSpeedChangeKt { get; init; }
    public double? TrackDeg { get; init; }
    public double? VRateFtMin { get; init; }
    public bool IsGround { get; init; }
    // Live rendering reads DetailsText. Compose its duplicate multi-line label only
    // for consumers that need it, such as recording. Preserve labels read from disk.
    internal string? LabelTitle { get; init; }
    private string? _label;
    public string Label
    {
        get
        {
            if (_label is { } existing) return existing;
            if (LabelTitle is null) return "";
            var label = $"{LabelTitle}\n{DetailsText}";
            return Interlocked.CompareExchange(ref _label, label, null) ?? label;
        }
        init => _label = value;
    }
    public string DetailsText { get; init; } = "";
    public string SourceText { get; init; } = "";
    public double AgeSeconds { get; init; }
    public double PositionAgeSeconds { get; init; }

    public bool IsFresh(double maxAgeSeconds) =>
        double.IsFinite(AgeSeconds) && AgeSeconds >= 0 && AgeSeconds <= maxAgeSeconds
        && double.IsFinite(PositionAgeSeconds) && PositionAgeSeconds >= 0 && PositionAgeSeconds <= maxAgeSeconds;

    public double? DistanceNm { get; init; }
    public IReadOnlyList<Vector3> TrackPoints { get; init; } = [];
    public IReadOnlyList<RenderedTrackPoint> GeoTrackPoints { get; set; } = [];
    public IReadOnlyList<RenderedTrackPoint> PatternGeoTrackPoints { get; init; } = [];
    public string PatternKind { get; init; } = "";

    public string AltitudeText => IsGround ? "" : AltitudeFt is null ? "" : $"{AltitudeFt.Value:0}";
    public string SpeedText => GroundSpeedKt is null ? "" : $"{GroundSpeedKt.Value:0.0}";
    public string TrackText => TrackDeg is null ? "" : $"{TrackDeg.Value:0.0}";
}
