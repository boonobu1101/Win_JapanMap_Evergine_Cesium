namespace Win_AirMap.Models;

public enum EnhancedInterpolationMode
{
    None,
    Descent,
    GroundBoost
}

public sealed class AircraftState
{
    internal Win_JapanMap.Aircraft.AircraftObjectClassification SurfaceKind { get; set; }
    internal bool IsAirportVehicle => SurfaceKind == Win_JapanMap.Aircraft.AircraftObjectClassification.AirportVehicle;
    internal Services.AircraftRepository.ForecastState? Forecast { get; set; }
    internal Services.RunwayLandingCorrection? RunwayLanding { get; set; }
    internal double? RunwaySurfaceAltitudeFt { get; set; }
    internal object SyncRoot { get; } = new();
    internal Services.AircraftVisibilityPreFilter.Inputs? FilterInputs { get; set; }
    internal AircraftVisibilityPreFilterResult FilterResult { get; set; }
    internal (string Flight, string Company, bool Ground, AirlineType Type) Airline { get; set; }
    internal AirportScheduleCandidates? ScheduleCandidates { get; set; }
    internal RenderedTrackSnapshot? CachedGeoTrail { get; set; }
    internal AircraftInterpolationFocus? DisplayTrailFocus { get; set; }
    internal double? DisplayTrailOrbitDelaySeconds { get; set; }
    internal int DisplayTrailSeedRetentionSeconds { get; set; }
    public string Key { get; init; } = "";
    public string ICAO { get; set; } = "";
    public string Flight { get; set; } = "";
    public string OriginAirportCode { get; set; } = "";
    public string DestinationAirportCode { get; set; } = "";
    public string DivertedToAirportCode { get; set; } = "";
    public DateTime RouteTime { get; set; } = DateTime.MinValue;
    public string Reg { get; set; } = "";
    public string TypeCode { get; set; } = "";
    public string Category { get; set; } = "";
    public bool? IsMilitary { get; set; }
    public string Squawk { get; set; } = "";
    public double? AltitudeFt { get; set; }
    public double? GroundSpeedKt { get; set; }
    public double? TrackDeg { get; set; }
    public double? VRateFtMin { get; set; }
    public double? Lat { get; set; }
    public double? Lon { get; set; }
    public double? DistanceNm { get; set; }
    public bool IsGround { get; set; }
    // A relay can stamp a new capture time on the same coordinates repeatedly.
    internal DateTime LastValidFixTime { get; set; }
    public DateTime PositionTime { get; set; } = DateTime.MinValue;
    public DateTime DataTime { get; set; } = DateTime.MinValue;
    public DateTime LastSeen { get; set; } = DateTime.MinValue;
    public Dictionary<string, DateTime> Sources { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal string? AllSourcesText { get; set; }
    public List<AircraftSample> Samples { get; } = [];
    // Updated together with Samples under SyncRoot, also for late and equal-time fixes.
    internal int GroundSampleCount { get; set; }
    internal bool HasGroundTransition => GroundSampleCount != 0 && GroundSampleCount != Samples.Count;
    public List<RenderedTrackPoint> DisplayTrackHistory { get; } = [];
    private HashSet<string>? _processedTrajectoryTransitions;
    public HashSet<string> ProcessedTrajectoryTransitions => LazyInitializer.EnsureInitialized(
        ref _processedTrajectoryTransitions, static () => new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    public DateTime FlightTime { get; set; } = DateTime.MinValue;
    public DateTime AltTime { get; set; } = DateTime.MinValue;
    public DateTime SpeedTime { get; set; } = DateTime.MinValue;
    public DateTime GroundTime { get; set; } = DateTime.MinValue;
    public int UpdateCount { get; set; }
    public EnhancedInterpolationMode EnhancedInterpolationMode { get; set; }
    public DateTime EnhancedInterpolationLastUpdate { get; set; } = DateTime.MinValue;
    public double EnhancedInterpolationOffsetFt { get; set; }
    public bool LandingAltitudeInterpolationActive { get; set; }
    public bool LandingAltitudeTouchdownSuppressed { get; set; }
    public DateTime LandingAltitudeTouchdownTime { get; set; } = DateTime.MinValue;
    public string LandingAltitudeAirportCode { get; set; } = "";
    public double LandingAltitudeRunwayLatitude { get; set; }
    public double LandingAltitudeRunwayLongitude { get; set; }
    public double LandingAltitudeAirportElevationFt { get; set; }
    public double LandingAltitudeSlopeFtPerNm { get; set; }
    public double LandingAltitudeAnchorDistanceNm { get; set; }
    public double LandingAltitudeAnchorFt { get; set; }
    public double LandingAltitudeLastDistanceNm { get; set; }
    public double LandingAltitudeLastCorrectedFt { get; set; }
    public DateTime LandingAltitudeLastUpdate { get; set; } = DateTime.MinValue;
    public DateTime FocusedDisplayTime { get; set; } = DateTime.MinValue;
    public double? FocusedDisplayLat { get; set; }
    public double? FocusedDisplayLon { get; set; }
    public double? FocusedDisplayAltitudeFt { get; set; }
    public double? FocusedDisplayTrackDeg { get; set; }
    public DateTime DisplayTrailResetTime { get; set; } = DateTime.MinValue;
    public AircraftDisplayState DisplayState { get; set; } = AircraftDisplayState.UnknownAirborne;
    public double? LastDisplayDistanceNm { get; set; }
    public string OperationalPhaseAirportCode { get; set; } = "";
    public DateTime OperationalPhaseEvidenceTime { get; set; } = DateTime.MinValue;
}
