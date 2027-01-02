using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Win_AirMap.Infrastructure;
using Win_AirMap.Models;
using Win_JapanMap.Services;

namespace Win_JapanMap.Settings;

public sealed class AirportFilmOption : ObservableObject
{
    private bool _enableBit = true;
    private int _weight = 1;
    public bool EnableBit { get => _enableBit; set => SetProperty(ref _enableBit, value); }
    public int Weight
    {
        get => _weight;
        set => SetProperty(ref _weight, Math.Clamp(value, 1, AirportTourSettings.MaximumWeight));
    }
}

public sealed class AirportTourSettings : ObservableObject
{
    internal const double AirportOrbitSpeedLimit = 3;
    internal const double AircraftOrbitSpeedLimit = 90 * Math.PI / 80;

    private string _airportCodes = "";
    public string AirportCodes
    {
        get => _airportCodes;
        set => SetProperty(ref _airportCodes, value?.Trim() ?? "");
    }

    internal const int MaximumWeight = 100;
    internal const int MaximumConsecutiveCount = 100;
    private bool _tourBalanceEnableBit = true;
    public bool TourBalanceEnableBit
    {
        get => _tourBalanceEnableBit;
        set => SetProperty(ref _tourBalanceEnableBit, value);
    }
    private int _maxConsecutiveAirports = 2;
    public int MaxConsecutiveAirports
    {
        get => _maxConsecutiveAirports;
        set => SetProperty(ref _maxConsecutiveAirports, Math.Clamp(value, 1, MaximumConsecutiveCount));
    }
    private int _maxConsecutiveAircraft = 2;
    public int MaxConsecutiveAircraft
    {
        get => _maxConsecutiveAircraft;
        set => SetProperty(ref _maxConsecutiveAircraft, Math.Clamp(value, 1, MaximumConsecutiveCount));
    }
    private bool _avoidRepeatedCameraEnableBit = true;
    public bool AvoidRepeatedCameraEnableBit
    {
        get => _avoidRepeatedCameraEnableBit;
        set => SetProperty(ref _avoidRepeatedCameraEnableBit, value);
    }
    private bool _correctTourRatioEnableBit = true;
    public bool CorrectTourRatioEnableBit
    {
        get => _correctTourRatioEnableBit;
        set => SetProperty(ref _correctTourRatioEnableBit, value);
    }

    // The first draw has exactly two choices. Each child list is independent.
    public AirportFilmOption AirportGroup { get; init => field = value ?? new(); } = new();
    public AirportFilmOption AircraftGroup { get; init => field = value ?? new(); } = new();
    public AirportFilmOption NormalOrbit { get; init => field = value ?? new(); } = new();
    public AirportFilmOption FixedFollow { get; init => field = value ?? new(); } = new();
    public AirportFilmOption Sunrise { get; init => field = value ?? new(); } = new();
    public AirportFilmOption Sunset { get; init => field = value ?? new(); } = new();

    [JsonInclude]
    internal Dictionary<string, AirportFilmOption> AircraftShots { get; private set; } = [];
    internal AirportFilmOption Shot(AircraftShotKind kind)
    {
        AircraftShots ??= [];
        string key = kind.ToString();
        if (!AircraftShots.TryGetValue(key, out var option) || option == null)
            AircraftShots[key] = option = new();
        return option;
    }

    private int _fixedAirportWeight = 1;
    public int FixedAirportWeight
    {
        get => _fixedAirportWeight;
        set => SetProperty(ref _fixedAirportWeight, Math.Clamp(value, 1, MaximumWeight));
    }
    private int _airportOrbitWeight = 1;
    public int AirportOrbitWeight
    {
        get => _airportOrbitWeight;
        set => SetProperty(ref _airportOrbitWeight, Math.Clamp(value, 1, MaximumWeight));
    }
    private bool _specialFlightSelectionEnableBit;
    public bool SpecialFlightSelectionEnableBit
    {
        get => _specialFlightSelectionEnableBit;
        set => SetProperty(ref _specialFlightSelectionEnableBit, value);
    }

    private bool _aircraftJapanLandEnableBit = true;
    public bool AircraftJapanLandEnableBit
    {
        get => _aircraftJapanLandEnableBit;
        set => SetProperty(ref _aircraftJapanLandEnableBit, value);
    }

    private double _aircraftOffshoreKm = 20;
    public double AircraftOffshoreKm
    {
        get => _aircraftOffshoreKm;
        set => SetProperty(ref _aircraftOffshoreKm, double.IsFinite(value) ? Math.Clamp(value, 0, 50) : 20);
    }
    internal double? AircraftLandLimitKm => AircraftJapanLandEnableBit ? AircraftOffshoreKm : null;

    private int _aircraftOrbitWeight = 1;
    public int AircraftOrbitWeight
    {
        get => _aircraftOrbitWeight;
        set => SetProperty(ref _aircraftOrbitWeight, Math.Clamp(value, 1, MaximumWeight));
    }
    private bool _largeAircraftOrbitEnableBit;
    private int _largeAircraftOrbitWeight = 1;
    private double _largeAircraftOrbitDistance = 12000, _largeAircraftApproachSeconds = 60, _largeAircraftOrbitSpeed = 1;
    public bool LargeAircraftOrbitEnableBit
    {
        get => _largeAircraftOrbitEnableBit;
        set => SetProperty(ref _largeAircraftOrbitEnableBit, value);
    }
    public int LargeAircraftOrbitWeight
    {
        get => _largeAircraftOrbitWeight;
        set => SetProperty(ref _largeAircraftOrbitWeight, Math.Clamp(value, 1, MaximumWeight));
    }
    private bool _largeAircraftCinematicEnableBit = true;
    private int _largeAircraftCinematicPercent = 50;
    public bool LargeAircraftCinematicEnableBit
    {
        get => _largeAircraftCinematicEnableBit;
        set => SetProperty(ref _largeAircraftCinematicEnableBit, value);
    }
    public int LargeAircraftCinematicPercent
    {
        get => _largeAircraftCinematicPercent;
        set => SetProperty(ref _largeAircraftCinematicPercent, Math.Clamp(value, 0, 100));
    }
    private bool _largeAircraftContrailEnableBit = true;
    public bool LargeAircraftContrailEnableBit
    {
        get => _largeAircraftContrailEnableBit;
        set => SetProperty(ref _largeAircraftContrailEnableBit, value);
    }
    private int _largeAircraftContrailPercent = 65;
    public int LargeAircraftContrailPercent
    {
        get => _largeAircraftContrailPercent;
        set => SetProperty(ref _largeAircraftContrailPercent, Math.Clamp(value, 0, 100));
    }
    private int _largeAircraftContrailAltitudeFt = 26000;
    public int LargeAircraftContrailAltitudeFt
    {
        get => _largeAircraftContrailAltitudeFt;
        set => SetProperty(ref _largeAircraftContrailAltitudeFt, Math.Clamp(value, 0, 60000));
    }
    private bool _largeAircraftSwayEnableBit = true;
    public bool LargeAircraftSwayEnableBit
    {
        get => _largeAircraftSwayEnableBit;
        set => SetProperty(ref _largeAircraftSwayEnableBit, value);
    }
    public double LargeAircraftOrbitDistanceMeters
    {
        get => _largeAircraftOrbitDistance;
        set => SetProperty(ref _largeAircraftOrbitDistance, double.IsFinite(value) ? Math.Clamp(value, 6000, 50000) : 12000);
    }
    public double LargeAircraftApproachSeconds
    {
        get => _largeAircraftApproachSeconds;
        set => SetProperty(ref _largeAircraftApproachSeconds, double.IsFinite(value) ? Math.Clamp(value, 3, 60) : 60);
    }
    private double _largeAircraftFollowApproachSeconds = 60, _largeAircraftOrbitSeconds,
        _largeAircraftFixedSeconds = 30, _largeAircraftShotSeconds, _largeAircraftSolarSeconds = 30;

    public double LargeAircraftFollowApproachSeconds
    {
        get => _largeAircraftFollowApproachSeconds;
        set => SetProperty(ref _largeAircraftFollowApproachSeconds, double.IsFinite(value) ? Math.Clamp(value, 3, 180) : 60);
    }

    // A zero override retains the original orbit and shot-specific timelines.
    private static double FollowSeconds(double value, double fallback) =>
        !double.IsFinite(value) || (fallback == 0 && value <= 0) ? fallback : Math.Clamp(value, 1, 3600);

    public double LargeAircraftOrbitSeconds
    {
        get => _largeAircraftOrbitSeconds;
        set => SetProperty(ref _largeAircraftOrbitSeconds, FollowSeconds(value, 0));
    }
    public double LargeAircraftFixedSeconds
    {
        get => _largeAircraftFixedSeconds;
        set => SetProperty(ref _largeAircraftFixedSeconds, FollowSeconds(value, 30));
    }
    public double LargeAircraftShotSeconds
    {
        get => _largeAircraftShotSeconds;
        set => SetProperty(ref _largeAircraftShotSeconds, FollowSeconds(value, 0));
    }
    public double LargeAircraftSolarSeconds
    {
        get => _largeAircraftSolarSeconds;
        set => SetProperty(ref _largeAircraftSolarSeconds, FollowSeconds(value, 30));
    }

    public double LargeAircraftOrbitSpeedDegPerSecond
    {
        get => _largeAircraftOrbitSpeed;
        set => SetProperty(ref _largeAircraftOrbitSpeed, double.IsFinite(value) ? Math.Clamp(value, .5, 15) : 1);
    }
    private int _majorAirportOverviewWeight = 1;
    public int MajorAirportOverviewWeight
    {
        get => _majorAirportOverviewWeight;
        set => SetProperty(ref _majorAirportOverviewWeight, Math.Clamp(value, 1, MaximumWeight));
    }
    private int _majorAirportStandardViewWeight = 1;
    public int MajorAirportStandardViewWeight
    {
        get => _majorAirportStandardViewWeight;
        set => SetProperty(ref _majorAirportStandardViewWeight, Math.Clamp(value, 1, MaximumWeight));
    }
    private int _majorAirportZoomWeight = 1;
    public int MajorAirportZoomWeight
    {
        get => _majorAirportZoomWeight;
        set => SetProperty(ref _majorAirportZoomWeight, Math.Clamp(value, 1, MaximumWeight));
    }

    private bool _enableBit;
    private bool _airportApproachEnableBit;
    public bool AirportApproachEnableBit
    {
        get => _airportApproachEnableBit;
        set => SetProperty(ref _airportApproachEnableBit, value);
    }
    private bool _airportCinematicApproachEnableBit = true;
    private bool _airportCinematicStayEnableBit = true;
    private bool _airportFilmPriorityEnableBit = true;
    private double _airportFilmApproachSeconds = 60;
    private double _airportFilmSpeed = 1;
    private int _airportFilmStayPercent = 50;
    private int _airportFilmApproachWeight = 2;
    public bool AirportCinematicApproachEnableBit
    {
        get => _airportCinematicApproachEnableBit;
        set => SetProperty(ref _airportCinematicApproachEnableBit, value);
    }
    public bool AirportCinematicStayEnableBit
    {
        get => _airportCinematicStayEnableBit;
        set => SetProperty(ref _airportCinematicStayEnableBit, value);
    }
    public bool AirportFilmPriorityEnableBit
    {
        get => _airportFilmPriorityEnableBit;
        set => SetProperty(ref _airportFilmPriorityEnableBit, value);
    }
    public double AirportFilmApproachSeconds
    {
        get => _airportFilmApproachSeconds;
        set => SetProperty(ref _airportFilmApproachSeconds, double.IsFinite(value) ? Math.Clamp(value, 10, 180) : 60);
    }
    public double AirportFilmSpeed
    {
        get => _airportFilmSpeed;
        set => SetProperty(ref _airportFilmSpeed, double.IsFinite(value) ? Math.Clamp(value, .5, 2) : 1);
    }
    public int AirportFilmStayPercent
    {
        get => _airportFilmStayPercent;
        set => SetProperty(ref _airportFilmStayPercent, Math.Clamp(value, 0, 100));
    }
    public int AirportFilmApproachWeight
    {
        get => _airportFilmApproachWeight;
        set => SetProperty(ref _airportFilmApproachWeight, Math.Clamp(value, 1, MaximumWeight));
    }

    // Store settings by name so adding or reordering shots preserves existing profiles.
    [JsonInclude]
    internal Dictionary<string, AirportFilmOption> AirportFilms { get; private set; } = [];
    internal AirportFilmOption Film(AirportFilmMode mode)
    {
        AirportFilms ??= [];
        string key = mode.ToString();
        if (!AirportFilms.TryGetValue(key, out var option) || option == null)
            AirportFilms[key] = option = new();
        return option;
    }

    private bool _fixedAirportEnableBit = true;
    private bool _airportOrbitEnableBit;
    private bool _aircraftOrbitEnableBit;
    private double _airportOrbitSpeedDegPerSecond = AirportOrbitSpeedLimit;
    private double _aircraftOrbitSpeedDegPerSecond = AircraftOrbitSpeedLimit;
    private bool _prioritizeTraffic = true;
    private bool _majorAirportPriorityEnableBit;
    private int _majorAirportPriorityRegionalInterval = 7;
    private double _staySeconds = 30;
    private double _minimumPitchDeg = 25;
    private double _maximumPitchDeg = 35;
    private double _minimumCameraDistanceMeters = 5000;
    private double _maximumCameraDistanceMeters = 7000;
    private double _majorAirportZoomMinimumPitchDeg = 15;
    private double _majorAirportZoomMaximumPitchDeg = 24;
    private double _majorAirportZoomMinimumCameraDistanceMeters = 500;
    private double _majorAirportZoomMaximumCameraDistanceMeters = 10000;
    private double _majorAirportOverviewHeightMeters = 15000;
    private double _majorAirportOverviewDistanceMeters = 25000;
    private bool _majorAirportOverviewEnableBit = true;
    private bool _majorAirportZoomEnableBit;
    private bool _majorAirportStandardViewEnableBit;
    private double _fadeSeconds = 1;
    private bool _preloadEnableBit;
    private bool _fadeOutBeforeCameraChangeEnableBit;
    private string _intermissionViewpoint1 = "";
    private string _intermissionViewpoint2 = "";
    private string _intermissionViewpoint3 = "";
    private string _intermissionViewpoint4 = "";
    private string _intermissionViewpoint5 = "";

    public bool EnableBit { get => _enableBit; set => SetProperty(ref _enableBit, value); }
    public bool FixedAirportEnableBit { get => _fixedAirportEnableBit; set => SetProperty(ref _fixedAirportEnableBit, value); }
    public bool AirportOrbitEnableBit { get => _airportOrbitEnableBit; set => SetProperty(ref _airportOrbitEnableBit, value); }
    public bool AircraftOrbitEnableBit { get => _aircraftOrbitEnableBit; set => SetProperty(ref _aircraftOrbitEnableBit, value); }
    public double AirportOrbitSpeedDegPerSecond
    {
        get => _airportOrbitSpeedDegPerSecond;
        set => SetProperty(ref _airportOrbitSpeedDegPerSecond,
            double.IsFinite(value) ? Math.Clamp(value, 0.5, AirportOrbitSpeedLimit) : AirportOrbitSpeedLimit);
    }
    public double AircraftOrbitSpeedDegPerSecond
    {
        get => _aircraftOrbitSpeedDegPerSecond;
        set => SetProperty(ref _aircraftOrbitSpeedDegPerSecond,
            double.IsFinite(value) ? Math.Clamp(value, 0.5, AircraftOrbitSpeedLimit) : AircraftOrbitSpeedLimit);
    }
    public bool PreloadEnableBit { get => _preloadEnableBit; set => SetProperty(ref _preloadEnableBit, value); }
    public bool FadeOutBeforeCameraChangeEnableBit
    {
        get => _fadeOutBeforeCameraChangeEnableBit;
        set => SetProperty(ref _fadeOutBeforeCameraChangeEnableBit, value);
    }
    public bool PrioritizeTraffic { get => _prioritizeTraffic; set => SetProperty(ref _prioritizeTraffic, value); }
    public bool MajorAirportPriorityEnableBit
    {
        get => _majorAirportPriorityEnableBit;
        set => SetProperty(ref _majorAirportPriorityEnableBit, value);
    }
    public int MajorAirportPriorityRegionalInterval
    {
        get => _majorAirportPriorityRegionalInterval;
        set => SetProperty(ref _majorAirportPriorityRegionalInterval, Math.Clamp(value, 1, 100));
    }
    public double StaySeconds
    {
        get => _staySeconds;
        set => SetProperty(ref _staySeconds, double.IsFinite(value) ? Math.Clamp(value, 1, 3600) : 30);
    }
    public double MinimumPitchDeg
    {
        get => _minimumPitchDeg;
        set => SetProperty(ref _minimumPitchDeg, double.IsFinite(value) ? Math.Clamp(value, 1, 80) : 25);
    }
    public double MaximumPitchDeg
    {
        get => _maximumPitchDeg;
        set => SetProperty(ref _maximumPitchDeg, double.IsFinite(value) ? Math.Clamp(value, 1, 80) : 35);
    }
    public double MinimumCameraDistanceMeters
    {
        get => _minimumCameraDistanceMeters;
        set => SetProperty(ref _minimumCameraDistanceMeters,
            double.IsFinite(value) ? Math.Clamp(value, 100, 100000) : 5000);
    }
    public double MaximumCameraDistanceMeters
    {
        get => _maximumCameraDistanceMeters;
        set => SetProperty(ref _maximumCameraDistanceMeters,
            double.IsFinite(value) ? Math.Clamp(value, 100, 100000) : 7000);
    }
    public double MajorAirportZoomMinimumPitchDeg
    {
        get => _majorAirportZoomMinimumPitchDeg;
        set => SetProperty(ref _majorAirportZoomMinimumPitchDeg, double.IsFinite(value) ? Math.Clamp(value, 1, 80) : 15);
    }
    public double MajorAirportZoomMaximumPitchDeg
    {
        get => _majorAirportZoomMaximumPitchDeg;
        set => SetProperty(ref _majorAirportZoomMaximumPitchDeg, double.IsFinite(value) ? Math.Clamp(value, 1, 80) : 24);
    }
    public double MajorAirportZoomMinimumCameraDistanceMeters
    {
        get => _majorAirportZoomMinimumCameraDistanceMeters;
        set => SetProperty(ref _majorAirportZoomMinimumCameraDistanceMeters,
            double.IsFinite(value) ? Math.Clamp(value, 100, 100000) : 500);
    }
    public double MajorAirportZoomMaximumCameraDistanceMeters
    {
        get => _majorAirportZoomMaximumCameraDistanceMeters;
        set => SetProperty(ref _majorAirportZoomMaximumCameraDistanceMeters,
            double.IsFinite(value) ? Math.Clamp(value, 100, 100000) : 10000);
    }
    public double MajorAirportOverviewHeightMeters
    {
        get => _majorAirportOverviewHeightMeters;
        set => SetProperty(ref _majorAirportOverviewHeightMeters,
            double.IsFinite(value) ? Math.Clamp(value, 1000, 50000) : 15000);
    }
    public double MajorAirportOverviewDistanceMeters
    {
        get => _majorAirportOverviewDistanceMeters;
        set => SetProperty(ref _majorAirportOverviewDistanceMeters,
            double.IsFinite(value) ? Math.Clamp(value, 1000, 100000) : 25000);
    }
    public bool MajorAirportOverviewEnableBit
    {
        get => _majorAirportOverviewEnableBit;
        set => SetProperty(ref _majorAirportOverviewEnableBit, value);
    }
    public bool MajorAirportStandardViewEnableBit
    {
        get => _majorAirportStandardViewEnableBit;
        set => SetProperty(ref _majorAirportStandardViewEnableBit, value);
    }
    public bool MajorAirportZoomEnableBit
    {
        get => _majorAirportZoomEnableBit;
        set => SetProperty(ref _majorAirportZoomEnableBit, value);
    }
    public double FadeSeconds
    {
        get => _fadeSeconds;
        set => SetProperty(ref _fadeSeconds, double.IsFinite(value) ? Math.Clamp(value, 0.2, 4) : 1);
    }
    public string IntermissionViewpoint1
    {
        get => _intermissionViewpoint1;
        set => SetProperty(ref _intermissionViewpoint1, NormalizeViewpoint(value));
    }
    public string IntermissionViewpoint2
    {
        get => _intermissionViewpoint2;
        set => SetProperty(ref _intermissionViewpoint2, NormalizeViewpoint(value));
    }
    public string IntermissionViewpoint3
    {
        get => _intermissionViewpoint3;
        set => SetProperty(ref _intermissionViewpoint3, NormalizeViewpoint(value));
    }
    public string IntermissionViewpoint4
    {
        get => _intermissionViewpoint4;
        set => SetProperty(ref _intermissionViewpoint4, NormalizeViewpoint(value));
    }
    public string IntermissionViewpoint5
    {
        get => _intermissionViewpoint5;
        set => SetProperty(ref _intermissionViewpoint5, NormalizeViewpoint(value));
    }

    internal IReadOnlyList<string> IntermissionViewpoints =>
    [
        IntermissionViewpoint1, IntermissionViewpoint2, IntermissionViewpoint3,
        IntermissionViewpoint4, IntermissionViewpoint5
    ];

    private static string NormalizeViewpoint(string? value)
    {
        var index = ViewpointGrid.ParseLabel(value);
        return ViewpointGrid.IsValidIndex(index) ? ViewpointGrid.GetLabel(index) : "";
    }

    // Scale only when the old ratio exceeds the 1..100 picker range.
    private static int Fit(int value, int maximum) =>
        (int)Math.Round(value * (double)MaximumWeight / Math.Max(MaximumWeight, maximum), MidpointRounding.AwayFromZero);

    private void MigrateCameraWeights(bool hasStayPercent)
    {
        int airport = (FixedAirportEnableBit ? FixedAirportWeight : 0) +
                      (AirportOrbitEnableBit ? AirportOrbitWeight : 0);
        int local = AircraftOrbitEnableBit ? AircraftOrbitWeight : 0;
        int large = LargeAircraftOrbitEnableBit ? LargeAircraftOrbitWeight : 0;
        int maximum = Math.Max(airport, local + large);
        AirportGroup.EnableBit = airport > 0;
        AirportGroup.Weight = Fit(airport, maximum);
        AircraftGroup.EnableBit = local + large > 0;
        AircraftGroup.Weight = Fit(local + large, maximum);

        // Flatten the former large-aircraft percentages. One eligible solar
        // shot used to draw 60% of large-aircraft visits (60:40 = 3:2).
        int percent = LargeAircraftCinematicEnableBit ? LargeAircraftCinematicPercent : 0;
        var kinds = Enum.GetValues<AircraftShotKind>();
        int total = 2 * 100 * kinds.Length;
        int normal = large * (100 - percent) * kinds.Length;
        int special = large * 2 * percent;
        int solar = large * total * 3 / 2;
        int limit = Math.Max(local * total, solar);
        NormalOrbit.EnableBit = FixedFollow.EnableBit = normal > 0;
        NormalOrbit.Weight = FixedFollow.Weight = Fit(normal, limit);
        Sunrise.EnableBit = Sunset.EnableBit = solar > 0;
        Sunrise.Weight = Sunset.Weight = Fit(solar, limit);
        foreach (var kind in kinds)
        {
            var option = Shot(kind);
            option.EnableBit = special > 0;
            option.Weight = Fit(special, limit);
        }
        if (local > 0 && large > 0) AircraftOrbitWeight = Fit(local * total, limit);

        // Keep approach settings intact. Only the post-arrival shots share
        // their draw with the fixed and orbit cameras.
        if (!hasStayPercent) return;
        if (AirportFilmStayPercent == 0) AirportCinematicStayEnableBit = false;
        if (!AirportCinematicStayEnableBit || airport == 0) return;
        var stay = Enum.GetValues<AirportFilmMode>().Where(mode => mode >= AirportFilmMode.RunwayAlong)
            .Select(Film).Where(option => option.EnableBit).ToArray();
        if (stay.Length == 0) return;
        if (AirportFilmStayPercent == 100)
        {
            FixedAirportEnableBit = AirportOrbitEnableBit = false;
            return;
        }
        int basicFactor = (100 - AirportFilmStayPercent) * stay.Sum(option => option.Weight);
        int filmFactor = AirportFilmStayPercent * airport;
        int basicMax = Math.Max(FixedAirportEnableBit ? FixedAirportWeight : 0, AirportOrbitEnableBit ? AirportOrbitWeight : 0);
        int stayMax = Math.Max(basicFactor * basicMax, filmFactor * stay.Max(option => option.Weight));
        if (FixedAirportEnableBit) FixedAirportWeight = Fit(FixedAirportWeight * basicFactor, stayMax);
        if (AirportOrbitEnableBit) AirportOrbitWeight = Fit(AirportOrbitWeight * basicFactor, stayMax);
        foreach (var option in stay) option.Weight = Fit(option.Weight * filmFactor, stayMax);
    }

    public static AirportTourSettings Load(string path)
    {
        if (!File.Exists(path)) return new();
        var json = File.ReadAllText(path);
        var result = JsonSerializer.Deserialize<AirportTourSettings>(json) ?? new();
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind == JsonValueKind.Object
            && !document.RootElement.TryGetProperty(nameof(StaySeconds), out _)
            && document.RootElement.TryGetProperty("IntervalSeconds", out var oldInterval)
            && oldInterval.ValueKind == JsonValueKind.Number
            && oldInterval.TryGetDouble(out var seconds) && double.IsFinite(seconds))
        {
            // The previous interval included both fades and a 150 ms black frame.
            // Preserve the viewing time when opening an existing profile.
            result.StaySeconds = Math.Clamp(seconds, 10, 3600) - 2 * result.FadeSeconds - 0.15;
        }
        if (document.RootElement.ValueKind == JsonValueKind.Object
            && !document.RootElement.TryGetProperty(nameof(AirportGroup), out _)
            && !document.RootElement.TryGetProperty(nameof(AircraftGroup), out _))
            result.MigrateCameraWeights(document.RootElement.TryGetProperty(nameof(AirportFilmStayPercent), out _));
        return result;
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, path, overwrite: true);
    }
}
