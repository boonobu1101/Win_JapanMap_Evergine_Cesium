using System.Text.Json.Serialization;
using Win_AirMap.Infrastructure;

namespace Win_AirMap.Models;

public sealed record AircraftInterpolationFocus(
    double Latitude,
    double Longitude,
    double RadiusNm,
    double? DisplayDelaySeconds = null);

public sealed class AppSettings : ObservableObject
{
    private readonly HimaPinpSettings _himaPinp = new();
    public HimaPinpSettings HimaPinp
    {
        get => _himaPinp;
        init => _himaPinp = value ?? new();
    }

    private readonly FlightPredictionSettings _flightPrediction = new();
    public FlightPredictionSettings FlightPrediction
    {
        get => _flightPrediction;
        init => _flightPrediction = value ?? new();
    }

    private readonly LandingPredictionSettings _landingPrediction = new();
    public LandingPredictionSettings LandingPrediction
    {
        get => _landingPrediction;
        init => _landingPrediction = value ?? new();
    }

    private double _centerLat = 35.55;
    private double _centerLon = 139.78;
    private double _radiusNm = 25;
    private double _fetchRadiusMultiplier = 1.5;
    private int _maxAgeSeconds = 120;
    private int _pollAdsbFiSeconds = 5;
    private int _pollAdsbLolSeconds = 10;
    private int _pollOpenSkySeconds = 20;
    private int _pollAdsbOneSeconds = 60;
    private int _pollFr24RelaySeconds = 5;
    private bool _enableAdsbFi = true;
    private bool _enableAdsbLol = true;
    private bool _enableOpenSky = true;
    private bool _enableAdsbOne;
    private bool _enableFr24Relay;
    private string _fr24RelayUrl = "http://127.0.0.1:8789/api/fr24/latest";
    private int _fr24RelayStaleSeconds = 180;
    private int _timeoutSeconds = 5;
    private int _errorCooldownSeconds = 30;
    private int _maxCooldownSeconds = 1800;
    private bool _enableInterpolation = true;
    private bool _enableEnhancedInterpolation;
    private bool _landingAltitudeInterpolationEnableBit;
    private bool _runwayLandingCorrectionEnableBit;
    private double _displayDelaySeconds = 8;
    private bool _showTrails = true;
    private int _trailRetentionSeconds = 90;
    private bool _useAmdCompatibleTrails;
    private bool _useAmdSmoothMotion;
    private bool _enableAmdTrailDistanceStyle;
    private bool _enableCameraMoveAircraftThrottle;
    private bool _enableAirportPerformanceFilter;
    private bool _enableAircraftModelLibraryCache;
    private bool _enableAirportLabelPlacementThrottle;
    private bool _enableAirportArrivalShortLabels;
    private bool _enableAircraftLabelOverlapAvoidance;
    private double _landingTrailColorBlend = 0.65;
    private double _departureTrailColorBlend = 0.65;
    private double _groundTrailColorBlend = 0.65;
    private double _trailBrightness = 1.0;
    private double _wideTrailWidthScale = 1.0;
    private double _airportTrailWidthScale = 1.0;
    private bool _useWideTrajectoryPatterns;
    private bool _useAirportTrajectoryPatterns;
    private bool _showGround = true;
    private bool _hideGroundTest;
    private bool _showLabels = true;
    private bool _enableGeographicLabels = true;
    private bool _groundMapLabelsEnableBit = true;
    private bool _fineMapLabelsEnableBit;
    private int _geographicLabelFontSize = 18;
    private int _fineMapLabelCount = 100;
    private int _fineMapLabelsUpdateIntervalSeconds = 1;
    private bool _showAircraft3DModels = true;
    private bool _showCompanyTextLabels;
    private bool _enableWideAirlineStyleMarks = true;
    private bool _enableAirportAirlineStyleMarks = true;
    private AirlineStyleMarkMode _airlineStyleMarkMode = AirlineStyleMarkMode.FloatingLabel;
    private double _airlineStyleMarkScale = 1;
    private bool _useAirlineColorFallback = true;
    private bool _showCompanyTextWhenNoStyleMark = true;
    private bool _showAltitudeReference = true;
    private bool _enableFlightAwareScheduleFilter = true;
    private int _flightAwareRefreshSeconds = 60;
    private bool _showUnmatchedAirborne = true;
    private UnmatchedAirborneMode _unmatchedAirborneMode = UnmatchedAirborneMode.DimGray;
    private int _arrivalWindowBeforeMinutes = 90;
    private int _arrivalWindowAfterMinutes = 120;
    private int _departureWindowBeforeMinutes = 60;
    private int _departureWindowAfterMinutes = 120;
    private double _departureClimbThresholdFt = 50;
    private double _finalApproachDistanceNm = 10;
    private double _finalApproachAltitudeFt = 4000;
    private double _groundAltitudeThresholdFt = 50;
    private bool _e190AircraftBlockEnableBit;
    private bool _enableBroadHelicopterBlock;
    private bool _governmentMilitaryAircraftBlockEnableBit = true;
    private bool _enableHelicopterRegistrationWildcardBlock;
    private string _specialAircraftRegex = @"^(?:JF001|JF002|JF01|JF02|JAF001|JAF002|JAF01|JAF02|CYGNUS01|CYGNUS02|801111|801112|A65B81|A66548)$";
    private string _helicopterTypeCodeRegex = @"^(?:B430|R22|R44|R66|B06|B06T|B407|B212|B412|BK17|EC20|EC25|EC30|EC35|EC45|AS50|AS55|A109|A119|A139|A169|A189|AW109|AW119|AW139|AW169|AW189|H60|H160|S76|S92|BALL|GLID|GYRO|SHIP|PARA|PPAR|ULAC|UAV|UHEL)$";
    private string _helicopterBlockRegexStrict = @"^(?:JA14TD|JA24HB|JA119E|JA119G|JA01FD|JA119Y|JA71KT|JA62HC|JA03MP|JA11MP|JA12MP|JA13MP|JA14MP|JA15MP|JA17MP|JA18MP|JA32MP|JA34MP|JA35MP|JA36MP|JA01KF|JA02KF|JA131Y|JA152Y|JA03CF|JA119C|JA31KN|JA31AR|JA689A|JA690A|JA691A|JA692A|JA6937|JA22NF|JA18RK|MH689|MH690|MH691|MH692|863B51|84BD31|84792D)$";
    private string _helicopterBlockRegexBroad = @"^(?:JA\d{2}MP|JA\d{2}TD|JA\d{2}HB|JA\d{2}HC|JA\d{2}KT|JA\d{2}FD|JA\d{2}KF|JA\d{3}Y|JA\d{2}CF|JA119[A-Z]|JA\d{2}AR|JA\d{2}KN)$";
    private string _helicopterRegistrationWildcardPatterns = "JA***H;JA505V";
    private bool _fr24RawDataRecordingEnableBit;
    private bool _derivedDataRecordingEnableBit;
    private string _dataRecordingFolder = @"D:\_codex\Win_AirMap\Data";
    private int _dataRecordingSnapshotSeconds = 5;
    private int _dataRecordingArchiveMinutes = 15;
    private string _dataPlaybackFile = "";
    private double _dataPlaybackSpeed = 1;
    private bool _replayInsteadOfFr24EnableBit = true;
    private bool _enableYouTubeChatRelayEvents;
    private string _youTubeChatRelayEventFile = @"D:\_codex\Win_JapanMap\AirMap\YouTubeRelay\events.jsonl";
    private int _youTubeChatRelayMinAircraftEventSeconds = 60;
    private bool _enableYouTubeChatCameraControl;
    private string _youTubeChatCameraCommandFile = @"D:\_codex\Win_JapanMap\AirMap\YouTubeRelay\commands.jsonl";
    private int _youTubeChatCameraScheduleIntervalMinutes = 60;
    private int _youTubeChatCameraScheduleStartMinute;
    private int _youTubeChatCameraScheduleStartSecond;
    private int _youTubeChatCameraAcceptWindowSeconds = 60;
    private double _youTubeChatCameraMoveSeconds = 5;
    private string _youTubeChatCameraTarget = "Both";
    private bool _youTubeChatCameraAllowModerators = true;
    private string _youTubeChatCameraAllowedUsers = "";
    private bool _enableMlitRunwayCameraSwitch;
    private int _mlitRunwayCheckMinutes = 30;
    private int _mlitRunwaySwitchDelayMinutes = 30;
    private string _mlitRunwayCameraLdg22_23 = "Manual";
    private string _mlitRunwayCameraLdg16L_16R = "Manual";
    private string _mlitRunwayCameraLdg34L_34R = "Manual";
    private string _mlitRunwayCameraLdg34R = "Manual";
    private bool _enableRemoteControl = true;
    private int _remoteControlPort = 8787;
    private string _remoteControlSaveFolder = @"D:\_codex\Win_JapanMap\AirMap\Remote";
    private string _remoteControlPhotoPassword = "airmap";
    private bool _enableRemoteRenderReset = true;
    private bool _enableRemoteWebViewHardReset = true;
    private bool _enableRemoteAppRestart;
    private bool _enableRemoteFr24Restart;
    private bool _enablePlateauBuildings = true;
    private bool _enableGsiTerrain = true;
    private bool _enableWideGsiTerrain = true;
    private bool _enableAirportGsiTerrain = true;
    private bool _enableAirportPinP;
    private double _airportPinPX = 24;
    private double _airportPinPY = 48;
    private double _airportPinPWidth = 720;
    private double _airportPinPHeight = 420;
    private bool _enableWideForegroundImageOverlay;
    private bool _useSatelliteImagery = true;
    private string _imageryProvider = CesiumMapSettings.ExistingImageryProvider;
    private string _esriApiKey = "";
    private bool _syncCesiumCamera = true;
    private bool _enableIdleCameraBmpSnapshot;
    private bool _releaseDemCacheDuringIdleSnapshot;
    private double _idleCameraBmpSnapshotSeconds = 6;
    private double _terrainExaggeration = 1;
    private double _wideForegroundImageRadiusNm = 3;
    private double _wideForegroundImageOffsetXNm;
    private double _wideForegroundImageOffsetYNm;
    private double _wideForegroundImageGain = 0.65;
    private double _wideForegroundImageGainMin = 0.65;
    private double _wideForegroundImageContrast = 1;
    private double _wideForegroundImageSaturation = 1;
    private double _wideForegroundImageHueDeg;
    private double _wideForegroundImageGamma = 1;
    private int _wideForegroundImageZoomLevel = 15;
    private int _demCacheLimit = 512;
    private bool _persistentMapCacheEnableBit = true;
    private bool _persistentMapCacheWriteEnableBit;
    private int _persistentMapCacheLimitGb = 250;
    private int _persistentMapCacheRefreshDays = 30;
    private double _wideViewRadiusNm = 38;
    private double _airportViewRadiusNm = 5;
    private double _wideMapGain = 1.28;
    private double _wideMapGainMin = 0.55;
    private double _wideMapContrast = 1.12;
    private double _wideMapSaturation = 1.12;
    private double _wideMapGamma = 0.92;
    private double _wideMapTemperature;
    private double _wideMapTint;
    private double _airportMapGain = 1.28;
    private double _airportMapGainMin = 0.55;
    private double _airportMapContrast = 1.12;
    private double _airportMapSaturation = 1.12;
    private double _airportMapGamma = 0.92;
    private double _airportMapTemperature;
    private double _airportMapTint;
    private string _skyColor = "#AEBBC3";
    private double _skyBrightness = 1;
    private bool _skyBrightnessAuto;
    private bool _nightLightingEnableBit;
    private bool _nightLightingForceNightEnableBit;
    private double _nightCityLightIntensityPercent = 150;
    private double _nightCityLightSpreadPercent = 160;
    private double _nightUnlitDarknessPercent = 50;
    private double _nightAirportLightIntensityPercent = 100;
    private double _nightAirportLightSpreadPercent = 125;
    private double _nightDistanceDimmingPercent;
    private double _skyBrightnessDay = 1;
    private double _skyBrightnessNight = 0.12;
    private double _wideInfoFontSize = 13;
    private double _airportInfoFontSize = 13;
    private double _viewpointPlaybackSeconds = 60;
    private double _viewpointPlaybackHoldSeconds;
    private double _viewpointSelectionMoveSeconds = 5;
    private double _viewpointMovePitchDownDeg = 8;
    private bool _enableViewStartOrbit360;
    private double _viewpointOrbitSeconds = 120;
    private double _viewpointOrbitTimerMinutes = 30;
    private string _viewpointOrbitCell = "A1";
    private double _manualAircraftOrbitSpeedDegPerSecond = 3;
    private bool _enableJapan3DMapMode;
    private string _cesiumIonToken = "";
    private string _mapMode = CesiumMapSettings.DefaultMode;
    private List<string> _plateauTilesetUrls = [];
    private string _initialCameraPreset = CameraPreset.HanedaWide;
    private bool _buildingsVisible = true;
    private bool _terrainVisible = true;
    private bool _imageryVisible = true;
    private double _maxScreenSpaceError = 8;
    private bool _enableDynamicScreenSpaceError = true;
    private bool _enableBackgroundCaptureMode;
    private bool _enableCesiumWorldSkyControl;
    private bool _enableCesiumWorldGlobeLighting;
    private string _plateauTilesetUrl = "https://api.plateauview.mlit.go.jp/datacatalog/3dtiles/13111-bldg-maxlod2-latest/tileset.json";
    private string _gsiStandardImageryUrl = "https://cyberjapandata.gsi.go.jp/xyz/std/{z}/{x}/{y}.png";
    private string _gsiSatelliteImageryUrl = "https://cyberjapandata.gsi.go.jp/xyz/seamlessphoto/{z}/{x}/{y}.jpg";
    private string _gsiDemUrl = "https://cyberjapandata.gsi.go.jp/xyz/dem/{z}/{x}/{y}.txt";
    private double _altitudeScale = 5;
    private double _aircraftFadeStartKm = 50;
    private double _aircraftFadeEndKm = 100;
    public double AircraftFadeStartKm
    {
        get => _aircraftFadeStartKm;
        set => SetProperty(ref _aircraftFadeStartKm, double.IsFinite(value) ? Math.Clamp(value,0,999) : 50);
    }
    public double AircraftFadeEndKm
    {
        get => _aircraftFadeEndKm;
        set => SetProperty(ref _aircraftFadeEndKm, double.IsFinite(value) ? Math.Clamp(value,1,1000) : 100);
    }

    private double _wideAircraftSize = 1;
    private double _airportAircraftSize = 1;
    private double _wideGroundAircraftSize = 1;
    private double _airportGroundAircraftSize = 1;
    private double _wideAircraftFarSizePixels = 24;
    private double _airportAircraftFarSizePixels = 24;
    private bool _enableAircraftFarLabelHiding = true;
    private double _aircraftLabelMaxDistanceNm = 80;
    private double _aircraftModelOffsetXDeg = -180;
    private double _aircraftModelOffsetYDeg = -180;
    private double _aircraftModelOffsetZDeg = 9;
    private bool _lockSlowGroundHeading = true;
    private double _groundHeadingLockSpeedKt = 5;
    private double _groundHeadingDeg;
    private List<ViewpointRecord?> _wideViewpoints = ViewpointGrid.CreateEmpty();
    private List<ViewpointRecord?> _airportViewpoints = ViewpointGrid.CreateEmpty();
    private ViewpointRecord? _lastWideViewpoint;
    private ViewpointRecord? _lastAirportViewpoint;

    public double CenterLat
    {
        get => _centerLat;
        set => SetProperty(ref _centerLat, value);
    }

    public double CenterLon
    {
        get => _centerLon;
        set => SetProperty(ref _centerLon, value);
    }

    public double RadiusNm
    {
        get => _radiusNm;
        set => SetProperty(ref _radiusNm, Math.Clamp(value, 1, 200));
    }

    public double FetchRadiusMultiplier
    {
        get => _fetchRadiusMultiplier;
        set => SetProperty(ref _fetchRadiusMultiplier, Math.Clamp(value, 1, 3));
    }

    [JsonIgnore]
    public double FetchRadiusNm => RuntimeFetchRadiusNm is > 0 and < 10000
        ? Math.Max(RadiusNm * FetchRadiusMultiplier, RuntimeFetchRadiusNm.Value)
        : RadiusNm * FetchRadiusMultiplier;

    // Temporary coverage requested by an integrated viewer; never overwrite the
    // user's persisted radius or use this value to position the camera.
    [JsonIgnore]
    public double? RuntimeFetchRadiusNm { get; set; }

    // Temporary airport-tour focus areas. They are never persisted. They can
    // smooth the per-frame positions and apply a tour-only playback delay
    // around the current and next stop.
    [JsonIgnore]
    public IReadOnlyList<AircraftInterpolationFocus> RuntimeInterpolationFocusAreas { get; set; } = [];

    // Controlled by JapanMap's existing airport-tour EnableBit, never persisted.
    [JsonIgnore]
    public bool RuntimeAirportTourTrailsEnableBit { get; set; }

    // JapanMap's manual Orbit uses the selected aircraft's own history.
    [JsonIgnore]
    public string? RuntimeAircraftOrbitTrailKey { get; set; }

    [JsonIgnore]
    public string? RuntimePinpTrailKey { get; set; }

    // The independent Airport pane can still require its normal local trails.
    [JsonIgnore]
    public AircraftInterpolationFocus? RuntimeAirportPaneTrailArea { get; set; }

    public int MaxAgeSeconds
    {
        get => _maxAgeSeconds;
        set => SetProperty(ref _maxAgeSeconds, Math.Clamp(value, 10, 3600));
    }

    public int PollAdsbFiSeconds
    {
        get => _pollAdsbFiSeconds;
        set => SetProperty(ref _pollAdsbFiSeconds, Math.Clamp(value, 1, 86400));
    }

    public int PollAdsbLolSeconds
    {
        get => _pollAdsbLolSeconds;
        set => SetProperty(ref _pollAdsbLolSeconds, Math.Clamp(value, 1, 86400));
    }

    public int PollOpenSkySeconds
    {
        get => _pollOpenSkySeconds;
        set => SetProperty(ref _pollOpenSkySeconds, Math.Clamp(value, 1, 86400));
    }

    public int PollAdsbOneSeconds
    {
        get => _pollAdsbOneSeconds;
        set => SetProperty(ref _pollAdsbOneSeconds, Math.Clamp(value, 1, 86400));
    }

    public int PollFr24RelaySeconds
    {
        get => _pollFr24RelaySeconds;
        set => SetProperty(ref _pollFr24RelaySeconds, Math.Clamp(value, 1, 86400));
    }

    public bool EnableAdsbFi
    {
        get => _enableAdsbFi;
        set => SetProperty(ref _enableAdsbFi, value);
    }

    public bool EnableAdsbLol
    {
        get => _enableAdsbLol;
        set => SetProperty(ref _enableAdsbLol, value);
    }

    public bool EnableOpenSky
    {
        get => _enableOpenSky;
        set => SetProperty(ref _enableOpenSky, value);
    }

    public bool EnableAdsbOne
    {
        get => _enableAdsbOne;
        set => SetProperty(ref _enableAdsbOne, value);
    }

    public bool EnableFr24Relay
    {
        get => _enableFr24Relay;
        set => SetProperty(ref _enableFr24Relay, value);
    }

    public string Fr24RelayUrl
    {
        get => _fr24RelayUrl;
        set => SetProperty(ref _fr24RelayUrl, value ?? "");
    }

    public int Fr24RelayStaleSeconds
    {
        get => _fr24RelayStaleSeconds;
        set => SetProperty(ref _fr24RelayStaleSeconds, Math.Clamp(value, 10, 3600));
    }

    public int TimeoutSeconds
    {
        get => _timeoutSeconds;
        set => SetProperty(ref _timeoutSeconds, Math.Clamp(value, 1, 60));
    }

    public int ErrorCooldownSeconds
    {
        get => _errorCooldownSeconds;
        set => SetProperty(ref _errorCooldownSeconds, Math.Clamp(value, 1, 3600));
    }

    public int MaxCooldownSeconds
    {
        get => _maxCooldownSeconds;
        set => SetProperty(ref _maxCooldownSeconds, Math.Clamp(value, 5, 86400));
    }

    public bool EnableInterpolation
    {
        get => _enableInterpolation;
        set => SetProperty(ref _enableInterpolation, value);
    }

    public bool EnableEnhancedInterpolation
    {
        get => _enableEnhancedInterpolation;
        set => SetProperty(ref _enableEnhancedInterpolation, value);
    }

    public bool LandingAltitudeInterpolationEnableBit
    {
        get => _landingAltitudeInterpolationEnableBit;
        set => SetProperty(ref _landingAltitudeInterpolationEnableBit, value);
    }

    public bool RunwayLandingCorrectionEnableBit
    {
        get => _runwayLandingCorrectionEnableBit;
        set => SetProperty(ref _runwayLandingCorrectionEnableBit, value);
    }

    public double DisplayDelaySeconds
    {
        get => _displayDelaySeconds;
        set => SetProperty(ref _displayDelaySeconds, Math.Clamp(value, 0, 180));
    }

    public bool ShowTrails
    {
        get => _showTrails;
        set => SetProperty(ref _showTrails, value);
    }

    public int TrailRetentionSeconds
    {
        get => _trailRetentionSeconds;
        set => SetProperty(ref _trailRetentionSeconds, 90);
    }

    public bool UseAmdCompatibleTrails
    {
        get => _useAmdCompatibleTrails;
        set => SetProperty(ref _useAmdCompatibleTrails, value);
    }

    public bool UseAmdSmoothMotion
    {
        get => _useAmdSmoothMotion;
        set => SetProperty(ref _useAmdSmoothMotion, value);
    }

    public bool EnableAmdTrailDistanceStyle
    {
        get => _enableAmdTrailDistanceStyle;
        set => SetProperty(ref _enableAmdTrailDistanceStyle, value);
    }

    public bool EnableCameraMoveAircraftThrottle
    {
        get => _enableCameraMoveAircraftThrottle;
        set => SetProperty(ref _enableCameraMoveAircraftThrottle, value);
    }

    public bool EnableAirportPerformanceFilter
    {
        get => _enableAirportPerformanceFilter;
        set => SetProperty(ref _enableAirportPerformanceFilter, value);
    }

    public bool EnableAircraftModelLibraryCache
    {
        get => _enableAircraftModelLibraryCache;
        set => SetProperty(ref _enableAircraftModelLibraryCache, value);
    }

    public bool EnableAirportLabelPlacementThrottle
    {
        get => _enableAirportLabelPlacementThrottle;
        set => SetProperty(ref _enableAirportLabelPlacementThrottle, value);
    }

    public bool EnableAirportArrivalShortLabels
    {
        get => _enableAirportArrivalShortLabels;
        set => SetProperty(ref _enableAirportArrivalShortLabels, value);
    }

    public bool EnableAircraftLabelOverlapAvoidance
    {
        get => _enableAircraftLabelOverlapAvoidance;
        set => SetProperty(ref _enableAircraftLabelOverlapAvoidance, value);
    }

    public double LandingTrailColorBlend
    {
        get => _landingTrailColorBlend;
        set => SetProperty(ref _landingTrailColorBlend, Math.Clamp(value, 0, 1));
    }

    public double DepartureTrailColorBlend
    {
        get => _departureTrailColorBlend;
        set => SetProperty(ref _departureTrailColorBlend, Math.Clamp(value, 0, 1));
    }

    public double GroundTrailColorBlend
    {
        get => _groundTrailColorBlend;
        set => SetProperty(ref _groundTrailColorBlend, Math.Clamp(value, 0, 1));
    }

    public double TrailBrightness
    {
        get => _trailBrightness;
        set => SetProperty(ref _trailBrightness, Math.Clamp(value, 0, 2));
    }

    [JsonIgnore]
    public double TrailWidthScale
    {
        get => WideTrailWidthScale;
        set => SetBothTrailWidthScales(value);
    }

    public double WideTrailWidthScale
    {
        get => _wideTrailWidthScale;
        set
        {
            if (SetProperty(ref _wideTrailWidthScale, ClampTrailWidthScale(value)))
            {
                OnPropertyChanged(nameof(TrailWidthScale));
            }
        }
    }

    public double AirportTrailWidthScale
    {
        get => _airportTrailWidthScale;
        set => SetProperty(ref _airportTrailWidthScale, ClampTrailWidthScale(value));
    }

    public bool UseWideTrajectoryPatterns
    {
        get => _useWideTrajectoryPatterns;
        set => SetProperty(ref _useWideTrajectoryPatterns, value);
    }

    public bool UseAirportTrajectoryPatterns
    {
        get => _useAirportTrajectoryPatterns;
        set => SetProperty(ref _useAirportTrajectoryPatterns, value);
    }

    public bool ShowGround
    {
        get => _showGround;
        set => SetProperty(ref _showGround, value);
    }

    public bool HideGroundTest
    {
        get => _hideGroundTest;
        set => SetProperty(ref _hideGroundTest, value);
    }

    public bool ShowLabels
    {
        get => _showLabels;
        set => SetProperty(ref _showLabels, value);
    }

    public bool EnableGeographicLabels
    {
        get => _enableGeographicLabels;
        set => SetProperty(ref _enableGeographicLabels, value);
    }

    public bool FineMapLabelsEnableBit
    {
        get => _fineMapLabelsEnableBit;
        set => SetProperty(ref _fineMapLabelsEnableBit, value);
    }

    public bool GroundMapLabelsEnableBit
    {
        get => _groundMapLabelsEnableBit;
        set => SetProperty(ref _groundMapLabelsEnableBit, value);
    }

    public int FineMapLabelCount
    {
        get => _fineMapLabelCount;
        set => SetProperty(ref _fineMapLabelCount, Math.Clamp(value, 10, 1000));
    }

    public int GeographicLabelFontSize
    {
        get => _geographicLabelFontSize;
        set => SetProperty(ref _geographicLabelFontSize, Math.Clamp(value, 4, 40));
    }

    public int FineMapLabelsUpdateIntervalSeconds
    {
        get => _fineMapLabelsUpdateIntervalSeconds;
        set => SetProperty(ref _fineMapLabelsUpdateIntervalSeconds, Math.Clamp(value, 1, 120));
    }

    public bool EnableAircraftFarLabelHiding
    {
        get => _enableAircraftFarLabelHiding;
        set => SetProperty(ref _enableAircraftFarLabelHiding, value);
    }

    public bool ShowAircraft3DModels
    {
        get => _showAircraft3DModels;
        set => SetProperty(ref _showAircraft3DModels, value);
    }

    public bool ShowCompanyTextLabels
    {
        get => _showCompanyTextLabels;
        set => SetProperty(ref _showCompanyTextLabels, value);
    }

    [JsonIgnore]
    public bool EnableAirlineStyleMarks
    {
        get => EnableWideAirlineStyleMarks && EnableAirportAirlineStyleMarks;
        set => SetBothAirlineStyleMarks(value);
    }

    public bool EnableWideAirlineStyleMarks
    {
        get => _enableWideAirlineStyleMarks;
        set
        {
            if (SetProperty(ref _enableWideAirlineStyleMarks, value))
            {
                OnPropertyChanged(nameof(EnableAirlineStyleMarks));
            }
        }
    }

    public bool EnableAirportAirlineStyleMarks
    {
        get => _enableAirportAirlineStyleMarks;
        set
        {
            if (SetProperty(ref _enableAirportAirlineStyleMarks, value))
            {
                OnPropertyChanged(nameof(EnableAirlineStyleMarks));
            }
        }
    }

    public AirlineStyleMarkMode AirlineStyleMarkMode
    {
        get => _airlineStyleMarkMode;
        set => SetProperty(ref _airlineStyleMarkMode, value);
    }

    public double AirlineStyleMarkScale
    {
        get => _airlineStyleMarkScale;
        set => SetProperty(ref _airlineStyleMarkScale, Math.Clamp(value, 0.25, 4));
    }

    public bool UseAirlineColorFallback
    {
        get => _useAirlineColorFallback;
        set => SetProperty(ref _useAirlineColorFallback, value);
    }

    public bool ShowCompanyTextWhenNoStyleMark
    {
        get => _showCompanyTextWhenNoStyleMark;
        set => SetProperty(ref _showCompanyTextWhenNoStyleMark, value);
    }

    public bool ShowAltitudeReference
    {
        get => _showAltitudeReference;
        set => SetProperty(ref _showAltitudeReference, value);
    }

    public bool EnableFlightAwareScheduleFilter
    {
        get => _enableFlightAwareScheduleFilter;
        set => SetProperty(ref _enableFlightAwareScheduleFilter, value);
    }

    public int FlightAwareRefreshSeconds
    {
        get => _flightAwareRefreshSeconds;
        set => SetProperty(ref _flightAwareRefreshSeconds, Math.Clamp(value, 30, 3600));
    }

    public bool ShowUnmatchedAirborne
    {
        get => _showUnmatchedAirborne;
        set => SetProperty(ref _showUnmatchedAirborne, value);
    }

    public UnmatchedAirborneMode UnmatchedAirborneMode
    {
        get => _unmatchedAirborneMode;
        set => SetProperty(ref _unmatchedAirborneMode, value);
    }

    public int ArrivalWindowBeforeMinutes
    {
        get => _arrivalWindowBeforeMinutes;
        set => SetProperty(ref _arrivalWindowBeforeMinutes, Math.Clamp(value, 0, 360));
    }

    public int ArrivalWindowAfterMinutes
    {
        get => _arrivalWindowAfterMinutes;
        set => SetProperty(ref _arrivalWindowAfterMinutes, Math.Clamp(value, 0, 360));
    }

    public int DepartureWindowBeforeMinutes
    {
        get => _departureWindowBeforeMinutes;
        set => SetProperty(ref _departureWindowBeforeMinutes, Math.Clamp(value, 0, 360));
    }

    public int DepartureWindowAfterMinutes
    {
        get => _departureWindowAfterMinutes;
        set => SetProperty(ref _departureWindowAfterMinutes, Math.Clamp(value, 0, 360));
    }

    public double DepartureClimbThresholdFt
    {
        get => _departureClimbThresholdFt;
        set => SetProperty(ref _departureClimbThresholdFt, Math.Clamp(value, 5, 1000));
    }

    public double FinalApproachDistanceNm
    {
        get => _finalApproachDistanceNm;
        set => SetProperty(ref _finalApproachDistanceNm, Math.Clamp(value, 1, 35));
    }

    public double FinalApproachAltitudeFt
    {
        get => _finalApproachAltitudeFt;
        set => SetProperty(ref _finalApproachAltitudeFt, Math.Clamp(value, 100, 15000));
    }

    public double GroundAltitudeThresholdFt
    {
        get => _groundAltitudeThresholdFt;
        set => SetProperty(ref _groundAltitudeThresholdFt, Math.Clamp(value, 0, 500));
    }

    public bool E190AircraftBlockEnableBit
    {
        get => _e190AircraftBlockEnableBit;
        set => SetProperty(ref _e190AircraftBlockEnableBit, value);
    }

    public bool GovernmentMilitaryAircraftBlockEnableBit
    {
        get => _governmentMilitaryAircraftBlockEnableBit;
        set => SetProperty(ref _governmentMilitaryAircraftBlockEnableBit, value);
    }

    public bool EnableHelicopterRegistrationWildcardBlock
    {
        get => _enableHelicopterRegistrationWildcardBlock;
        set => SetProperty(ref _enableHelicopterRegistrationWildcardBlock, value);
    }

    public string HelicopterRegistrationWildcardPatterns
    {
        get => _helicopterRegistrationWildcardPatterns;
        set => SetProperty(ref _helicopterRegistrationWildcardPatterns, value ?? "");
    }

    public bool EnableBroadHelicopterBlock
    {
        get => _enableBroadHelicopterBlock;
        set => SetProperty(ref _enableBroadHelicopterBlock, value);
    }

    public string SpecialAircraftRegex
    {
        get => _specialAircraftRegex;
        set => SetProperty(ref _specialAircraftRegex, value ?? "");
    }

    public string HelicopterTypeCodeRegex
    {
        get => _helicopterTypeCodeRegex;
        set => SetProperty(ref _helicopterTypeCodeRegex, value ?? "");
    }

    public string HelicopterBlockRegexStrict
    {
        get => _helicopterBlockRegexStrict;
        set => SetProperty(ref _helicopterBlockRegexStrict, value ?? "");
    }

    public string HelicopterBlockRegexBroad
    {
        get => _helicopterBlockRegexBroad;
        set => SetProperty(ref _helicopterBlockRegexBroad, value ?? "");
    }

    public bool Fr24RawDataRecordingEnableBit
    {
        get => _fr24RawDataRecordingEnableBit;
        set => SetProperty(ref _fr24RawDataRecordingEnableBit, value);
    }

    public bool DerivedDataRecordingEnableBit
    {
        get => _derivedDataRecordingEnableBit;
        set => SetProperty(ref _derivedDataRecordingEnableBit, value);
    }

    // Source compatibility only. New settings persist the two independent bits.
    [JsonIgnore]
    public bool EnableDataRecording
    {
        get => Fr24RawDataRecordingEnableBit || DerivedDataRecordingEnableBit;
        set
        {
            Fr24RawDataRecordingEnableBit = value;
            DerivedDataRecordingEnableBit = value;
        }
    }

    public string DataRecordingFolder
    {
        get => _dataRecordingFolder;
        set => SetProperty(ref _dataRecordingFolder, (value ?? "").Trim());
    }

    public int DataRecordingSnapshotSeconds
    {
        get => _dataRecordingSnapshotSeconds;
        set => SetProperty(ref _dataRecordingSnapshotSeconds, Math.Clamp(value, 1, 300));
    }

    public int DataRecordingArchiveMinutes
    {
        get => _dataRecordingArchiveMinutes;
        set => SetProperty(ref _dataRecordingArchiveMinutes, Math.Clamp(value, 1, 1440));
    }

    public string DataPlaybackFile
    {
        get => _dataPlaybackFile;
        set => SetProperty(ref _dataPlaybackFile, (value ?? "").Trim());
    }

    public double DataPlaybackSpeed
    {
        get => _dataPlaybackSpeed;
        set => SetProperty(ref _dataPlaybackSpeed, Math.Clamp(value, 0.1, 20));
    }

    public bool ReplayInsteadOfFr24EnableBit
    {
        get => _replayInsteadOfFr24EnableBit;
        set => SetProperty(ref _replayInsteadOfFr24EnableBit, value);
    }

    public bool EnableYouTubeChatRelayEvents
    {
        get => _enableYouTubeChatRelayEvents;
        set => SetProperty(ref _enableYouTubeChatRelayEvents, value);
    }

    public string YouTubeChatRelayEventFile
    {
        get => _youTubeChatRelayEventFile;
        set => SetProperty(ref _youTubeChatRelayEventFile, (value ?? "").Trim());
    }

    public int YouTubeChatRelayMinAircraftEventSeconds
    {
        get => _youTubeChatRelayMinAircraftEventSeconds;
        set => SetProperty(ref _youTubeChatRelayMinAircraftEventSeconds, Math.Clamp(value, 5, 3600));
    }

    public bool EnableYouTubeChatCameraControl
    {
        get => _enableYouTubeChatCameraControl;
        set => SetProperty(ref _enableYouTubeChatCameraControl, value);
    }

    public string YouTubeChatCameraCommandFile
    {
        get => _youTubeChatCameraCommandFile;
        set => SetProperty(ref _youTubeChatCameraCommandFile, (value ?? "").Trim());
    }

    public int YouTubeChatCameraScheduleIntervalMinutes
    {
        get => _youTubeChatCameraScheduleIntervalMinutes;
        set => SetProperty(ref _youTubeChatCameraScheduleIntervalMinutes, Math.Clamp(value, 1, 1440));
    }

    public int YouTubeChatCameraScheduleStartMinute
    {
        get => _youTubeChatCameraScheduleStartMinute;
        set => SetProperty(ref _youTubeChatCameraScheduleStartMinute, Math.Clamp(value, 0, 59));
    }

    public int YouTubeChatCameraScheduleStartSecond
    {
        get => _youTubeChatCameraScheduleStartSecond;
        set => SetProperty(ref _youTubeChatCameraScheduleStartSecond, Math.Clamp(value, 0, 59));
    }

    public int YouTubeChatCameraAcceptWindowSeconds
    {
        get => _youTubeChatCameraAcceptWindowSeconds;
        set => SetProperty(ref _youTubeChatCameraAcceptWindowSeconds, Math.Clamp(value, 1, 3600));
    }

    public double YouTubeChatCameraMoveSeconds
    {
        get => _youTubeChatCameraMoveSeconds;
        set => SetProperty(ref _youTubeChatCameraMoveSeconds, Math.Clamp(value, 0.5, 3600));
    }

    public string YouTubeChatCameraTarget
    {
        get => _youTubeChatCameraTarget;
        set => SetProperty(ref _youTubeChatCameraTarget, NormalizeYouTubeChatCameraTarget(value));
    }

    public bool YouTubeChatCameraAllowModerators
    {
        get => _youTubeChatCameraAllowModerators;
        set => SetProperty(ref _youTubeChatCameraAllowModerators, value);
    }

    public string YouTubeChatCameraAllowedUsers
    {
        get => _youTubeChatCameraAllowedUsers;
        set => SetProperty(ref _youTubeChatCameraAllowedUsers, (value ?? "").Trim());
    }

    public bool EnableMlitRunwayCameraSwitch
    {
        get => _enableMlitRunwayCameraSwitch;
        set => SetProperty(ref _enableMlitRunwayCameraSwitch, value);
    }

    public int MlitRunwayCheckMinutes
    {
        get => _mlitRunwayCheckMinutes;
        set => SetProperty(ref _mlitRunwayCheckMinutes, Math.Clamp(value, 1, 1440));
    }

    public int MlitRunwaySwitchDelayMinutes
    {
        get => _mlitRunwaySwitchDelayMinutes;
        set => SetProperty(ref _mlitRunwaySwitchDelayMinutes, Math.Clamp(value, 1, 1440));
    }

    public string MlitRunwayCameraLdg22_23
    {
        get => _mlitRunwayCameraLdg22_23;
        set => SetProperty(ref _mlitRunwayCameraLdg22_23, NormalizeViewpointLabel(value));
    }

    public string MlitRunwayCameraLdg16L_16R
    {
        get => _mlitRunwayCameraLdg16L_16R;
        set => SetProperty(ref _mlitRunwayCameraLdg16L_16R, NormalizeViewpointLabel(value));
    }

    public string MlitRunwayCameraLdg34L_34R
    {
        get => _mlitRunwayCameraLdg34L_34R;
        set => SetProperty(ref _mlitRunwayCameraLdg34L_34R, NormalizeViewpointLabel(value));
    }

    public string MlitRunwayCameraLdg34R
    {
        get => _mlitRunwayCameraLdg34R;
        set => SetProperty(ref _mlitRunwayCameraLdg34R, NormalizeViewpointLabel(value));
    }

    public bool EnableRemoteControl
    {
        get => _enableRemoteControl;
        set => SetProperty(ref _enableRemoteControl, value);
    }

    public int RemoteControlPort
    {
        get => _remoteControlPort;
        set => SetProperty(ref _remoteControlPort, Math.Clamp(value, 1024, 65535));
    }

    public string RemoteControlSaveFolder
    {
        get => _remoteControlSaveFolder;
        set => SetProperty(ref _remoteControlSaveFolder, (value ?? "").Trim());
    }

    public string RemoteControlPhotoPassword
    {
        get => _remoteControlPhotoPassword;
        set => SetProperty(ref _remoteControlPhotoPassword, (value ?? "").Trim());
    }

    public bool EnableRemoteRenderReset
    {
        get => _enableRemoteRenderReset;
        set => SetProperty(ref _enableRemoteRenderReset, value);
    }

    public bool EnableRemoteWebViewHardReset
    {
        get => _enableRemoteWebViewHardReset;
        set => SetProperty(ref _enableRemoteWebViewHardReset, value);
    }

    public bool EnableRemoteAppRestart
    {
        get => _enableRemoteAppRestart;
        set => SetProperty(ref _enableRemoteAppRestart, value);
    }

    public bool EnableRemoteFr24Restart
    {
        get => _enableRemoteFr24Restart;
        set => SetProperty(ref _enableRemoteFr24Restart, value);
    }

    public bool EnablePlateauBuildings
    {
        get => _enablePlateauBuildings;
        set => SetProperty(ref _enablePlateauBuildings, value);
    }

    public bool EnableGsiTerrain
    {
        get => _enableGsiTerrain;
        set
        {
            if (SetProperty(ref _enableGsiTerrain, value))
            {
                EnableWideGsiTerrain = value;
                EnableAirportGsiTerrain = value;
            }
        }
    }

    public bool EnableWideGsiTerrain
    {
        get => _enableWideGsiTerrain;
        set => SetProperty(ref _enableWideGsiTerrain, value);
    }

    public bool EnableAirportGsiTerrain
    {
        get => _enableAirportGsiTerrain;
        set => SetProperty(ref _enableAirportGsiTerrain, value);
    }

    public bool EnableWideForegroundImageOverlay
    {
        get => _enableWideForegroundImageOverlay;
        set => SetProperty(ref _enableWideForegroundImageOverlay, value);
    }

    public bool UseSatelliteImagery
    {
        get => _useSatelliteImagery;
        set
        {
            if (SetProperty(ref _useSatelliteImagery, value))
                OnPropertyChanged(nameof(BackgroundImagery));
        }
    }

    public string ImageryProvider
    {
        get => _imageryProvider;
        set
        {
            var provider = string.Equals(value?.Trim(), CesiumMapSettings.EsriWorldImageryProvider, StringComparison.OrdinalIgnoreCase)
                ? CesiumMapSettings.EsriWorldImageryProvider : CesiumMapSettings.ExistingImageryProvider;
            if (SetProperty(ref _imageryProvider, provider))
                OnPropertyChanged(nameof(BackgroundImagery));
        }
    }

    [JsonIgnore]
    public string BackgroundImagery
    {
        get => ImageryProvider == CesiumMapSettings.EsriWorldImageryProvider
            ? ImageryProvider : UseSatelliteImagery ? CesiumMapSettings.BingImagery : CesiumMapSettings.GsiImagery;
        set
        {
            if (value == CesiumMapSettings.EsriWorldImageryProvider)
            {
                ImageryProvider = value;
            }
            else if (value is CesiumMapSettings.BingImagery or CesiumMapSettings.GsiImagery)
            {
                UseSatelliteImagery = value == CesiumMapSettings.BingImagery;
                ImageryProvider = CesiumMapSettings.ExistingImageryProvider;
            }
        }
    }

    public string EsriApiKey
    {
        get => _esriApiKey;
        set => SetProperty(ref _esriApiKey, (value ?? "").Trim());
    }

    public bool SyncCesiumCamera
    {
        get => _syncCesiumCamera;
        set => SetProperty(ref _syncCesiumCamera, value);
    }

    public bool EnableIdleCameraBmpSnapshot
    {
        get => _enableIdleCameraBmpSnapshot;
        set => SetProperty(ref _enableIdleCameraBmpSnapshot, value);
    }

    public bool ReleaseDemCacheDuringIdleSnapshot
    {
        get => _releaseDemCacheDuringIdleSnapshot;
        set => SetProperty(ref _releaseDemCacheDuringIdleSnapshot, value);
    }

    public double IdleCameraBmpSnapshotSeconds
    {
        get => _idleCameraBmpSnapshotSeconds;
        set => SetProperty(ref _idleCameraBmpSnapshotSeconds, Math.Clamp(value, 1, 600));
    }

    public double TerrainExaggeration
    {
        get => _terrainExaggeration;
        set => SetProperty(ref _terrainExaggeration, Math.Clamp(value, 0.2, 5));
    }

    public double WideForegroundImageRadiusNm
    {
        get => _wideForegroundImageRadiusNm;
        set => SetProperty(ref _wideForegroundImageRadiusNm, Math.Clamp(value, 0.5, 40));
    }

    public double WideForegroundImageOffsetXNm
    {
        get => _wideForegroundImageOffsetXNm;
        set => SetProperty(ref _wideForegroundImageOffsetXNm, Math.Clamp(value, -40, 40));
    }

    public double WideForegroundImageOffsetYNm
    {
        get => _wideForegroundImageOffsetYNm;
        set => SetProperty(ref _wideForegroundImageOffsetYNm, Math.Clamp(value, -40, 40));
    }

    public double WideForegroundImageGain
    {
        get => _wideForegroundImageGain;
        set => SetProperty(ref _wideForegroundImageGain, Math.Clamp(value, 0.2, 1.5));
    }

    public double WideForegroundImageGainMin
    {
        get => _wideForegroundImageGainMin;
        set => SetProperty(ref _wideForegroundImageGainMin, Math.Clamp(value, 0.2, 1.5));
    }

    public double WideForegroundImageContrast
    {
        get => _wideForegroundImageContrast;
        set => SetProperty(ref _wideForegroundImageContrast, Math.Clamp(value, 0.3, 2.5));
    }

    public double WideForegroundImageSaturation
    {
        get => _wideForegroundImageSaturation;
        set => SetProperty(ref _wideForegroundImageSaturation, Math.Clamp(value, 0, 2.5));
    }

    public double WideForegroundImageHueDeg
    {
        get => _wideForegroundImageHueDeg;
        set => SetProperty(ref _wideForegroundImageHueDeg, Math.Clamp(value, -180, 180));
    }

    public double WideForegroundImageGamma
    {
        get => _wideForegroundImageGamma;
        set => SetProperty(ref _wideForegroundImageGamma, Math.Clamp(value, 0.3, 2.5));
    }

    public int WideForegroundImageZoomLevel
    {
        get => _wideForegroundImageZoomLevel;
        set => SetProperty(ref _wideForegroundImageZoomLevel, Math.Clamp(value, 10, 18));
    }

    public int DemCacheLimit
    {
        get => _demCacheLimit;
        set => SetProperty(ref _demCacheLimit, Math.Clamp(value, 0, 8192));
    }

    public bool PersistentMapCacheEnableBit
    {
        get => _persistentMapCacheEnableBit;
        set => SetProperty(ref _persistentMapCacheEnableBit, value);
    }

    public bool PersistentMapCacheWriteEnableBit
    {
        get => _persistentMapCacheWriteEnableBit;
        set => SetProperty(ref _persistentMapCacheWriteEnableBit, value);
    }

    public int PersistentMapCacheLimitGb
    {
        get => _persistentMapCacheLimitGb;
        set => SetProperty(ref _persistentMapCacheLimitGb, Math.Clamp(value, 1, 250));
    }

    public int PersistentMapCacheRefreshDays
    {
        get => _persistentMapCacheRefreshDays;
        set => SetProperty(ref _persistentMapCacheRefreshDays, Math.Clamp(value, 1, 3650));
    }

    public double WideViewRadiusNm
    {
        get => _wideViewRadiusNm;
        set => SetProperty(ref _wideViewRadiusNm, Math.Clamp(value, 5, 120));
    }

    public bool EnableAirportPinP
    {
        get => _enableAirportPinP;
        set => SetProperty(ref _enableAirportPinP, value);
    }

    public double AirportPinPX
    {
        get => _airportPinPX;
        set => SetProperty(ref _airportPinPX, Math.Clamp(value, 0, 7680));
    }

    public double AirportPinPY
    {
        get => _airportPinPY;
        set => SetProperty(ref _airportPinPY, Math.Clamp(value, 0, 4320));
    }

    public double AirportPinPWidth
    {
        get => _airportPinPWidth;
        set => SetProperty(ref _airportPinPWidth, Math.Clamp(value, 240, 7680));
    }

    public double AirportPinPHeight
    {
        get => _airportPinPHeight;
        set => SetProperty(ref _airportPinPHeight, Math.Clamp(value, 160, 4320));
    }

    public double AirportViewRadiusNm
    {
        get => _airportViewRadiusNm;
        set => SetProperty(ref _airportViewRadiusNm, Math.Clamp(value, 1, 40));
    }

    [JsonIgnore]
    public double MapGain
    {
        get => WideMapGain;
        set => SetBothMapGains(value);
    }

    [JsonIgnore]
    public double MapGainMin
    {
        get => WideMapGainMin;
        set => SetBothMapGainMins(value);
    }

    [JsonIgnore]
    public double MapContrast
    {
        get => WideMapContrast;
        set => SetBothMapContrasts(value);
    }

    [JsonIgnore]
    public double MapSaturation
    {
        get => WideMapSaturation;
        set => SetBothMapSaturations(value);
    }

    [JsonIgnore]
    public double MapGamma
    {
        get => WideMapGamma;
        set => SetBothMapGammas(value);
    }

    public double WideMapGain
    {
        get => _wideMapGain;
        set
        {
            if (SetProperty(ref _wideMapGain, ClampMapTone(value)))
            {
                OnPropertyChanged(nameof(MapGain));
            }
        }
    }

    public double WideMapGainMin
    {
        get => _wideMapGainMin;
        set
        {
            if (SetProperty(ref _wideMapGainMin, ClampMapTone(value)))
            {
                OnPropertyChanged(nameof(MapGainMin));
            }
        }
    }

    public double WideMapContrast
    {
        get => _wideMapContrast;
        set
        {
            if (SetProperty(ref _wideMapContrast, ClampMapTone(value)))
            {
                OnPropertyChanged(nameof(MapContrast));
            }
        }
    }

    public double WideMapSaturation
    {
        get => _wideMapSaturation;
        set
        {
            if (SetProperty(ref _wideMapSaturation, ClampMapSaturation(value)))
            {
                OnPropertyChanged(nameof(MapSaturation));
            }
        }
    }

    public double WideMapGamma
    {
        get => _wideMapGamma;
        set
        {
            if (SetProperty(ref _wideMapGamma, ClampMapTone(value)))
            {
                OnPropertyChanged(nameof(MapGamma));
            }
        }
    }

    public double AirportMapGain
    {
        get => _airportMapGain;
        set => SetProperty(ref _airportMapGain, ClampMapTone(value));
    }

    public double AirportMapGainMin
    {
        get => _airportMapGainMin;
        set => SetProperty(ref _airportMapGainMin, ClampMapTone(value));
    }

    public double AirportMapContrast
    {
        get => _airportMapContrast;
        set => SetProperty(ref _airportMapContrast, ClampMapTone(value));
    }

    public double AirportMapSaturation
    {
        get => _airportMapSaturation;
        set => SetProperty(ref _airportMapSaturation, ClampMapSaturation(value));
    }

    public double AirportMapGamma
    {
        get => _airportMapGamma;
        set => SetProperty(ref _airportMapGamma, ClampMapTone(value));
    }

    public double WideMapTemperature
    {
        get => _wideMapTemperature;
        set => SetProperty(ref _wideMapTemperature, ClampMapWhiteBalance(value));
    }

    public double WideMapTint
    {
        get => _wideMapTint;
        set => SetProperty(ref _wideMapTint, ClampMapWhiteBalance(value));
    }

    public double AirportMapTemperature
    {
        get => _airportMapTemperature;
        set => SetProperty(ref _airportMapTemperature, ClampMapWhiteBalance(value));
    }

    public double AirportMapTint
    {
        get => _airportMapTint;
        set => SetProperty(ref _airportMapTint, ClampMapWhiteBalance(value));
    }

    private static double ClampMapWhiteBalance(double value)
        => double.IsFinite(value) ? Math.Clamp(value, -100, 100) : 0;

    public string SkyColor
    {
        get => _skyColor;
        set => SetProperty(ref _skyColor, string.IsNullOrWhiteSpace(value) ? "#AEBBC3" : value.Trim());
    }

    public double SkyBrightness
    {
        get => _skyBrightness;
        set => SetProperty(ref _skyBrightness, Math.Clamp(value, 0, 2.5));
    }

    public bool SkyBrightnessAuto
    {
        get => _skyBrightnessAuto;
        set => SetProperty(ref _skyBrightnessAuto, value);
    }

    public bool NightLightingEnableBit
    {
        get => _nightLightingEnableBit;
        set => SetProperty(ref _nightLightingEnableBit, value);
    }

    public bool NightLightingForceNightEnableBit
    {
        get => _nightLightingForceNightEnableBit;
        set => SetProperty(ref _nightLightingForceNightEnableBit, value);
    }

    public double NightCityLightIntensityPercent
    {
        get => _nightCityLightIntensityPercent;
        set => SetProperty(ref _nightCityLightIntensityPercent, double.IsFinite(value) ? Math.Clamp(value, 0, 200) : 150);
    }

    public double NightCityLightSpreadPercent
    {
        get => _nightCityLightSpreadPercent;
        set => SetProperty(ref _nightCityLightSpreadPercent, double.IsFinite(value) ? Math.Clamp(value, 50, 200) : 160);
    }

    public double NightUnlitDarknessPercent
    {
        get => _nightUnlitDarknessPercent;
        set => SetProperty(ref _nightUnlitDarknessPercent, double.IsFinite(value) ? Math.Clamp(value, 0, 100) : 50);
    }

    public double NightAirportLightIntensityPercent
    {
        get => _nightAirportLightIntensityPercent;
        set => SetProperty(ref _nightAirportLightIntensityPercent, double.IsFinite(value) ? Math.Clamp(value, 0, 200) : 100);
    }

    public double NightAirportLightSpreadPercent
    {
        get => _nightAirportLightSpreadPercent;
        set => SetProperty(ref _nightAirportLightSpreadPercent, double.IsFinite(value) ? Math.Clamp(value, 50, 300) : 125);
    }

    public double NightDistanceDimmingPercent
    {
        get => _nightDistanceDimmingPercent;
        set => SetProperty(ref _nightDistanceDimmingPercent, double.IsFinite(value) ? Math.Clamp(value, 0, 100) : 0);
    }

    public double SkyBrightnessDay
    {
        get => _skyBrightnessDay;
        set => SetProperty(ref _skyBrightnessDay, Math.Clamp(value, 0, 2.5));
    }

    public double SkyBrightnessNight
    {
        get => _skyBrightnessNight;
        set => SetProperty(ref _skyBrightnessNight, Math.Clamp(value, 0, 2.5));
    }

    public double WideInfoFontSize
    {
        get => _wideInfoFontSize;
        set => SetProperty(ref _wideInfoFontSize, Math.Clamp(value, 8, 40));
    }

    public double AirportInfoFontSize
    {
        get => _airportInfoFontSize;
        set => SetProperty(ref _airportInfoFontSize, Math.Clamp(value, 8, 40));
    }

    [JsonIgnore]
    public double ViewpointPlaybackMinutes
    {
        get => ViewpointPlaybackSeconds / 60;
        set => ViewpointPlaybackSeconds = value * 60;
    }

    public double ViewpointPlaybackSeconds
    {
        get => _viewpointPlaybackSeconds;
        set => SetProperty(ref _viewpointPlaybackSeconds, Math.Clamp(value, 1, 3600));
    }

    public double ViewpointPlaybackHoldSeconds
    {
        get => _viewpointPlaybackHoldSeconds;
        set => SetProperty(ref _viewpointPlaybackHoldSeconds, Math.Clamp(value, 0, 3600));
    }

    public double ViewpointSelectionMoveSeconds
    {
        get => _viewpointSelectionMoveSeconds;
        set => SetProperty(ref _viewpointSelectionMoveSeconds, Math.Clamp(value, 0.5, 3600));
    }

    public double ViewpointMovePitchDownDeg
    {
        get => _viewpointMovePitchDownDeg;
        set => SetProperty(ref _viewpointMovePitchDownDeg, Math.Clamp(value, 0, 30));
    }

    public bool EnableViewStartOrbit360
    {
        get => _enableViewStartOrbit360;
        set => SetProperty(ref _enableViewStartOrbit360, value);
    }

    public double ViewpointOrbitSeconds
    {
        get => _viewpointOrbitSeconds;
        set => SetProperty(ref _viewpointOrbitSeconds, Math.Clamp(value, 5, 3600));
    }

    public double ViewpointOrbitTimerMinutes
    {
        get => _viewpointOrbitTimerMinutes;
        set => SetProperty(ref _viewpointOrbitTimerMinutes, Math.Clamp(value, 0.1, 1440));
    }

    public double ManualAircraftOrbitSpeedDegPerSecond
    {
        get => _manualAircraftOrbitSpeedDegPerSecond;
        set
        {
            if (value is >= 0.5 and <= 60)
                SetProperty(ref _manualAircraftOrbitSpeedDegPerSecond, value);
        }
    }

    public string ViewpointOrbitCell
    {
        get => _viewpointOrbitCell;
        set
        {
            var index = ViewpointGrid.ParseLabel(value);
            SetProperty(ref _viewpointOrbitCell, ViewpointGrid.IsValidIndex(index) ? ViewpointGrid.GetLabel(index) : "A1");
        }
    }

    public bool EnableJapan3DMapMode
    {
        get => _enableJapan3DMapMode;
        set => SetProperty(ref _enableJapan3DMapMode, value);
    }

    public bool EnableJapan3DMapModes
    {
        get => _enableJapan3DMapMode;
        set => SetProperty(ref _enableJapan3DMapMode, value);
    }

    public string CesiumIonToken
    {
        get => _cesiumIonToken;
        set => SetProperty(ref _cesiumIonToken, (value ?? "").Trim());
    }

    public string MapMode
    {
        get => _mapMode;
        set => SetProperty(ref _mapMode, CesiumMapSettings.NormalizeMapMode(value));
    }

    public List<string> PlateauTilesetUrls
    {
        get => _plateauTilesetUrls;
        set
        {
            if (SetProperty(ref _plateauTilesetUrls, CesiumMapSettings.NormalizePlateauTilesetUrls(value).ToList()))
            {
                OnPropertyChanged(nameof(PlateauTilesetUrlsText));
            }
        }
    }

    [JsonIgnore]
    public string PlateauTilesetUrlsText
    {
        get => string.Join("; ", PlateauTilesetUrls);
        set
        {
            var urls = SplitPlateauTilesetUrls(value).ToList();
            if (SetProperty(ref _plateauTilesetUrls, urls, nameof(PlateauTilesetUrls)))
            {
                OnPropertyChanged(nameof(PlateauTilesetUrlsText));
            }
        }
    }

    public string InitialCameraPreset
    {
        get => _initialCameraPreset;
        set => SetProperty(ref _initialCameraPreset, CameraPreset.Normalize(value));
    }

    public bool BuildingsVisible
    {
        get => _buildingsVisible;
        set => SetProperty(ref _buildingsVisible, value);
    }

    public bool TerrainVisible
    {
        get => _terrainVisible;
        set => SetProperty(ref _terrainVisible, value);
    }

    public bool ImageryVisible
    {
        get => _imageryVisible;
        set => SetProperty(ref _imageryVisible, value);
    }

    public double MaxScreenSpaceError
    {
        get => _maxScreenSpaceError;
        set => SetProperty(ref _maxScreenSpaceError, Math.Clamp(value, 4, 24));
    }

    public bool EnableDynamicScreenSpaceError
    {
        get => _enableDynamicScreenSpaceError;
        set => SetProperty(ref _enableDynamicScreenSpaceError, value);
    }

    public bool EnableBackgroundCaptureMode
    {
        get => _enableBackgroundCaptureMode;
        set => SetProperty(ref _enableBackgroundCaptureMode, value);
    }

    public bool EnableCesiumWorldSkyControl
    {
        get => _enableCesiumWorldSkyControl;
        set => SetProperty(ref _enableCesiumWorldSkyControl, value);
    }

    public bool EnableCesiumWorldGlobeLighting
    {
        get => _enableCesiumWorldGlobeLighting;
        set => SetProperty(ref _enableCesiumWorldGlobeLighting, value);
    }

    public string PlateauTilesetUrl
    {
        get => _plateauTilesetUrl;
        set => SetProperty(ref _plateauTilesetUrl, (value ?? "").Trim());
    }

    public string GsiStandardImageryUrl
    {
        get => _gsiStandardImageryUrl;
        set => SetProperty(ref _gsiStandardImageryUrl, (value ?? "").Trim());
    }

    public string GsiSatelliteImageryUrl
    {
        get => _gsiSatelliteImageryUrl;
        set => SetProperty(ref _gsiSatelliteImageryUrl, (value ?? "").Trim());
    }

    public string GsiDemUrl
    {
        get => _gsiDemUrl;
        set => SetProperty(ref _gsiDemUrl, (value ?? "").Trim());
    }

    public double AltitudeScale
    {
        get => _altitudeScale;
        set => SetProperty(ref _altitudeScale, double.IsFinite(value)?Math.Clamp(value,1,20):1);
    }

    [JsonIgnore]
    public double AircraftSize
    {
        get => WideAircraftSize;
        set => SetBothAircraftSizes(value);
    }

    [JsonIgnore]
    public double AircraftFarSizePixels
    {
        get => WideAircraftFarSizePixels;
        set => SetBothAircraftFarSizePixels(value);
    }

    public double WideAircraftSize
    {
        get => _wideAircraftSize;
        set
        {
            if (SetProperty(ref _wideAircraftSize, ClampAircraftSize(value)))
            {
                OnPropertyChanged(nameof(AircraftSize));
            }
        }
    }

    public double AirportAircraftSize
    {
        get => _airportAircraftSize;
        set => SetProperty(ref _airportAircraftSize, ClampAircraftSize(value));
    }

    public double WideGroundAircraftSize
    {
        get => _wideGroundAircraftSize;
        set => SetProperty(ref _wideGroundAircraftSize, ClampAircraftSize(value));
    }

    public double AirportGroundAircraftSize
    {
        get => _airportGroundAircraftSize;
        set => SetProperty(ref _airportGroundAircraftSize, ClampAircraftSize(value));
    }

    public double WideAircraftFarSizePixels
    {
        get => _wideAircraftFarSizePixels;
        set
        {
            if (SetProperty(ref _wideAircraftFarSizePixels, ClampAircraftFarSizePixels(value)))
            {
                OnPropertyChanged(nameof(AircraftFarSizePixels));
            }
        }
    }

    public double AirportAircraftFarSizePixels
    {
        get => _airportAircraftFarSizePixels;
        set => SetProperty(ref _airportAircraftFarSizePixels, ClampAircraftFarSizePixels(value));
    }

    public double AircraftLabelMaxDistanceNm
    {
        get => _aircraftLabelMaxDistanceNm;
        set => SetProperty(ref _aircraftLabelMaxDistanceNm, Math.Clamp(value, 5, 300));
    }

    public double AircraftModelOffsetXDeg
    {
        get => _aircraftModelOffsetXDeg;
        set => SetProperty(ref _aircraftModelOffsetXDeg, Math.Clamp(value, -180, 180));
    }

    public double AircraftModelOffsetYDeg
    {
        get => _aircraftModelOffsetYDeg;
        set => SetProperty(ref _aircraftModelOffsetYDeg, Math.Clamp(value, -180, 180));
    }

    public double AircraftModelOffsetZDeg
    {
        get => _aircraftModelOffsetZDeg;
        set => SetProperty(ref _aircraftModelOffsetZDeg, Math.Clamp(value, -180, 180));
    }

    public bool LockSlowGroundHeading
    {
        get => _lockSlowGroundHeading;
        set => SetProperty(ref _lockSlowGroundHeading, value);
    }

    public double GroundHeadingLockSpeedKt
    {
        get => _groundHeadingLockSpeedKt;
        set => SetProperty(ref _groundHeadingLockSpeedKt, Math.Clamp(value, 0, 80));
    }

    public double GroundHeadingDeg
    {
        get => _groundHeadingDeg;
        set => SetProperty(ref _groundHeadingDeg, Math.Clamp(value, -360, 360));
    }

    public List<ViewpointRecord?> WideViewpoints
    {
        get => _wideViewpoints;
        set => SetProperty(ref _wideViewpoints, ViewpointGrid.Normalize(value));
    }

    public List<ViewpointRecord?> AirportViewpoints
    {
        get => _airportViewpoints;
        set => SetProperty(ref _airportViewpoints, ViewpointGrid.Normalize(value));
    }

    public ViewpointRecord? LastWideViewpoint
    {
        get => _lastWideViewpoint;
        set => SetProperty(ref _lastWideViewpoint, value);
    }

    public ViewpointRecord? LastAirportViewpoint
    {
        get => _lastAirportViewpoint;
        set => SetProperty(ref _lastAirportViewpoint, value);
    }

    private static IEnumerable<string> SplitPlateauTilesetUrls(string? value)
        => CesiumMapSettings.NormalizePlateauTilesetUrls((value ?? "")
            .Split([';', ',', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static double ClampMapTone(double value)
        => Math.Clamp(value, 0.3, 2.5);

    private static double ClampMapSaturation(double value)
        => Math.Clamp(value, 0, 2.5);

    private static double ClampAircraftSize(double value)
        => Math.Clamp(value, 0.4, 10);

    private static double ClampAircraftFarSizePixels(double value)
        => Math.Clamp(value, 8, 120);

    private static double ClampTrailWidthScale(double value)
        => Math.Clamp(value, 0.2, 5);

    private void SetBothAircraftSizes(double value)
    {
        var clamped = ClampAircraftSize(value);
        var changed = SetProperty(ref _wideAircraftSize, clamped, nameof(WideAircraftSize));
        changed |= SetProperty(ref _airportAircraftSize, clamped, nameof(AirportAircraftSize));
        if (changed)
        {
            OnPropertyChanged(nameof(AircraftSize));
        }
    }

    private void SetBothAircraftFarSizePixels(double value)
    {
        var clamped = ClampAircraftFarSizePixels(value);
        var changed = SetProperty(ref _wideAircraftFarSizePixels, clamped, nameof(WideAircraftFarSizePixels));
        changed |= SetProperty(ref _airportAircraftFarSizePixels, clamped, nameof(AirportAircraftFarSizePixels));
        if (changed)
        {
            OnPropertyChanged(nameof(AircraftFarSizePixels));
        }
    }

    private void SetBothTrailWidthScales(double value)
    {
        var clamped = ClampTrailWidthScale(value);
        var changed = SetProperty(ref _wideTrailWidthScale, clamped, nameof(WideTrailWidthScale));
        changed |= SetProperty(ref _airportTrailWidthScale, clamped, nameof(AirportTrailWidthScale));
        if (changed)
        {
            OnPropertyChanged(nameof(TrailWidthScale));
        }
    }

    private void SetBothAirlineStyleMarks(bool value)
    {
        var changed = SetProperty(ref _enableWideAirlineStyleMarks, value, nameof(EnableWideAirlineStyleMarks));
        changed |= SetProperty(ref _enableAirportAirlineStyleMarks, value, nameof(EnableAirportAirlineStyleMarks));
        if (changed)
        {
            OnPropertyChanged(nameof(EnableAirlineStyleMarks));
        }
    }

    private void SetBothMapGains(double value)
    {
        var clamped = ClampMapTone(value);
        var changed = SetProperty(ref _wideMapGain, clamped, nameof(WideMapGain));
        changed |= SetProperty(ref _airportMapGain, clamped, nameof(AirportMapGain));
        if (changed)
        {
            OnPropertyChanged(nameof(MapGain));
        }
    }

    private void SetBothMapGainMins(double value)
    {
        var clamped = ClampMapTone(value);
        var changed = SetProperty(ref _wideMapGainMin, clamped, nameof(WideMapGainMin));
        changed |= SetProperty(ref _airportMapGainMin, clamped, nameof(AirportMapGainMin));
        if (changed)
        {
            OnPropertyChanged(nameof(MapGainMin));
        }
    }

    private void SetBothMapContrasts(double value)
    {
        var clamped = ClampMapTone(value);
        var changed = SetProperty(ref _wideMapContrast, clamped, nameof(WideMapContrast));
        changed |= SetProperty(ref _airportMapContrast, clamped, nameof(AirportMapContrast));
        if (changed)
        {
            OnPropertyChanged(nameof(MapContrast));
        }
    }

    private void SetBothMapSaturations(double value)
    {
        var clamped = ClampMapSaturation(value);
        var changed = SetProperty(ref _wideMapSaturation, clamped, nameof(WideMapSaturation));
        changed |= SetProperty(ref _airportMapSaturation, clamped, nameof(AirportMapSaturation));
        if (changed)
        {
            OnPropertyChanged(nameof(MapSaturation));
        }
    }

    private void SetBothMapGammas(double value)
    {
        var clamped = ClampMapTone(value);
        var changed = SetProperty(ref _wideMapGamma, clamped, nameof(WideMapGamma));
        changed |= SetProperty(ref _airportMapGamma, clamped, nameof(AirportMapGamma));
        if (changed)
        {
            OnPropertyChanged(nameof(MapGamma));
        }
    }

    private static string NormalizeViewpointLabel(string? value)
    {
        var index = ViewpointGrid.ParseLabel(value);
        return ViewpointGrid.IsValidIndex(index) ? ViewpointGrid.GetLabel(index) : "Manual";
    }

    private static string NormalizeYouTubeChatCameraTarget(string? value)
    {
        return (value ?? "").Trim().ToLowerInvariant() switch
        {
            "wide" or "widearea" or "wide_area" => "Wide",
            "airport" or "air" or "haneda" => "Airport",
            _ => "Both"
        };
    }
}
