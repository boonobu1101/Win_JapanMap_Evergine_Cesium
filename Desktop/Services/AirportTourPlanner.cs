using System.IO;
using System.Reflection;
using System.Text.Json;
using Win_AirMap.Models;
using Win_AirMap.Services;
using Win_JapanMap.Aircraft;
using Win_JapanMap.Settings;

namespace Win_JapanMap.Services;

public sealed record TourAirport(
    string Code,
    string Name,
    string EnglishName,
    string IataCode,
    double Latitude,
    double Longitude,
    double ElevationMeters);
public sealed record AirportTourFramingPoint(double Latitude, double Longitude);
public sealed record AirportTourShot(
    TourAirport Airport,
    double HeadingDeg,
    double PitchDeg,
    double CameraHeightMeters,
    int AircraftCount,
    bool IsMajorAirportOverview,
    double? CameraDistanceMeters,
    bool IsMajorAirportStandardView = false,
    bool IsPriorityRegionalSelection = false)
{
    public bool IsMajorAirportZoom { get; init; }
}

internal sealed class AirportTourPlanner
{
    internal const double PresenceRadiusNm = 3;
    internal const double PresenceMaxAgeSeconds = 120;
    internal const double PresenceMaximumAltitudeFt = 1_500;
    internal const double PresenceMinimumGroundSpeedKt = 30;
    internal const double PriorityMovementMinimumGroundSpeedKt = 10;
    internal const double PriorityMovementMaximumGroundSpeedKt = 100;
    internal const double PriorityMovementMinimumSpeedChangeKt = 5;
    internal const double PriorityRegionalAirportRadiusNm = 1;
    internal const int DefaultPriorityRegionalAirportInterval = 7;
    internal const double MajorAirportOverviewRadiusNm = 30;
    internal static IReadOnlySet<string> MajorAirportCodes { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "RJTT", // Haneda
        "RJAA", // Narita
        "RJBB", // Kansai
        "RJGG", // Chubu
        "RJFF", // Fukuoka
        "RJCC", // New Chitose
        "ROAH"  // Naha
    };
    private readonly Random _random;
    private readonly Dictionary<string, long> _lastVisit = new();
    private readonly Dictionary<string, int> _visitCounts = new();
    private readonly Dictionary<string, double> _headings = new();
    private string? _current;
    private long _visit;
    internal static IReadOnlyList<TourAirport> Airports { get; } = LoadAirports();
    private static readonly Dictionary<string, AirportTourFramingPoint[]> RunwayFraming = LoadRunwayFraming();
    internal static AirportTourFramingPoint[] GetRunwayFraming(TourAirport airport)
    {
        if (RunwayFraming.TryGetValue(airport.Code, out var points) && points.Length > 0) return points;
        const double fallbackRadiusMeters = 1_200;
        var latitudeOffset = fallbackRadiusMeters / 111_320d;
        var longitudeOffset = latitudeOffset / Math.Max(.1, Math.Cos(airport.Latitude * Math.PI / 180));
        return
        [
            new(airport.Latitude - latitudeOffset, airport.Longitude),
            new(airport.Latitude + latitudeOffset, airport.Longitude),
            new(airport.Latitude, airport.Longitude - longitudeOffset),
            new(airport.Latitude, airport.Longitude + longitudeOffset)
        ];
    }

    internal static IReadOnlyList<AirportRunwayPoint> GetAircraftRunwayPoints(TourAirport airport)
        => GetRunwayFraming(airport)
            .Select(point => new AirportRunwayPoint(point.Latitude, point.Longitude))
            .ToArray();

    private static Dictionary<string, AirportTourFramingPoint[]> LoadRunwayFraming()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Win_JapanMap.Data.airport-runway-framing.json")
            ?? throw new FileNotFoundException("空港視点用の滑走路データがありません。");
        return JsonSerializer.Deserialize<Dictionary<string, AirportTourFramingPoint[]>>(stream)!;
    }
    private static IReadOnlyList<TourAirport> MajorAirports { get; } = Airports
        .Where(airport => MajorAirportCodes.Contains(airport.Code))
        .ToArray();

    internal AirportTourPlanner(Random? random = null) => _random = random ?? Random.Shared;

    private static IReadOnlyList<TourAirport> LoadAirports()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Win_JapanMap.Data.japan-airports.json")
            ?? throw new FileNotFoundException("全国空港データがありません。");
        return JsonSerializer.Deserialize<TourAirport[]>(stream)!;
    }

    private enum MajorView { Overview, Standard, Zoom }

    // Keep the original five-stop schedule for equal weights. Only the view
    // within an existing major-airport slot is eligible for a weighted draw.
    private static bool WeightedViews(AirportTourSettings s, bool overview, bool standard) =>
        (overview && standard && s.MajorAirportOverviewWeight != s.MajorAirportStandardViewWeight)
        || (s.MajorAirportZoomEnableBit &&
            ((overview && s.MajorAirportOverviewWeight != s.MajorAirportZoomWeight)
            || (standard && s.MajorAirportStandardViewWeight != s.MajorAirportZoomWeight)));

    private MajorView? DrawMajorView(AirportTourSettings s, bool overview, bool standard, bool zoom) =>
        TourWeights.Draw(_random,
            (MajorView.Overview, overview ? s.MajorAirportOverviewWeight : 0),
            (MajorView.Standard, standard ? s.MajorAirportStandardViewWeight : 0),
            (MajorView.Zoom, zoom ? s.MajorAirportZoomWeight : 0));

    internal AirportTourShot? Next(
        IReadOnlyList<RenderedAircraft> aircraft,
        bool prioritizeTraffic,
        double minimumPitchDeg = 25,
        double maximumPitchDeg = 35,
        double minimumCameraDistanceMeters = 5000,
        double maximumCameraDistanceMeters = 7000,
        bool showGroundAircraft = true,
        double majorAirportOverviewHeightMeters = 15000,
        double majorAirportOverviewDistanceMeters = 25000,
        double maxAircraftAgeSeconds = PresenceMaxAgeSeconds,
        bool forceMajorAirportOverview = false,
        bool recordVisit = true,
        bool enableMajorAirportOverview = true,
        bool enableMajorAirportStandardView = false,
        string? preferredAirportCode = null,
        bool enableMajorAirportPriority = false,
        int priorityRegionalAirportInterval = DefaultPriorityRegionalAirportInterval,
        int automaticSelectionIndex = 0,
        IReadOnlyDictionary<string, RenderedAircraft>? requiredOrbitTargets = null,
        AirportTourSettings? zoomSettings = null)
    {
        var maximumAge = double.IsFinite(maxAircraftAgeSeconds)
            ? Math.Max(0, maxAircraftAgeSeconds) : PresenceMaxAgeSeconds;
        var normalizedRegionalInterval = Math.Clamp(priorityRegionalAirportInterval, 1, 100);
        var priorityRegionalVisit = enableMajorAirportPriority
            && automaticSelectionIndex >= 0
            && automaticSelectionIndex % normalizedRegionalInterval == normalizedRegionalInterval - 1;
        var nearbyAircraft = NearbyAircraftByAirport(aircraft, showGroundAircraft, maximumAge);
        var majorOverviewAircraft = NearbyAircraftByAirport(
            aircraft, false, maximumAge, MajorAirportOverviewRadiusNm, MajorAirports);
        var priorityRegionalAircraft = priorityRegionalVisit
            ? NearbyAircraftByAirport(aircraft, showGroundAircraft, maximumAge,
                PriorityRegionalAirportRadiusNm, Airports, PriorityMovementMinimumGroundSpeedKt)
            : new Dictionary<string, List<RenderedAircraft>>(StringComparer.OrdinalIgnoreCase);
        // Aircraft-only visits can start with a final approach outside the
        // usual airport presence radius. Keep the normal counts where available.
        if (requiredOrbitTargets is not null)
        {
            foreach (var (code, target) in requiredOrbitTargets)
                nearbyAircraft.TryAdd(code, [target]);
        }
        bool CanVisit(TourAirport airport) => requiredOrbitTargets?.ContainsKey(airport.Code) ?? true;
        var populated = Airports.Where(a => CanVisit(a) && nearbyAircraft.ContainsKey(a.Code)).ToArray();
        var candidates = populated.Where(a => a.Code != _current).ToArray();
        // When the currently displayed airport is temporarily the only populated
        // airport, keep the tour alive by selecting it again with a new angle.
        // Otherwise the camera appears to stop until traffic is found elsewhere.
        if (candidates.Length == 0) candidates = populated;

        // With both modes enabled, each five-visit cycle is nationwide,
        // overview, standard, overview, standard. Planning a preload does not
        // advance the cycle; only committing the selected shot advances it.
        var bothMajorModes = enableMajorAirportOverview && enableMajorAirportStandardView;
        var cycleSlot = _visit % 5;
        var zoomEnabled = zoomSettings?.MajorAirportZoomEnableBit == true;
        // Keep the regional visit even when it coincides with every fifth stop.
        var nextIsRegional = enableMajorAirportPriority
            && (automaticSelectionIndex + 1L) % normalizedRegionalInterval == normalizedRegionalInterval - 1;
        var zoomSlot = zoomEnabled && !priorityRegionalVisit && !forceMajorAirportOverview
            && (cycleSlot == 4 || cycleSlot == 3 && nextIsRegional);
        var automaticMajorVisit = zoomSlot || !priorityRegionalVisit && (bothMajorModes
            ? cycleSlot != 0
            : cycleSlot == (zoomEnabled ? 2 : 4) && (enableMajorAirportOverview || enableMajorAirportStandardView));
        var majorVisit = forceMajorAirportOverview || automaticMajorVisit;
        var preferOverview = forceMajorAirportOverview || !zoomSlot && enableMajorAirportOverview
            && (!enableMajorAirportStandardView || cycleSlot is 1 or 3);
        var overviewCandidates = majorVisit && enableMajorAirportOverview || forceMajorAirportOverview
            ? MajorAirports.Where(a => a.Code != _current && CanVisit(a) && majorOverviewAircraft.ContainsKey(a.Code)).ToArray()
            : [];
        bool weighted = automaticMajorVisit && !forceMajorAirportOverview && zoomSettings != null
            && WeightedViews(zoomSettings, enableMajorAirportOverview, enableMajorAirportStandardView);
        var standardCandidates = automaticMajorVisit && (enableMajorAirportStandardView || zoomSlot || weighted && zoomEnabled)
            ? MajorAirports.Where(a => a.Code != _current && CanVisit(a) && nearbyAircraft.ContainsKey(a.Code)).ToArray()
            : [];
        if (forceMajorAirportOverview && overviewCandidates.Length == 0)
        {
            // The button must still work when the current airport is the only
            // populated major airport. A new angle makes the repeat visible.
            overviewCandidates = MajorAirports.Where(a => majorOverviewAircraft.ContainsKey(a.Code)).ToArray();
        }
        if (forceMajorAirportOverview && overviewCandidates.Length == 0) return null;
        if (weighted)
        {
            var view = DrawMajorView(zoomSettings!, overviewCandidates.Length > 0,
                enableMajorAirportStandardView && standardCandidates.Length > 0,
                zoomEnabled && standardCandidates.Length > 0);
            preferOverview = view == MajorView.Overview;
            zoomSlot = view == MajorView.Zoom;
        }
        var isMajorAirportOverview = preferOverview
            ? overviewCandidates.Length > 0
            : standardCandidates.Length == 0 && overviewCandidates.Length > 0;
        var majorCandidates = isMajorAirportOverview ? overviewCandidates : standardCandidates;
        var isZoom = zoomSlot && standardCandidates.Length > 0;
        var isMajorAirportStandardView = majorCandidates.Length > 0 && !isMajorAirportOverview && !isZoom;
        if (majorCandidates.Length == 0 && candidates.Length == 0
            && (!priorityRegionalVisit || priorityRegionalAircraft.Count == 0)) return null;
        var selectionPool = majorCandidates.Length > 0 ? majorCandidates : candidates;
        var isPriorityRegionalSelection = false;
        if (enableMajorAirportPriority && !forceMajorAirportOverview)
        {
            var priorityMajorCandidates = candidates
                .Where(airport => MajorAirportCodes.Contains(airport.Code))
                .ToArray();
            if (priorityMajorCandidates.Length == 0)
            {
                priorityMajorCandidates = populated
                    .Where(airport => MajorAirportCodes.Contains(airport.Code))
                    .ToArray();
            }
            var priorityRegionalCandidates = priorityRegionalVisit
                ? Airports.Where(airport => airport.Code != _current
                    && CanVisit(airport)
                    && !MajorAirportCodes.Contains(airport.Code)
                    && priorityRegionalAircraft.TryGetValue(airport.Code, out var regionalAircraft)
                    && regionalAircraft.Any(IsPriorityRegionalMovementAircraft)).ToArray()
                : [];
            if (priorityRegionalCandidates.Length > 0)
            {
                selectionPool = priorityRegionalCandidates;
                isMajorAirportOverview = false;
                isMajorAirportStandardView = false;
                isPriorityRegionalSelection = true;
            }
            else if (priorityMajorCandidates.Length > 0 && majorCandidates.Length == 0)
            {
                selectionPool = priorityMajorCandidates;
            }
        }
        if (selectionPool.Length == 0) return null;
        var preferredAirport = string.IsNullOrWhiteSpace(preferredAirportCode)
            ? null
            : selectionPool.FirstOrDefault(airport => string.Equals(
                airport.Code, preferredAirportCode.Trim(), StringComparison.OrdinalIgnoreCase));
        var explore = !prioritizeTraffic || _visit % 4 == 3;
        var ranked = selectionPool.Select(a => new
        {
            Airport = a,
            VisitCount = _visitCounts.GetValueOrDefault(a.Code),
            Score = explore || majorVisit ? 0 : TrafficScore(a, aircraft) / (1 + RecentVisitPenalty(a.Code)),
            LastVisit = _lastVisit.GetValueOrDefault(a.Code, -1),
            Tie = _random.NextDouble()
        });
        var next = preferredAirport ?? ranked
            .OrderBy(a => a.VisitCount)
            .ThenBy(a => a.LastVisit)
            .ThenByDescending(a => a.Score)
            .ThenBy(a => a.Tie)
            .First().Airport;
        var aircraftForView = isMajorAirportOverview
            ? majorOverviewAircraft[next.Code]
            : isPriorityRegionalSelection
                ? priorityRegionalAircraft[next.Code]
                : nearbyAircraft[next.Code];
        var closestAircraft = aircraftForView
            .MinBy(plane => GeoMath.DistanceNm(next.Latitude, next.Longitude, plane.Lat, plane.Lon))!;
        var closestDistance = GeoMath.DistanceNm(next.Latitude, next.Longitude, closestAircraft.Lat, closestAircraft.Lon);
        // Put an aircraft outside the airport center in front of the camera when possible.
        double? aircraftBearing = closestDistance >= 0.2
            ? BearingDeg(next.Latitude, next.Longitude, closestAircraft.Lat, closestAircraft.Lon) : null;
        var heading = SelectHeading(_random, PreviousHeading(next), aircraftBearing);
        double height;
        double pitch;
        double? cameraDistanceMeters = null;
        if (isMajorAirportOverview)
        {
            height = double.IsFinite(majorAirportOverviewHeightMeters)
                ? Math.Clamp(majorAirportOverviewHeightMeters, 1000, 50000) : 15000;
            cameraDistanceMeters = double.IsFinite(majorAirportOverviewDistanceMeters)
                ? Math.Clamp(majorAirportOverviewDistanceMeters, 1000, 100000) : 25000;
            pitch = -Math.Atan2(height, cameraDistanceMeters.Value) * 180 / Math.PI;
        }
        else
        {
            if (isZoom && zoomSettings is not null)
            {
                minimumPitchDeg = zoomSettings.MajorAirportZoomMinimumPitchDeg;
                maximumPitchDeg = zoomSettings.MajorAirportZoomMaximumPitchDeg;
                minimumCameraDistanceMeters = zoomSettings.MajorAirportZoomMinimumCameraDistanceMeters;
                maximumCameraDistanceMeters = zoomSettings.MajorAirportZoomMaximumCameraDistanceMeters;
            }
            (pitch, var distance, height) = SelectNormalView(_random, minimumPitchDeg, maximumPitchDeg,
                minimumCameraDistanceMeters, maximumCameraDistanceMeters);
            cameraDistanceMeters = distance;
        }
        var shot = new AirportTourShot(next, heading, pitch, height, aircraftForView.Count,
            isMajorAirportOverview, cameraDistanceMeters, isMajorAirportStandardView,
            isPriorityRegionalSelection) { IsMajorAirportZoom = isZoom };
        if (recordVisit) CommitPlanned(shot);
        return shot;
    }

    private static (double Minimum, double Maximum) NormalizeRange(
        double first, double second, double absoluteMinimum, double absoluteMaximum,
        double fallbackMinimum, double fallbackMaximum)
    {
        var a = double.IsFinite(first) ? Math.Clamp(first, absoluteMinimum, absoluteMaximum) : fallbackMinimum;
        var b = double.IsFinite(second) ? Math.Clamp(second, absoluteMinimum, absoluteMaximum) : fallbackMaximum;
        return (Math.Min(a, b), Math.Max(a, b));
    }

    internal static TourAirport? NextSpecifiedAirport(string codes, TourAirport? current,
        IReadOnlyDictionary<string, RenderedAircraft>? requiredTargets = null)
    {
        var route = new List<TourAirport>();
        foreach (var code in codes.Split(new[] { ',', '、', '，', ' ', '　', ';' },
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var airport = Airports.FirstOrDefault(a => a.Code.Equals(code, StringComparison.OrdinalIgnoreCase)
                || string.Equals(a.IataCode, code, StringComparison.OrdinalIgnoreCase) || a.Name == code);
            if (airport is null) return null;
            if (!route.Contains(airport)) route.Add(airport);
        }
        var start = current is null ? 0 : route.IndexOf(current) + 1;
        for (var i = 0; i < route.Count; i++)
        {
            var airport = route[(start + i) % route.Count];
            if (requiredTargets is null || requiredTargets.ContainsKey(airport.Code)) return airport;
        }
        return null;
    }

    internal AirportTourShot PlanSpecifiedShot(TourAirport airport, AirportTourSettings settings,
        int aircraftCount, int cycle, bool airportCamera)
    {
        var shot = PlanManualShot(airport, settings) with { AircraftCount = aircraftCount };
        if (!airportCamera || !MajorAirportCodes.Contains(airport.Code)) return shot;
        var slot = cycle % 5;
        bool overview = settings.MajorAirportOverviewEnableBit, standard = settings.MajorAirportStandardViewEnableBit;
        bool zoom = settings.MajorAirportZoomEnableBit;
        bool zoomSlot = zoom && slot == 4;
        bool majorSlot = overview && standard ? slot != 0 : (overview || standard) && slot == (zoom ? 2 : 4);
        if (!zoomSlot && !majorSlot) return shot;
        var view = WeightedViews(settings, overview, standard)
            ? DrawMajorView(settings, overview, standard, zoom)
            : zoomSlot ? MajorView.Zoom : overview && (!standard || slot is 1 or 3) ? MajorView.Overview : MajorView.Standard;
        if (view == MajorView.Zoom)
            return CreateDirectShot(airport, settings.MajorAirportZoomMinimumPitchDeg,
                settings.MajorAirportZoomMaximumPitchDeg, settings.MajorAirportZoomMinimumCameraDistanceMeters,
                settings.MajorAirportZoomMaximumCameraDistanceMeters, _random, shot.HeadingDeg)
                with { AircraftCount = aircraftCount, IsMajorAirportZoom = true };

        if (view == MajorView.Standard)
            return shot with { IsMajorAirportStandardView = true };
        var height = settings.MajorAirportOverviewHeightMeters;
        var distance = settings.MajorAirportOverviewDistanceMeters;
        return shot with { IsMajorAirportOverview = true, CameraHeightMeters = height,
            CameraDistanceMeters = distance, PitchDeg = -Math.Atan2(height, distance) * 180 / Math.PI };
    }

    internal void CommitPlanned(AirportTourShot shot)
    {
        _visitCounts[shot.Airport.Code] = _visitCounts.GetValueOrDefault(shot.Airport.Code) + 1;
        _lastVisit[shot.Airport.Code] = _visit++;
        _current = shot.Airport.Code;
        RememberHeading(shot);
    }

    internal void RememberHeading(AirportTourShot shot) => _headings[shot.Airport.Code] = shot.HeadingDeg;

    private double? PreviousHeading(TourAirport airport)
        => _headings.TryGetValue(airport.Code, out var heading) ? heading : null;

    internal AirportTourShot PlanManualShot(TourAirport airport, AirportTourSettings settings)
        => CreateDirectShot(airport, settings.MinimumPitchDeg, settings.MaximumPitchDeg,
            settings.MinimumCameraDistanceMeters, settings.MaximumCameraDistanceMeters, _random,
            SelectHeading(_random, PreviousHeading(airport)));

    internal static AirportTourShot CreateDirectShot(
        TourAirport airport,
        double minimumPitchDeg,
        double maximumPitchDeg,
        double minimumCameraDistanceMeters,
        double maximumCameraDistanceMeters,
        Random? random = null,
        double headingDeg = 0)
    {
        random ??= Random.Shared;
        var (pitch, distance, height) = SelectNormalView(random, minimumPitchDeg, maximumPitchDeg,
            minimumCameraDistanceMeters, maximumCameraDistanceMeters);
        return new AirportTourShot(airport, headingDeg, pitch, height, 0, false, distance);
    }

    private static double SelectHeading(Random random, double? previousHeading, double? aircraftBearing = null)
    {
        if (aircraftBearing is double bearing)
        {
            var heading = (bearing - 25 + random.NextDouble() * 50 + 360) % 360;
            if (previousHeading is null || Math.Abs((heading - previousHeading.Value + 540) % 360 - 180) >= 90)
                return heading;
        }
        return previousHeading is double previous
            ? (previous + 90 + random.NextDouble() * 180) % 360 : random.NextDouble() * 360;
    }

    private static (double Pitch, double Distance, double Height) SelectNormalView(
        Random random, double minimumPitchDeg, double maximumPitchDeg,
        double minimumCameraDistanceMeters, double maximumCameraDistanceMeters)
    {
        var pitchBounds = NormalizeRange(minimumPitchDeg, maximumPitchDeg, 1, 80, 25, 35);
        var distanceBounds = NormalizeRange(minimumCameraDistanceMeters, maximumCameraDistanceMeters,
            100, 100000, 5000, 7000);
        var selectedPitch = pitchBounds.Minimum + random.NextDouble() * (pitchBounds.Maximum - pitchBounds.Minimum);
        var distance = distanceBounds.Minimum + random.NextDouble() * (distanceBounds.Maximum - distanceBounds.Minimum);
        // Cesium applies the same framing offset and then reports the actual camera height.
        return (-selectedPitch, distance, distance * Math.Tan(selectedPitch * Math.PI / 180));
    }

    internal static double StayDurationSeconds(double configuredStaySeconds, AirportTourShot shot)
        => shot.IsMajorAirportOverview
            ? configuredStaySeconds
            : StayDurationSeconds(configuredStaySeconds, shot.AircraftCount);

    internal static double StayDurationSeconds(double configuredStaySeconds, int aircraftCount)
        => aircraftCount <= 3 ? configuredStaySeconds / 2 : configuredStaySeconds;

    internal static int NearbyAircraftCount(
        TourAirport airport,
        IReadOnlyList<RenderedAircraft> aircraft,
        bool showGroundAircraft = true,
        double maxAircraftAgeSeconds = PresenceMaxAgeSeconds)
        => NearbyAircraftByAirport(aircraft, showGroundAircraft, maxAircraftAgeSeconds)
            .GetValueOrDefault(airport.Code)?.Count ?? 0;

    private static Dictionary<string, List<RenderedAircraft>> NearbyAircraftByAirport(
        IReadOnlyList<RenderedAircraft> aircraft,
        bool showGroundAircraft,
        double maxAircraftAgeSeconds,
        double radiusNm = PresenceRadiusNm,
        IReadOnlyList<TourAirport>? airportCandidates = null,
        double minimumGroundSpeedKt = PresenceMinimumGroundSpeedKt)
    {
        airportCandidates ??= Airports;
        var result = new Dictionary<string, List<RenderedAircraft>>(StringComparer.OrdinalIgnoreCase);
        foreach (var plane in aircraft)
        {
            if (!double.IsFinite(plane.Lat) || !double.IsFinite(plane.Lon) || !plane.IsFresh(maxAircraftAgeSeconds)
                || plane.GroundSpeedKt is not {} speed || speed < minimumGroundSpeedKt
                || (!showGroundAircraft && plane.IsGround)
                || !JapanAircraftClassifier.ShouldShow(plane)) continue;
            TourAirport? nearest = null;
            var nearestDistance = radiusNm;
            foreach (var airport in airportCandidates)
            {
                // Latitude alone costs at least 60 NM per degree. Skip distant
                // airports before computing the exact great-circle distance.
                if (Math.Abs(airport.Latitude - plane.Lat) * 60 > nearestDistance) continue;
                var distance = GeoMath.DistanceNm(airport.Latitude, airport.Longitude, plane.Lat, plane.Lon);
                if (distance > nearestDistance) continue;
                nearest = airport;
                nearestDistance = distance;
            }
            if (nearest is null || !IsPresenceEligible(nearest, plane, minimumGroundSpeedKt)) continue;
            if (!result.TryGetValue(nearest.Code, out var rows)) result[nearest.Code] = rows = [];
            rows.Add(plane);
        }
        return result;
    }

    internal static bool IsPresenceEligible(
        TourAirport airport,
        RenderedAircraft aircraft,
        double minimumGroundSpeedKt = PresenceMinimumGroundSpeedKt)
        => aircraft.CanStartTracking
            && aircraft.AltitudeFt - airport.ElevationMeters / 0.3048 is <= PresenceMaximumAltitudeFt
            && aircraft.GroundSpeedKt is { } groundSpeedKt
            && groundSpeedKt >= minimumGroundSpeedKt;

    internal static bool IsPriorityRegionalMovementAircraft(RenderedAircraft aircraft)
        => (aircraft.DisplayState is AircraftDisplayState.ArrivalCandidate
            or AircraftDisplayState.FinalApproach
            or AircraftDisplayState.LandingRoll
            or AircraftDisplayState.DepartureCandidate
            or AircraftDisplayState.TakeoffRoll
            or AircraftDisplayState.ClimbOut)
            && aircraft.GroundSpeedKt is >= PriorityMovementMinimumGroundSpeedKt
                and <= PriorityMovementMaximumGroundSpeedKt
            && Math.Abs(aircraft.GroundSpeedChangeKt ?? 0) >= PriorityMovementMinimumSpeedChangeKt;

    private double RecentVisitPenalty(string code) => _lastVisit.TryGetValue(code, out var last)
        ? Math.Max(0, 8 - (_visit - last)) : 0;

    internal static double TrafficScore(TourAirport airport, IReadOnlyList<RenderedAircraft> aircraft)
    {
        double score = 0;
        foreach (var plane in aircraft)
        {
            if (!double.IsFinite(plane.Lat) || !double.IsFinite(plane.Lon) || !plane.IsFresh(45)
                || !IsPresenceEligible(airport, plane)) continue;
            var distance = GeoMath.DistanceNm(airport.Latitude, airport.Longitude, plane.Lat, plane.Lon);
            if (distance > 18) continue;
            if (plane.IsGround)
            {
                // Parked and taxiing aircraft do not count as takeoffs/landings.
                if (distance < 2.5 && plane.GroundSpeedKt is >= 60) score += 8;
                continue;
            }
            var heightAboveAirportFt = plane.AltitudeFt - airport.ElevationMeters / 0.3048;
            if (heightAboveAirportFt is null or < -300 or > 5000 || plane.GroundSpeedKt is not (>= 55 and <= 280)) continue;
            var rate = plane.VRateFtMin ?? 0;
            var bearing = BearingDeg(plane.Lat, plane.Lon, airport.Latitude, airport.Longitude);
            var difference = plane.TrackDeg is { } track ? Math.Abs((track - bearing + 540) % 360 - 180) : 180;
            var arrival = rate < -150 && difference < 50;
            var departure = rate > 200 && difference > 120 && distance < 10;
            var shortFinal = distance < 4 && difference < 45 && heightAboveAirportFt < 1500 && rate <= 100;
            if (arrival || departure || shortFinal) score += 4 + (18 - distance) / 3;
        }
        return score;
    }

    private static double BearingDeg(double lat, double lon, double targetLat, double targetLon)
    {
        var a = lat * Math.PI / 180;
        var b = targetLat * Math.PI / 180;
        var d = (targetLon - lon) * Math.PI / 180;
        return (Math.Atan2(Math.Sin(d) * Math.Cos(b), Math.Cos(a) * Math.Sin(b) - Math.Sin(a) * Math.Cos(b) * Math.Cos(d)) * 180 / Math.PI + 360) % 360;
    }
}
