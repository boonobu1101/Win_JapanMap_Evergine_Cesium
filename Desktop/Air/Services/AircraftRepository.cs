using System.Runtime.CompilerServices;
using Win_AirMap.Models;
using JapanAircraftClassifier = Win_JapanMap.Aircraft.JapanAircraftClassifier;

namespace Win_AirMap.Services;

public sealed partial class AircraftRepository
{
    public bool GenerateLocalTrackPoints { get; set; } = true;
    public Func<string, string, string, DateTime, AircraftLabelMetadata?>? LabelMetadataLookup { get; set; }
    private const double E190LowAltitudeFt = 6000;
    private const double E190LandingStaleHideSeconds = 20;
    private const double E190LandingOutlierMaxKt = 350;
    private const double E190ExtremeOutlierMaxKt = 900;
    private const double E190OutlierMinDistanceNm = 0.15;
    private const double E190OutlierMaxAltitudeJumpFt = 1200;
    private const double E190OutlierMaxSpeedJumpKt = 120;
    private const double LandingAltitudeActivationMaxDistanceNm = 2.5;
    private const double LandingAltitudeTouchdownDistanceNm = 0.08;
    private const double LandingAltitudeMinimumSpeedKt = 70;
    private const double LandingAltitudeMaximumHeadingDifferenceDeg = 35;

    private readonly object _gate = new();
    private readonly Dictionary<string, AircraftState> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly TrajectoryPatternStore _trajectoryPatterns;
    private IReadOnlyList<AirportReference> _referenceAirports = [];
    private AirportSite[] _airportSites = [];
    private IReadOnlyList<RunwayLandingPath> _landingRunwayPaths = [];
    private IReadOnlyDictionary<string, string> _airportDisplayNames =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public AircraftRepository(TrajectoryPatternStore? trajectoryPatterns = null)
    {
        _trajectoryPatterns = trajectoryPatterns ?? new TrajectoryPatternStore();
    }

    public int StateCount
    {
        get
        {
            lock (_gate)
            {
                return _states.Count;
            }
        }
    }

    public void SetReferenceAirports(IEnumerable<AirportReference> airports)
    {
        ArgumentNullException.ThrowIfNull(airports);
        var normalized = airports
            .Where(airport => !string.IsNullOrWhiteSpace(airport.Code)
                && double.IsFinite(airport.Latitude)
                && double.IsFinite(airport.Longitude)
                && double.IsFinite(airport.ElevationMeters))
            .Select(airport => airport with
            {
                Code = airport.Code.Trim().ToUpperInvariant(),
                Name = airport.Name.Trim(),
                IataCode = airport.IataCode.Trim().ToUpperInvariant(),
                RunwayPoints = (airport.RunwayPoints ?? [])
                    .Where(point => double.IsFinite(point.Latitude) && double.IsFinite(point.Longitude))
                    .Distinct()
                    .ToArray(),
                LandingSlopeFtPerNm = double.IsFinite(airport.LandingSlopeFtPerNm)
                    ? Math.Clamp(airport.LandingSlopeFtPerNm, 200, 500)
                    : 353.5
            })
            .DistinctBy(airport => airport.Code, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var displayNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var airport in normalized)
        {
            if (string.IsNullOrWhiteSpace(airport.Name)) continue;
            var displayName = AirportLabelDisplayName(airport);
            displayNames.TryAdd(airport.Code, displayName);
            if (!string.IsNullOrWhiteSpace(airport.IataCode))
                displayNames.TryAdd(airport.IataCode, displayName);
        }
        var landingRunwayPaths = normalized
            .SelectMany(airport => airport.LandingRunways.SelectMany(runway => new[]
            {
                new RunwayLandingPath(runway.First, runway.Second, runway.WidthMeters, airport.LandingSlopeFtPerNm, airport.IataCode),
                new RunwayLandingPath(runway.Second, runway.First, runway.WidthMeters, airport.LandingSlopeFtPerNm, airport.IataCode)
            }))
            .ToArray();
        lock (_gate)
        {
            _referenceAirports = normalized;
            _airportSites = normalized.Select(a => new AirportSite(a, UnitPoint.At(a.Latitude, a.Longitude))).ToArray();
            _landingRunwayPaths = landingRunwayPaths;
            _airportDisplayNames = displayNames;
        }
    }

    public IReadOnlyList<RenderedAircraft> BuildRenderedSnapshot(AppSettings settings, DateTime now)
    {
        return BuildRenderedSnapshot(settings, now, AirportScheduleSnapshot.Empty, out _);
    }

    internal int PrepareScheduleCandidates(AirportScheduleSnapshot schedule, IReadOnlyList<string> aircraftKeys)
    {
        if (!schedule.HasEntries || aircraftKeys.Count == 0) return 0;

        AircraftState[] states;
        lock (_gate)
        {
            states = aircraftKeys.Select(key => _states.GetValueOrDefault(key)).OfType<AircraftState>().ToArray();
        }

        var index = schedule.Index;
        foreach (var state in states)
        {
            lock (state.SyncRoot) index.GetCandidates(state);
        }
        return states.Length;
    }

    public void MergeRange(IEnumerable<AircraftUpdate> updates, AppSettings settings)
        => MergeRange(updates, settings, DateTime.Now);

    public void MergeRange(IEnumerable<AircraftUpdate> updates, AppSettings settings, DateTime now)
    {
        foreach (var update in updates)
        {
            var key = (update.Key ?? "").Trim().ToUpperInvariant();
            if (key.Length == 0) continue;
            while (true)
            {
                AircraftState state;
                lock (_gate) state = GetOrCreateStateNoLock(key);
                lock (state.SyncRoot)
                {
                    // Pruning/Clear may have detached this state while we waited for it.
                    lock (_gate)
                        if (!_states.TryGetValue(key, out var current) || !ReferenceEquals(current, state)) continue;
                    MergeNoLock(update, state, settings, now);
                    break;
                }
            }
        }
        PruneNoLock(now, settings);
    }

    public void Clear()
    {
        lock (_gate)
        {
            _states.Clear();
        }
    }

    public IReadOnlyList<RenderedAircraft> BuildRenderedSnapshot(
        AppSettings settings,
        DateTime now,
        AirportScheduleSnapshot? schedule,
        out ScheduleFilterStats stats)
    {
        PruneNoLock(now, settings);
        var states = SnapshotStates();
        var rendered = new List<RenderedAircraft>(states.Length);
        var statsBuilder = new ScheduleFilterStatsBuilder();
        var scheduleActive = settings.EnableFlightAwareScheduleFilter && schedule is { HasEntries: true };

        foreach (var state in states)
        {
            lock (state.SyncRoot)
            {
                statsBuilder.AdsbAircraftCount++;
                var dataAge = (now - state.DataTime).TotalSeconds;
                var positionAge = (now - state.LastValidFixTime).TotalSeconds;
                bool stale = dataAge > settings.MaxAgeSeconds || positionAge > settings.MaxAgeSeconds;
                if (state.Lat is null || state.Lon is null || stale &&
                    (!settings.LandingPrediction.EnableBit || !settings.EnableInterpolation || state.IsAirportVehicle ||
                        state.GroundSpeedKt is not (>= 30 and <= 230) || state.AltitudeFt > 6000))
                {
                    continue;
                }

                var interpolationFocus = FindInterpolationFocus(settings, state.Lat.Value, state.Lon.Value);
                if (stale && Math.Max(dataAge, positionAge) > settings.LandingPrediction.MaxSeconds +
                    settings.LandingPrediction.FadeSeconds + ResolveDisplayDelaySeconds(settings, interpolationFocus)) continue;
                if (BuildDisplaySample(state, settings, now, interpolationFocus, out var delayedTrailDisplay) is not { } display
                    || stale && !display.LandingForecast)
                {
                    continue;
                }

                var nearestAirport = FindNearestAirport(display);
                var effectiveIsGround = state.IsAirportVehicle || IsGroundDisplay(display, settings, nearestAirport);
                if (!settings.ShowGround && effectiveIsGround)
                {
                    continue;
                }

                var icao = string.IsNullOrWhiteSpace(state.ICAO) ? state.Key : state.ICAO;
                var flight = state.Flight.Trim();
                var companyText = state.FilterInputs is { } input && input.Flight == flight && input.Icao == icao
                    ? input.Company : BuildCompanyText(flight, icao);
                var preFilter = AircraftVisibilityPreFilter.EvaluateSnapshot(state, flight, companyText, icao, settings);
                if (preFilter == AircraftVisibilityPreFilterResult.Hide)
                {
                    statsBuilder.FilteredOutCount++;
                    continue;
                }

                if (preFilter != AircraftVisibilityPreFilterResult.ForceShow
                    && settings.HideGroundTest && !state.IsAirportVehicle
                    && effectiveIsGround
                    && IsGroundTestLikeFlight(flight, companyText))
                {
                    continue;
                }

                var distanceNm = GeoMath.DistanceNm(settings.CenterLat, settings.CenterLon, display.Lat, display.Lon);
                if (ShouldHideStaleE190(state, display, effectiveIsGround, settings, now, distanceNm))
                {
                    continue;
                }

                var sourceText = GetActiveSourceText(state, now, settings.MaxAgeSeconds);
                var position = GeoMath.ToLocalMeters(
                    display.Lat,
                    display.Lon,
                    display.AltitudeFt,
                    effectiveIsGround,
                    settings.CenterLat,
                    settings.CenterLon,
                    settings.AltitudeScale);

                var trackDeg = display.TrackDeg ?? EstimateTrackDeg(state.Samples);
                var patternKind = state.IsAirportVehicle ? null : ClassifyTrajectoryKind(state, display, now);
                var classification = ClassifyDisplayState(
                    state,
                    display,
                    effectiveIsGround,
                    distanceNm,
                    nearestAirport,
                    patternKind,
                    preFilter == AircraftVisibilityPreFilterResult.ForceShow
                        ? null
                        : scheduleActive ? schedule : null,
                    settings,
                    now,
                    preFilter == AircraftVisibilityPreFilterResult.ForceShow);
                ApplyStats(statsBuilder, classification);
                if (classification.DisplayState == AircraftDisplayState.FilteredOut)
                {
                    continue;
                }

                var displayFlight = string.IsNullOrWhiteSpace(classification.Match.Entry?.FlightNumber)
                    ? flight
                    : classification.Match.Entry.FlightNumber.Trim().ToUpperInvariant();
                if (displayFlight != flight) companyText = BuildCompanyText(displayFlight, icao);
                var airline = state.Airline;
                if (airline.Flight != displayFlight || airline.Company != companyText || airline.Ground != effectiveIsGround)
                    state.Airline = (displayFlight, companyText, effectiveIsGround,
                        AirlineClassifier.Classify(displayFlight, companyText, effectiveIsGround));
                var airlineType = state.Airline.Type;
                var visualProfile = AircraftMeshFactory.GetProfile(airlineType, effectiveIsGround);
                var trailDisplay = settings.RuntimeAirportTourTrailsEnableBit ? delayedTrailDisplay ?? display : display;
                var buildTrails = UpdateDisplayTrail(state, trailDisplay, effectiveIsGround, interpolationFocus, settings, now);
                var trailPoints = buildTrails && GenerateLocalTrackPoints
                    ? BuildTrailPoints(state, settings, now)
                    : [];
                var geoTrailPoints = buildTrails
                    ? BuildGeoTrailPoints(state)
                    : [];
                var patternGeoTrailPoints = buildTrails && patternKind is { } kind
                    ? _trajectoryPatterns.FindBestTrack(kind, display.Lat, display.Lon, display.AltitudeFt, display.IsGround)
                    : [];

                var originCode = string.IsNullOrWhiteSpace(classification.Match.Entry?.Origin)
                    ? state.OriginAirportCode : classification.Match.Entry.Origin;
                var destinationCode = string.IsNullOrWhiteSpace(classification.Match.Entry?.Destination)
                    ? state.DestinationAirportCode : classification.Match.Entry.Destination;
                var metadata = !state.IsAirportVehicle && (string.IsNullOrWhiteSpace(originCode)
                    || string.IsNullOrWhiteSpace(destinationCode) || string.IsNullOrWhiteSpace(state.TypeCode))
                    ? LabelMetadataLookup?.Invoke(displayFlight, originCode, destinationCode, now) : null;
                originCode = string.IsNullOrWhiteSpace(originCode) ? metadata?.Origin ?? "" : originCode;
                destinationCode = string.IsNullOrWhiteSpace(destinationCode) ? metadata?.Destination ?? "" : destinationCode;
                var typeCode = state.TypeCode;
                var typeIsScheduled = false;
                if (string.IsNullOrWhiteSpace(typeCode))
                {
                    typeCode = classification.Match.Entry?.AircraftType ?? "";
                    if (string.IsNullOrWhiteSpace(typeCode)) typeCode = metadata?.AircraftType ?? "";
                    typeIsScheduled = !string.IsNullOrWhiteSpace(typeCode);
                }
                var routeText = BuildRouteText(originCode,
                    string.IsNullOrWhiteSpace(state.DivertedToAirportCode) ? destinationCode : state.DivertedToAirportCode);
                var groundSpeedChangeKt = CalculateGroundSpeedChangeKt(state, display);
                var labelTitle = string.IsNullOrWhiteSpace(displayFlight) ? icao : displayFlight;
                var detailsText = BuildDetailsText(displayFlight, typeCode, typeIsScheduled, classification,
                    routeText, effectiveIsGround, display);

                rendered.Add(new RenderedAircraft
                {
                    Key = state.Key,
                    IsLandingForecast = display.LandingForecast,
                    IsPositionEstimated = display.Estimated,
                    PositionOpacity = display.Opacity,
                    AvoidNewTracking = display.Estimated && (state.Forecast?.Landing == true || settings.FlightPrediction.AvoidStaleTargets),
                    ICAO = icao,
                    Flight = displayFlight,
                    OriginAirportCode = originCode,
                    DestinationAirportCode = destinationCode,
                    ReceivedFlight = state.Flight,
                    ReceivedDestination = state.DestinationAirportCode,
                    ReceivedOrigin = state.OriginAirportCode,
                    DivertedToAirportCode = state.DivertedToAirportCode,
                    Reg = state.Reg,
                    TypeCode = typeCode,
                    LabelMetadataSource = metadata?.Source ?? "",
                    Category = state.Category,
                    SurfaceKind = state.SurfaceKind,
                    IsMilitary = state.IsMilitary,
                    CompanyText = companyText,
                    AirlineType = airlineType,
                    VisualProfile = visualProfile,
                    AircraftModelKey = AircraftMeshFactory.GetModelKey(airlineType, effectiveIsGround),
                    IsForceShown = preFilter == AircraftVisibilityPreFilterResult.ForceShow,
                    DisplayState = classification.DisplayState,
                    DisplayStateText = classification.LabelLine,
                    DisplayColor = classification.Color,
                    DisplayOpacity = classification.Opacity,
                    IsScheduleMatched = classification.Match.IsMatched,
                    ScheduleFlightNumber = classification.Match.Entry?.FlightNumber ?? "",
                    ScheduleRouteText = routeText,
                    ScheduleTimeText = classification.TimeText,
                    Lat = display.Lat,
                    Lon = display.Lon,
                    Position = position,
                    AltitudeFt = display.AltitudeFt,
                    RunwaySurfaceAltitudeFt = display.RunwaySurfaceAltitudeFt,
                    GroundSpeedKt = display.GroundSpeedKt,
                    GroundSpeedChangeKt = groundSpeedChangeKt,
                    TrackDeg = trackDeg,
                    VRateFtMin = display.VRateFtMin,
                    IsGround = effectiveIsGround,
                    SourceText = sourceText,
                    AgeSeconds = Math.Max(0, dataAge),
                    PositionAgeSeconds = Math.Max(0, positionAge),
                    DistanceNm = Math.Round(distanceNm, 1),
                    TrackPoints = trailPoints,
                    GeoTrackPoints = geoTrailPoints,
                    PatternGeoTrackPoints = patternGeoTrailPoints,
                    PatternKind = patternKind?.ToString() ?? "",
                    LabelTitle = labelTitle,
                    DetailsText = detailsText
                });
            }
        }

        stats = statsBuilder.ToStats();
        // ICAO is the case-insensitive repository key and uniquely breaks ties.
        // Sort this frame's own list rather than allocating a sorted copy and key arrays.
        rendered.Sort(static (a, b) =>
        {
            int result = b.IsGround.CompareTo(a.IsGround);
            if (result != 0) return result;
            result = (a.DistanceNm ?? double.MaxValue).CompareTo(b.DistanceNm ?? double.MaxValue);
            if (result != 0) return result;
            result = a.AgeSeconds.CompareTo(b.AgeSeconds);
            return result != 0 ? result : StringComparer.OrdinalIgnoreCase.Compare(a.ICAO, b.ICAO);
        });
        return rendered;
    }

    public void ClearTrailHistory()
    {
        foreach (var state in SnapshotStates())
        {
            lock (state.SyncRoot)
            {
                state.DisplayTrackHistory.Clear();
                state.CachedGeoTrail = null;
                state.DisplayTrailResetTime = DateTime.Now;
            }
        }
    }

    private void MergeNoLock(AircraftUpdate update, AircraftState state, AppSettings settings, DateTime now)
    {
        var key = state.Key;
        var sourceName = string.IsNullOrWhiteSpace(update.Source) ? "?" : update.Source.Trim().ToUpperInvariant();
        var dataTime = update.DataTime == default ? now : update.DataTime;
        var positionTime = update.PositionTime == default ? dataTime : update.PositionTime;

        state.UpdateCount++;
        state.LastSeen = now;
        if (dataTime >= state.DataTime)
        {
            state.DataTime = dataTime;
        }

        int sourceCount = state.Sources.Count;
        state.Sources[sourceName] = dataTime;
        if (state.Sources.Count != sourceCount) state.AllSourcesText = null;

        var flight = (update.Flight ?? "").Trim();
        if (flight.Length > 0 && dataTime >= state.FlightTime)
        {
            if (!string.Equals(flight, state.Flight, StringComparison.OrdinalIgnoreCase))
            {
                state.OriginAirportCode = state.DestinationAirportCode = state.DivertedToAirportCode = "";
                state.RouteTime = DateTime.MinValue;
            }
            state.Flight = flight;
            state.FlightTime = dataTime;
        }

        if (dataTime >= state.RouteTime && dataTime >= state.FlightTime
            && (!string.IsNullOrWhiteSpace(update.OriginAirportCode) || !string.IsNullOrWhiteSpace(update.DestinationAirportCode)
                || update.DivertedToAirportCode is not null))
        {
            if (!string.IsNullOrWhiteSpace(update.OriginAirportCode)) state.OriginAirportCode = update.OriginAirportCode.Trim().ToUpperInvariant();
            if (!string.IsNullOrWhiteSpace(update.DestinationAirportCode)) state.DestinationAirportCode = update.DestinationAirportCode.Trim().ToUpperInvariant();
            if (update.DivertedToAirportCode is not null) state.DivertedToAirportCode = update.DivertedToAirportCode.Trim().ToUpperInvariant();
            state.RouteTime = dataTime;
        }

        if (!string.IsNullOrWhiteSpace(update.Reg)) state.Reg = update.Reg.Trim();
        if (!string.IsNullOrWhiteSpace(update.TypeCode)) state.TypeCode = update.TypeCode.Trim();
        if (!string.IsNullOrWhiteSpace(update.Category)) state.Category = update.Category.Trim();
        if (update.IsMilitary is not null) state.IsMilitary = update.IsMilitary;
        if (!string.IsNullOrWhiteSpace(update.Squawk)) state.Squawk = update.Squawk.Trim();
        if (settings.E190AircraftBlockEnableBit && IsE190(state.TypeCode))
        {
            lock (_gate)
                if (_states.TryGetValue(key, out var current) && ReferenceEquals(current, state))
                    _states.Remove(key);
            return;
        }

        var hasFix = update.Lat is >= -90 and <= 90 && update.Lon is >= -180 and <= 180;
        var paths = _landingRunwayPaths;
        state.SurfaceKind = JapanAircraftClassifier.SurfaceKind(state.Category, state.TypeCode,
            state.Flight, state.Reg, key, update.IsGround ?? state.IsGround);
        var useRunwayCorrection = !state.IsAirportVehicle && hasFix && settings.RunwayLandingCorrectionEnableBit && sourceName == "FR24"
            && update.Lat is { } runwayLat && update.Lon is { } runwayLon
            && (state.RunwayLanding is not null || paths.Any(path => path.IsNear(runwayLat, runwayLon)));
        if (useRunwayCorrection && positionTime < state.PositionTime) return;
        RunwayLandingEstimate? runwayEstimate = null;
        LandingAltitudeCorrection? landingCorrection = null;
        if (useRunwayCorrection)
        {
            runwayEstimate = RunwayLandingCorrection.Apply(update, state, positionTime, paths)
                ?? RunwayLandingCorrection.EstimateDeparture(update, state, positionTime, paths);
            ResetLandingAltitudeInterpolation(state);
            state.LandingAltitudeTouchdownSuppressed = false;
        }
        else if (hasFix)
        {
            state.RunwayLanding = null;
            if (!state.IsAirportVehicle) landingCorrection = ApplyLandingAltitudeInterpolationNoLock(update, state, settings, positionTime);
        }
        var effectiveAltitudeFt = runwayEstimate?.AltitudeFt ?? landingCorrection?.AltitudeFt ?? update.AltitudeFt;
        var effectiveIsGround = state.IsAirportVehicle ? true : runwayEstimate?.IsGround ?? landingCorrection?.IsGround ?? update.IsGround;

        // The radius belongs to providers requiring a radial query, not to
        // the FR24 feed or to accepted coordinates from any provider.
        var lat = update.Lat.GetValueOrDefault();
        var lon = update.Lon.GetValueOrDefault();
        var distance = hasFix ? GeoMath.DistanceNm(settings.CenterLat, settings.CenterLon, lat, lon) : 0;
        if (hasFix && IsE190Type(state.TypeCode))
        {
            var candidate = new AircraftSample(positionTime, dataTime, lat, lon,
                effectiveAltitudeFt ?? state.AltitudeFt, update.GroundSpeedKt ?? state.GroundSpeedKt,
                update.TrackDeg ?? state.TrackDeg, update.VRateFtMin ?? state.VRateFtMin,
                effectiveIsGround ?? state.IsGround, sourceName);
            if (ShouldIgnoreE190UnstableSample(state, candidate, settings, distance)) return;
        }

        if (effectiveIsGround is { } isGround && dataTime >= state.GroundTime)
        {
            state.IsGround = isGround;
            state.GroundTime = dataTime;
        }

        if (effectiveAltitudeFt is { } altitudeFt && dataTime >= state.AltTime)
        {
            state.AltitudeFt = Math.Round(altitudeFt);
            state.AltTime = dataTime;
            if (state.AltitudeFt > 100 && effectiveIsGround is not true && dataTime >= state.GroundTime)
            {
                state.IsGround = false;
                state.GroundTime = dataTime;
            }
        }

        if (update.GroundSpeedKt is { } speedKt && dataTime >= state.SpeedTime)
        {
            state.GroundSpeedKt = Math.Round(speedKt, 1);
            state.SpeedTime = dataTime;
        }

        if (update.TrackDeg is { } trackDeg
            && (state.SpeedTime == DateTime.MinValue || dataTime >= state.SpeedTime.AddSeconds(-2)))
        {
            state.TrackDeg = Math.Round(GeoMath.NormalizeDegrees(trackDeg), 1);
        }

        if (update.VRateFtMin is { } verticalRate
            && (state.SpeedTime == DateTime.MinValue || dataTime >= state.SpeedTime.AddSeconds(-2)))
        {
            state.VRateFtMin = Math.Round(verticalRate);
        }

        if (!hasFix) return;

        if (positionTime >= state.PositionTime)
        {
            var roundedLat = Math.Round(lat, 6);
            var roundedLon = Math.Round(lon, 6);
            // Parked and hovering aircraft can legitimately stay still. A moving
            // aircraft must receive a changed fix, even if the packet time advances.
            if (state.IsGround || state.GroundSpeedKt is null or < 100
                || state.Lat != roundedLat || state.Lon != roundedLon)
            {
                if (state.LastValidFixTime != default &&
                    (positionTime - state.LastValidFixTime).TotalSeconds > settings.MaxAgeSeconds
                    && !(settings.LandingPrediction.EnableBit && state.Forecast is { Landing: true } active
                        && (positionTime - active.Anchor).TotalSeconds <= active.Delay +
                            settings.LandingPrediction.MaxSeconds + settings.LandingPrediction.FadeSeconds))
                {
                    // Do not interpolate across a lost track or connect its old trail.
                    state.Forecast = null;
                    state.Samples.Clear();
                    state.GroundSampleCount = 0;
                    ClearDisplayTrail(state);
                    ResetEnhancedInterpolation(state);
                    ResetFocusedInterpolation(state);
                }
                state.LastValidFixTime = positionTime;
            }
            state.Lat = roundedLat;
            state.Lon = roundedLon;
            state.DistanceNm = Math.Round(distance, 1);
            state.PositionTime = positionTime;
            state.RunwaySurfaceAltitudeFt = runwayEstimate?.SurfaceAltitudeFt;
        }

        // The relay is polled faster than its feed. Keep the packet metadata
        // above, but skip allocating an identical point for the history.
        if (state.Samples.Count > 0)
        {
            var last = state.Samples[^1];
            if (last.PositionTime == positionTime && last.Lat == lat && last.Lon == lon) return;
        }
        var sample = new AircraftSample(
            positionTime,
            dataTime,
            lat,
            lon,
            effectiveAltitudeFt ?? state.AltitudeFt,
            update.GroundSpeedKt ?? state.GroundSpeedKt,
            update.TrackDeg ?? state.TrackDeg,
            update.VRateFtMin ?? state.VRateFtMin,
            effectiveIsGround ?? state.IsGround,
            sourceName)
        {
            RunwaySurfaceAltitudeFt = runwayEstimate?.SurfaceAltitudeFt,
            ReportedLandingAltitudeFt = runwayEstimate is not null ? update.AltitudeFt : null,
            ReportedLandingIsGround = runwayEstimate is not null ? update.IsGround : null
        };

        AddSampleNoLock(state, sample, settings, now);
    }

    private AircraftState GetOrCreateStateNoLock(string key)
    {
        if (_states.TryGetValue(key, out var state))
        {
            return state;
        }

        state = new AircraftState
        {
            Key = key,
            ICAO = key
        };
        _states[key] = state;
        return state;
    }

    private void AddSampleNoLock(AircraftState state, AircraftSample sample, AppSettings settings, DateTime now)
    {
        var latest = state.Samples.Count == 0 ? null : state.Samples[^1];
        if (latest is not null)
        {
            var dt = Math.Abs((sample.PositionTime - latest.PositionTime).TotalSeconds);
            var distNm = GeoMath.DistanceNm(latest.Lat, latest.Lon, sample.Lat, sample.Lon);
            var impliedKt = dt <= 0.1 ? 0 : distNm * 3600.0 / dt;
            var groundTransition = sample.IsGround != latest.IsGround;
            var limitKt = 1500.0;

            if (!groundTransition && dt > 0.5 && impliedKt > limitKt)
            {
                state.Forecast = null;
                state.Samples.Clear();
                state.GroundSampleCount = 0;
                state.DisplayTrackHistory.Clear();
                state.CachedGeoTrail = null;
            }

            if (dt < 0.1 && distNm < 0.001)
            {
                return;
            }
        }

        // Preserve the old sort for out-of-order and equal timestamps (including tie order).
        var appendInOrder = state.Samples.Count == 0 || sample.PositionTime > state.Samples[^1].PositionTime;
        state.Samples.Add(sample);
        if (sample.IsGround) state.GroundSampleCount++;
        if (!appendInOrder)
            state.Samples.Sort(static (a, b) => a.PositionTime.CompareTo(b.PositionTime));

        TrimSamples(state, SampleCutoff(now, settings));
        TryCaptureTrajectoryPatternNoLock(state, now);
    }

    private LandingAltitudeCorrection? ApplyLandingAltitudeInterpolationNoLock(
        AircraftUpdate update,
        AircraftState state,
        AppSettings settings,
        DateTime positionTime)
    {
        if (!settings.LandingAltitudeInterpolationEnableBit)
        {
            ResetLandingAltitudeInterpolation(state);
            state.LandingAltitudeTouchdownSuppressed = false;
            return null;
        }

        if (update.Lat is not { } latitude || update.Lon is not { } longitude)
        {
            return null;
        }

        var speedKt = update.GroundSpeedKt ?? state.GroundSpeedKt;
        var trackDeg = update.TrackDeg ?? state.TrackDeg;
        if (state.LandingAltitudeTouchdownSuppressed)
        {
            var secondsAfterTouchdown = (positionTime - state.LandingAltitudeTouchdownTime).TotalSeconds;
            var runwayDistanceNm = GeoMath.DistanceNm(
                latitude, longitude,
                state.LandingAltitudeRunwayLatitude, state.LandingAltitudeRunwayLongitude);
            if (secondsAfterTouchdown is >= 0 and <= 180 && runwayDistanceNm <= 3)
            {
                // Keep accepting position/speed updates, but ignore a source
                // altitude or airborne flag that makes a landed aircraft float.
                return new LandingAltitudeCorrection(state.LandingAltitudeAirportElevationFt, true);
            }
            state.LandingAltitudeTouchdownSuppressed = false;
        }

        if (update.AltitudeFt is not { } sourceAltitudeFt) return null;

        var runwaySurface = update.IsGround is true
            ? FindRunwaySurface(latitude, longitude)
            : null;
        if (runwaySurface is not null)
        {
            var elevationFt = runwaySurface.Airport.ElevationMeters * 3.280839895;
            var recentAirborneApproach = state.Samples.LastOrDefault(sample =>
                sample.PositionTime < positionTime
                && (positionTime - sample.PositionTime).TotalSeconds <= 90
                && !sample.IsGround
                && sample.AltitudeFt is { } altitudeFt
                && altitudeFt >= elevationFt + 50);
            if (recentAirborneApproach is not null)
            {
                ResetLandingAltitudeInterpolation(state);
                state.LandingAltitudeAirportCode = runwaySurface.Airport.Code;
                state.LandingAltitudeRunwayLatitude = runwaySurface.NearestRunwayPoint.Latitude;
                state.LandingAltitudeRunwayLongitude = runwaySurface.NearestRunwayPoint.Longitude;
                state.LandingAltitudeAirportElevationFt = elevationFt;
                state.LandingAltitudeTouchdownSuppressed = true;
                state.LandingAltitudeTouchdownTime = positionTime;
                return new LandingAltitudeCorrection(elevationFt, true);
            }
        }

        // A credible altitude means the source has recovered or this is not the
        // early-ground transition that this opt-in path is intended to repair.
        if (sourceAltitudeFt > 25)
        {
            ResetLandingAltitudeInterpolation(state);
            state.LandingAltitudeTouchdownSuppressed = false;
            return null;
        }

        LandingRunwayApproach? approach;

        if (state.LandingAltitudeInterpolationActive)
        {
            var airport = _referenceAirports.FirstOrDefault(candidate =>
                string.Equals(candidate.Code, state.LandingAltitudeAirportCode, StringComparison.OrdinalIgnoreCase));
            if (airport is null)
            {
                ResetLandingAltitudeInterpolation(state);
                return null;
            }

            var distanceNm = GeoMath.DistanceNm(
                latitude, longitude,
                state.LandingAltitudeRunwayLatitude, state.LandingAltitudeRunwayLongitude);
            approach = new LandingRunwayApproach(
                airport,
                new AirportRunwayPoint(
                    state.LandingAltitudeRunwayLatitude,
                    state.LandingAltitudeRunwayLongitude),
                distanceNm);
        }
        else
        {
            if (speedKt is not >= LandingAltitudeMinimumSpeedKt || trackDeg is null) return null;
            approach = FindLandingRunwayApproach(latitude, longitude, trackDeg.Value);
            if (approach is null || approach.DistanceNm > LandingAltitudeActivationMaxDistanceNm) return null;

            var elevationFt = approach.Airport.ElevationMeters * 3.280839895;
            var previous = state.Samples.LastOrDefault(sample =>
                sample.PositionTime < positionTime
                && (positionTime - sample.PositionTime).TotalSeconds <= 45
                && !sample.IsGround
                && sample.GroundSpeedKt is >= 60
                && sample.AltitudeFt is { } altitudeFt
                && altitudeFt >= elevationFt + 50);
            if (previous?.AltitudeFt is not { } anchorAltitudeFt) return null;

            var anchorDistanceNm = GeoMath.DistanceNm(
                previous.Lat, previous.Lon,
                approach.RunwayPoint.Latitude, approach.RunwayPoint.Longitude);
            if (anchorDistanceNm > 3.5 || anchorDistanceNm + 0.05 < approach.DistanceNm) return null;

            state.LandingAltitudeInterpolationActive = true;
            state.LandingAltitudeAirportCode = approach.Airport.Code;
            state.LandingAltitudeRunwayLatitude = approach.RunwayPoint.Latitude;
            state.LandingAltitudeRunwayLongitude = approach.RunwayPoint.Longitude;
            state.LandingAltitudeAirportElevationFt = elevationFt;
            state.LandingAltitudeSlopeFtPerNm = approach.Airport.LandingSlopeFtPerNm;
            state.LandingAltitudeAnchorDistanceNm = Math.Max(anchorDistanceNm, approach.DistanceNm + 0.02);
            state.LandingAltitudeAnchorFt = anchorAltitudeFt;
            state.LandingAltitudeLastDistanceNm = state.LandingAltitudeAnchorDistanceNm;
            state.LandingAltitudeLastCorrectedFt = anchorAltitudeFt;
            state.LandingAltitudeLastUpdate = previous.PositionTime;
        }

        if (!state.LandingAltitudeInterpolationActive) return null;
        if ((positionTime - state.LandingAltitudeLastUpdate).TotalSeconds is < 0 or > 45)
        {
            ResetLandingAltitudeInterpolation(state);
            return null;
        }

        var currentDistanceNm = approach.DistanceNm;
        var crossedRunwayEnd = state.LandingAltitudeLastDistanceNm <= 0.2
            && currentDistanceNm > state.LandingAltitudeLastDistanceNm + 0.01;
        if (currentDistanceNm <= LandingAltitudeTouchdownDistanceNm
            || crossedRunwayEnd
            || speedKt is < 55)
        {
            var runwayAltitudeFt = state.LandingAltitudeAirportElevationFt;
            ResetLandingAltitudeInterpolation(state);
            state.LandingAltitudeTouchdownSuppressed = true;
            state.LandingAltitudeTouchdownTime = positionTime;
            return new LandingAltitudeCorrection(runwayAltitudeFt, true);
        }

        if (currentDistanceNm > state.LandingAltitudeAnchorDistanceNm + 0.25
            || currentDistanceNm > state.LandingAltitudeLastDistanceNm + 0.25
            || trackDeg is null
            || AngleDifferenceDeg(trackDeg.Value, BearingDeg(
                latitude, longitude,
                approach.RunwayPoint.Latitude, approach.RunwayPoint.Longitude))
                > LandingAltitudeMaximumHeadingDifferenceDeg + 10)
        {
            ResetLandingAltitudeInterpolation(state);
            return null;
        }

        var anchorProfileFt = IdealLandingRelativeAltitudeFt(state.LandingAltitudeAnchorDistanceNm);
        var currentProfileFt = IdealLandingRelativeAltitudeFt(currentDistanceNm);
        var ratio = anchorProfileFt <= 0 ? 0 : Math.Clamp(currentProfileFt / anchorProfileFt, 0, 1);
        var anchorRelativeFt = Math.Max(0,
            state.LandingAltitudeAnchorFt - state.LandingAltitudeAirportElevationFt);
        var anchoredAltitudeFt = state.LandingAltitudeAirportElevationFt + anchorRelativeFt * ratio;
        var profileCeilingFt = state.LandingAltitudeAirportElevationFt
            + state.LandingAltitudeSlopeFtPerNm * currentDistanceNm;
        var correctedAltitudeFt = Math.Max(
            state.LandingAltitudeAirportElevationFt,
            Math.Min(state.LandingAltitudeLastCorrectedFt,
                Math.Min(anchoredAltitudeFt, profileCeilingFt)));

        state.LandingAltitudeLastDistanceNm = currentDistanceNm;
        state.LandingAltitudeLastCorrectedFt = correctedAltitudeFt;
        state.LandingAltitudeLastUpdate = positionTime;
        return new LandingAltitudeCorrection(correctedAltitudeFt, false);
    }

    private LandingRunwayApproach? FindLandingRunwayApproach(
        double latitude,
        double longitude,
        double trackDeg)
    {
        LandingRunwayApproach? nearest = null;
        foreach (var airport in _referenceAirports)
        {
            foreach (var runwayPoint in airport.RunwayPoints ?? [])
            {
                if (Math.Abs(latitude - runwayPoint.Latitude) * 60 > LandingAltitudeActivationMaxDistanceNm) continue;
                var distanceNm = GeoMath.DistanceNm(
                    latitude, longitude, runwayPoint.Latitude, runwayPoint.Longitude);
                if (distanceNm > LandingAltitudeActivationMaxDistanceNm
                    || nearest is not null && distanceNm >= nearest.DistanceNm) continue;
                var bearingDeg = BearingDeg(
                    latitude, longitude, runwayPoint.Latitude, runwayPoint.Longitude);
                if (AngleDifferenceDeg(trackDeg, bearingDeg) > LandingAltitudeMaximumHeadingDifferenceDeg) continue;
                nearest = new LandingRunwayApproach(airport, runwayPoint, distanceNm);
            }
        }
        return nearest;
    }

    private RunwaySurface? FindRunwaySurface(double latitude, double longitude)
    {
        const double maximumRunwaySurfaceDistanceNm = 0.12;
        RunwaySurface? nearest = null;
        foreach (var airport in _referenceAirports)
        {
            var points = airport.RunwayPoints ?? [];
            for (var index = 0; index + 1 < points.Count; index += 2)
            {
                var first = points[index];
                var second = points[index + 1];
                if (latitude < Math.Min(first.Latitude, second.Latitude) - maximumRunwaySurfaceDistanceNm / 60
                    || latitude > Math.Max(first.Latitude, second.Latitude) + maximumRunwaySurfaceDistanceNm / 60) continue;
                var distanceNm = PointToSegmentDistanceNm(
                    latitude, longitude,
                    first.Latitude, first.Longitude,
                    second.Latitude, second.Longitude);
                if (distanceNm > maximumRunwaySurfaceDistanceNm
                    || nearest is not null && distanceNm >= nearest.DistanceNm) continue;
                var firstDistanceNm = GeoMath.DistanceNm(
                    latitude, longitude, first.Latitude, first.Longitude);
                var secondDistanceNm = GeoMath.DistanceNm(
                    latitude, longitude, second.Latitude, second.Longitude);
                nearest = new RunwaySurface(
                    airport,
                    firstDistanceNm <= secondDistanceNm ? first : second,
                    distanceNm);
            }
        }
        return nearest;
    }

    private static double PointToSegmentDistanceNm(
        double latitude,
        double longitude,
        double firstLatitude,
        double firstLongitude,
        double secondLatitude,
        double secondLongitude)
    {
        var referenceLatitudeRadians = (firstLatitude + secondLatitude + latitude) / 3 * Math.PI / 180;
        var longitudeScale = 60 * Math.Cos(referenceLatitudeRadians);
        const double latitudeScale = 60;
        var pointX = (longitude - firstLongitude) * longitudeScale;
        var pointY = (latitude - firstLatitude) * latitudeScale;
        var segmentX = (secondLongitude - firstLongitude) * longitudeScale;
        var segmentY = (secondLatitude - firstLatitude) * latitudeScale;
        var segmentLengthSquared = segmentX * segmentX + segmentY * segmentY;
        if (segmentLengthSquared <= double.Epsilon) return Math.Sqrt(pointX * pointX + pointY * pointY);
        var amount = Math.Clamp((pointX * segmentX + pointY * segmentY) / segmentLengthSquared, 0, 1);
        var deltaX = pointX - segmentX * amount;
        var deltaY = pointY - segmentY * amount;
        return Math.Sqrt(deltaX * deltaX + deltaY * deltaY);
    }

    // Median relative altitudes from 110,783 normal approach samples in the
    // integrated JapanMap recordings and the original AirMap recordings.
    private static double IdealLandingRelativeAltitudeFt(double distanceNm)
    {
        ReadOnlySpan<double> distances = [0, 0.375, 0.75, 1.5, 2.5, 4, 6.5, 8];
        ReadOnlySpan<double> altitudes = [0, 150, 274, 543, 935, 1418, 2168, 2800];
        var distance = Math.Clamp(distanceNm, 0, distances[^1]);
        for (var index = 1; index < distances.Length; index++)
        {
            if (distance > distances[index]) continue;
            var amount = (distance - distances[index - 1])
                / (distances[index] - distances[index - 1]);
            return GeoMath.Lerp(altitudes[index - 1], altitudes[index], amount);
        }
        return altitudes[^1];
    }

    private static double BearingDeg(double lat1, double lon1, double lat2, double lon2)
    {
        var latitude1 = lat1 * Math.PI / 180;
        var latitude2 = lat2 * Math.PI / 180;
        var longitudeDelta = (lon2 - lon1) * Math.PI / 180;
        var y = Math.Sin(longitudeDelta) * Math.Cos(latitude2);
        var x = Math.Cos(latitude1) * Math.Sin(latitude2)
            - Math.Sin(latitude1) * Math.Cos(latitude2) * Math.Cos(longitudeDelta);
        return GeoMath.NormalizeDegrees(Math.Atan2(y, x) * 180 / Math.PI);
    }

    private static double AngleDifferenceDeg(double first, double second)
        => Math.Abs((first - second + 540) % 360 - 180);

    private static void ResetLandingAltitudeInterpolation(AircraftState state)
    {
        state.LandingAltitudeInterpolationActive = false;
        state.LandingAltitudeAirportCode = "";
        state.LandingAltitudeLastUpdate = DateTime.MinValue;
    }

    private DisplaySample? BuildDisplaySample(
        AircraftState state,
        AppSettings settings,
        DateTime now,
        AircraftInterpolationFocus? interpolationFocus,
        out DisplaySample? delayedTrailDisplay)
    {
        delayedTrailDisplay = null;
        if (!settings.EnableInterpolation || state.Samples.Count == 0)
        {
            state.Forecast = null;
            ResetEnhancedInterpolation(state);
            ResetFocusedInterpolation(state);
            if (state.Lat is null || state.Lon is null)
            {
                return null;
            }

            return NormalizeDisplaySample(new DisplaySample(
                state.PositionTime,
                state.Lat.Value,
                state.Lon.Value,
                state.AltitudeFt,
                state.GroundSpeedKt,
                state.TrackDeg,
                state.VRateFtMin,
                state.IsGround,
                state.RunwaySurfaceAltitudeFt));
        }

        var displayDelaySeconds = ResolveDisplayDelaySeconds(settings, interpolationFocus);
        var displayTime = now.AddSeconds(-displayDelaySeconds);
        var allowExtrapolation = displayDelaySeconds <= 0.001;
        var options = settings.FlightPrediction;
        bool predict = options.EnableBit && !state.IsAirportVehicle;
        bool landing = settings.LandingPrediction.EnableBit && !state.IsAirportVehicle;
        if (state.Forecast?.Landing == true ? !landing : !predict) state.Forecast = null;
        if (BuildBaseDisplaySample(state, displayTime, !predict && allowExtrapolation, predict ? options : null) is not { } baseDisplay)
        {
            ResetFocusedInterpolation(state);
            return null;
        }

        DisplaySample result;
        if (!settings.EnableEnhancedInterpolation || predict && baseDisplay.SampleTime < displayTime && !baseDisplay.IsGround)
        {
            ResetEnhancedInterpolation(state);
            result = NormalizeDisplaySample(baseDisplay);
        }
        else
        {
            result = NormalizeDisplaySample(ApplyEnhancedInterpolation(state, baseDisplay, displayTime));
        }

        if (predict || landing)
        {
            result = ApplyFlightPrediction(state, result, options, landing ? settings.LandingPrediction : null,
                displayTime, displayDelaySeconds);
            if (result.Opacity <= 0) return null;
        }

        if (interpolationFocus is null)
        {
            ResetFocusedInterpolation(state);
            return result;
        }

        delayedTrailDisplay = result;
        return SmoothFocusedDisplay(state, result, now);
    }

    private static double ResolveDisplayDelaySeconds(AppSettings settings, AircraftInterpolationFocus? focus)
        => focus?.DisplayDelaySeconds is { } delay && double.IsFinite(delay)
            ? Math.Clamp(delay, 0, 180)
            : settings.DisplayDelaySeconds;

    private static DisplaySample NormalizeDisplaySample(DisplaySample sample)
    {
        double? altitude = sample.AltitudeFt is { } altitudeFt
            ? Math.Max(0, altitudeFt)
            : null;

        return sample with { AltitudeFt = altitude };
    }

    // All sample windows include the first equal timestamp, even after out-of-order updates.
    private static int FirstSampleAtOrAfter(List<AircraftSample> samples, DateTime time)
    {
        var low = 0;
        var high = samples.Count;
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            if (samples[mid].PositionTime < time) low = mid + 1;
            else high = mid;
        }
        return low;
    }

    private static DisplaySample? BuildBaseDisplaySample(
        AircraftState state,
        DateTime displayTime,
        bool allowExtrapolation = true, FlightPredictionSettings? prediction = null)
    {
        AircraftSample? before = null;
        AircraftSample? after = null;
        var low = FirstSampleAtOrAfter(state.Samples, displayTime);
        int left = low - 1;
        if (prediction is { SkipRepeatedFixes: true })
        {
            // Never remove an original observation: OFF, playback, and ground
            // transitions still need the unmodified history.
            while (left > 0 && Repeated(state.Samples, left, prediction)) left--;
            while (low < state.Samples.Count && Repeated(state.Samples, low, prediction)) low++;
        }
        if (low < state.Samples.Count) after = state.Samples[low];
        if (after?.PositionTime == displayTime) before = after;
        else if (left >= 0) before = state.Samples[left];

        if (before is not null && after is not null)
        {
            var span = (after.PositionTime - before.PositionTime).TotalSeconds;
            if (Math.Abs(span) < 0.001)
            {
                return ToDisplaySample(before);
            }

            var t = Math.Clamp((displayTime - before.PositionTime).TotalSeconds / span, 0, 1);
            var runwaySurface = GeoMath.LerpNullable(
                before.RunwaySurfaceAltitudeFt, after.RunwaySurfaceAltitudeFt, t);
            var useBeforeGround = runwaySurface is not null
                || (displayTime - before.PositionTime) <= (after.PositionTime - displayTime);
            var nearestGround = useBeforeGround
                ? before.IsGround
                : after.IsGround;

            return new DisplaySample(
                after.PositionTime,
                GeoMath.Lerp(before.Lat, after.Lat, t),
                GeoMath.Lerp(before.Lon, after.Lon, t),
                GeoMath.LerpNullable(before.AltitudeFt, after.AltitudeFt, t),
                GeoMath.LerpNullable(before.GroundSpeedKt, after.GroundSpeedKt, t),
                GeoMath.LerpAngle(before.TrackDeg, after.TrackDeg, t),
                GeoMath.LerpNullable(before.VRateFtMin, after.VRateFtMin, t),
                nearestGround,
                runwaySurface);
        }

        if (before is null && after is not null)
        {
            return ToDisplaySample(after);
        }

        var last = before ?? state.Samples[^1];
        var extrapolateSeconds = (displayTime - last.PositionTime).TotalSeconds;
        if (allowExtrapolation
            && extrapolateSeconds is >= 0 and <= 10
            && !last.IsGround
            && last.GroundSpeedKt is > 0
            && last.TrackDeg is { } track)
        {
            var distanceNm = last.GroundSpeedKt.Value * extrapolateSeconds / 3600.0;
            var moved = GeoMath.MoveByBearing(last.Lat, last.Lon, track, distanceNm);
            var altitude = last.AltitudeFt;
            if (last.RunwaySurfaceAltitudeFt is { } surface)
            {
                var previous = low >= 2 ? state.Samples[low - 2] : null;
                if (altitude is { } latestFt && previous?.AltitudeFt is { } earlierFt)
                {
                    var span = (last.PositionTime - previous.PositionTime).TotalSeconds;
                    if (span is > 0.1 and <= 15)
                    {
                        var descentFtPerSecond = Math.Min(0, (latestFt - earlierFt) / span);
                        altitude = Math.Max(surface + 0.5, latestFt + descentFtPerSecond * extrapolateSeconds);
                    }
                }
            }
            else if (altitude is not null && last.VRateFtMin is not null)
            {
                altitude += last.VRateFtMin.Value * extrapolateSeconds / 60.0;
            }

            return new DisplaySample(
                last.PositionTime,
                moved.Lat,
                moved.Lon,
                altitude,
                last.GroundSpeedKt,
                last.TrackDeg,
                last.VRateFtMin,
                last.IsGround,
                last.RunwaySurfaceAltitudeFt);
        }

        return ToDisplaySample(last);
    }

    private static DisplaySample SmoothFocusedDisplay(AircraftState state, DisplaySample target, DateTime now)
    {
        var elapsedSeconds = (now - state.FocusedDisplayTime).TotalSeconds;
        if (state.FocusedDisplayTime == DateTime.MinValue || elapsedSeconds is <= 0 or > 2
            || state.FocusedDisplayLat is null || state.FocusedDisplayLon is null)
        {
            StoreFocusedDisplay(state, target, now);
            return target;
        }

        // FR24 supplies a new target every frame. Absorb small target changes
        // over a short window so 30 Hz motion stays responsive and continuous.
        var amount = 1 - Math.Exp(-elapsedSeconds / 0.18);
        var smoothed = target with
        {
            Lat = GeoMath.Lerp(state.FocusedDisplayLat.Value, target.Lat, amount),
            Lon = GeoMath.Lerp(state.FocusedDisplayLon.Value, target.Lon, amount),
            AltitudeFt = GeoMath.LerpNullable(state.FocusedDisplayAltitudeFt, target.AltitudeFt, amount),
            TrackDeg = GeoMath.LerpAngle(state.FocusedDisplayTrackDeg, target.TrackDeg, amount)
        };
        StoreFocusedDisplay(state, smoothed, now);
        return smoothed;
    }

    private static void StoreFocusedDisplay(AircraftState state, DisplaySample sample, DateTime now)
    {
        state.FocusedDisplayTime = now;
        state.FocusedDisplayLat = sample.Lat;
        state.FocusedDisplayLon = sample.Lon;
        state.FocusedDisplayAltitudeFt = sample.AltitudeFt;
        state.FocusedDisplayTrackDeg = sample.TrackDeg;
    }

    private static void ResetFocusedInterpolation(AircraftState state)
    {
        if (state.FocusedDisplayTime == DateTime.MinValue) return;
        state.FocusedDisplayTime = DateTime.MinValue;
        state.FocusedDisplayLat = null;
        state.FocusedDisplayLon = null;
        state.FocusedDisplayAltitudeFt = null;
        state.FocusedDisplayTrackDeg = null;
    }

    private static DisplaySample ApplyEnhancedInterpolation(AircraftState state, DisplaySample baseDisplay, DateTime displayTime)
    {
        if (baseDisplay.RunwaySurfaceAltitudeFt is not null)
        {
            ResetEnhancedInterpolation(state);
            return baseDisplay;
        }

        var mode = GetEnhancedModeFromTwentySecondsAgo(state, displayTime);
        var activeMode = EnhancedInterpolationMode.None;

        if (mode == EnhancedInterpolationMode.Descent && baseDisplay.AltitudeFt is <= 700)
        {
            activeMode = EnhancedInterpolationMode.Descent;
        }
        else if (mode == EnhancedInterpolationMode.GroundBoost && baseDisplay.GroundSpeedKt is >= 100)
        {
            activeMode = EnhancedInterpolationMode.GroundBoost;
        }

        if (activeMode == EnhancedInterpolationMode.None)
        {
            ResetEnhancedInterpolation(state);
            return baseDisplay;
        }

        if (state.EnhancedInterpolationMode != activeMode || state.EnhancedInterpolationLastUpdate == DateTime.MinValue)
        {
            state.EnhancedInterpolationMode = activeMode;
            state.EnhancedInterpolationLastUpdate = displayTime;
            state.EnhancedInterpolationOffsetFt = 0;
        }
        else
        {
            var elapsedSeconds = Math.Max(0, (displayTime - state.EnhancedInterpolationLastUpdate).TotalSeconds);
            state.EnhancedInterpolationLastUpdate = displayTime;
            if (activeMode == EnhancedInterpolationMode.Descent)
            {
                state.EnhancedInterpolationOffsetFt += -7.0 * elapsedSeconds;
            }
            else
            {
                var baseAltitude = baseDisplay.AltitudeFt ?? 0;
                if (baseAltitude >= 500.0)
                {
                    state.EnhancedInterpolationOffsetFt = 0;
                }
                else
                {
                    var nextOffset = state.EnhancedInterpolationOffsetFt + (7.0 * elapsedSeconds);
                    state.EnhancedInterpolationOffsetFt = Math.Min(nextOffset, 500.0 - baseAltitude);
                }
            }
        }

        var altitude = Math.Max(0, (baseDisplay.AltitudeFt ?? 0) + state.EnhancedInterpolationOffsetFt);
        return new DisplaySample(
            baseDisplay.SampleTime,
            baseDisplay.Lat,
            baseDisplay.Lon,
            altitude,
            baseDisplay.GroundSpeedKt,
            baseDisplay.TrackDeg,
            activeMode == EnhancedInterpolationMode.Descent ? -3000 : 3000,
            altitude > 2.0 ? false : baseDisplay.IsGround);
    }

    private static EnhancedInterpolationMode GetEnhancedModeFromTwentySecondsAgo(AircraftState state, DateTime displayTime)
    {
        var referenceTime = displayTime.AddSeconds(-20);
        if (BuildBaseDisplaySample(state, referenceTime) is not { } reference)
        {
            return EnhancedInterpolationMode.None;
        }

        if (reference.IsGround)
        {
            return EnhancedInterpolationMode.GroundBoost;
        }

        var previous = BuildBaseDisplaySample(state, referenceTime.AddSeconds(-5));
        return IsDescending(reference, previous)
            ? EnhancedInterpolationMode.Descent
            : EnhancedInterpolationMode.None;
    }

    private static void ResetEnhancedInterpolation(AircraftState state)
    {
        state.EnhancedInterpolationMode = EnhancedInterpolationMode.None;
        state.EnhancedInterpolationLastUpdate = DateTime.MinValue;
        state.EnhancedInterpolationOffsetFt = 0;
    }

    private static bool IsDescending(DisplaySample current, DisplaySample? prior)
    {
        if (current.VRateFtMin is < 0)
        {
            return true;
        }

        if (prior?.AltitudeFt is { } priorAltitude && current.AltitudeFt is { } currentAltitude)
        {
            return currentAltitude < priorAltitude;
        }

        return false;
    }

    private static DisplaySample ToDisplaySample(AircraftSample sample)
    {
        return new DisplaySample(
            sample.PositionTime,
            sample.Lat,
            sample.Lon,
            sample.AltitudeFt,
            sample.GroundSpeedKt,
            sample.TrackDeg,
            sample.VRateFtMin,
            sample.IsGround,
            sample.RunwaySurfaceAltitudeFt);
    }

    private static bool IsGroundDisplay(
        DisplaySample display,
        AppSettings settings,
        AirportProximity? nearestAirport)
    {
        if (display.Estimated || display.RunwaySurfaceAltitudeFt is not null || display.IsGround)
        {
            return display.IsGround;
        }

        var effectiveAltitudeFt = nearestAirport is { DistanceNm: <= 5 } nearby
            ? nearby.RelativeAltitudeFt
            : display.AltitudeFt;
        if (effectiveAltitudeFt is { } altitude
            && altitude <= settings.GroundAltitudeThresholdFt
            && display.GroundSpeedKt is null or < 100)
        {
            return true;
        }

        return display.AltitudeFt is null && display.GroundSpeedKt is <= 35;
    }

    // Chord length on the unit sphere has the same ordering as great-circle
    // distance. Only the winner needs the precise distance used for thresholds.
    private readonly record struct AirportSite(AirportReference Airport, UnitPoint Point);
    private readonly record struct UnitPoint(double X, double Y, double Z)
    {
        internal static UnitPoint At(double lat, double lon)
        {
            var (sinLat, cosLat) = Math.SinCos(lat * Math.PI / 180);
            var (sinLon, cosLon) = Math.SinCos(lon * Math.PI / 180);
            return new(cosLat * cosLon, cosLat * sinLon, sinLat);
        }

        internal double DistanceSquared(UnitPoint other)
        {
            double dx = X - other.X, dy = Y - other.Y, dz = Z - other.Z;
            return dx * dx + dy * dy + dz * dz;
        }
    }

    private AirportProximity? FindNearestAirport(DisplaySample display)
    {
        var sites = _airportSites;
        if (sites.Length == 0) return null;
        var point = UnitPoint.At(display.Lat, display.Lon);
        int nearest = 0;
        double best = double.PositiveInfinity;
        for (int i = 0; i < sites.Length; i++)
        {
            var squared = point.DistanceSquared(sites[i].Point);
            if (squared >= best) continue;
            best = squared;
            nearest = i;
        }
        var airport = sites[nearest].Airport;
        return new AirportProximity(airport,
            GeoMath.DistanceNm(airport.Latitude, airport.Longitude, display.Lat, display.Lon),
            display.AltitudeFt - airport.ElevationMeters * 3.280839895);
    }

    private FlightAwareDisplayClassification ClassifyDisplayState(
        AircraftState state,
        DisplaySample display,
        bool effectiveIsGround,
        double distanceNm,
        AirportProximity? nearestAirport,
        TrajectoryPatternKind? trajectoryKind,
        AirportScheduleSnapshot? schedule,
        AppSettings settings,
        DateTime now,
        bool forceShow = false)
    {
        var previousState = state.DisplayState;
        var previousDistance = state.LastDisplayDistanceNm;
        var airportDistanceNm = nearestAirport?.DistanceNm ?? distanceNm;
        if (state.IsAirportVehicle)
        {
            // Even a fast runway inspection is ground traffic, never a departure.
            state.DisplayState = AircraftDisplayState.Ground;
            state.LastDisplayDistanceNm = airportDistanceNm;
            return new(state.DisplayState, ScheduleMatchResult.None, "", "",
                AircraftDisplayColors.ColorFor(state.DisplayState), 1);
        }
        var relativeAltitudeFt = nearestAirport?.RelativeAltitudeFt ?? display.AltitudeFt;
        bool transitioned = false;
        var end = display.SampleTime.AddMilliseconds(-100);
        // A delayed or altitude-corrected display need not match the latest ground flag.
        bool hasOpposite = effectiveIsGround
            ? state.GroundSampleCount < state.Samples.Count : state.GroundSampleCount > 0;
        if (hasOpposite)
        {
            for (int i = state.Samples.Count - 1; i >= 0; i--)
            {
                var sample = state.Samples[i];
                if ((now - sample.PositionTime).TotalSeconds > 180) break;
                if (sample.PositionTime >= end || sample.IsGround == effectiveIsGround) continue;
                transitioned = true;
                break;
            }
        }
        var departedGroundRecently = !effectiveIsGround && transitioned;
        var landedRecently = effectiveIsGround && transitioned;
        var departureMotion = !effectiveIsGround
            && nearestAirport is not null
            && airportDistanceNm <= 30
            && relativeAltitudeFt is >= -500 and <= 12_000
            && (departedGroundRecently
                || trajectoryKind == TrajectoryPatternKind.Takeoff && airportDistanceNm <= 12
                || display.VRateFtMin is > 300 && airportDistanceNm <= 8 && relativeAltitudeFt <= 5_000);
        var arrivalMotion = nearestAirport is not null
            && airportDistanceNm <= 30
            && relativeAltitudeFt is >= -500 and <= 12_000
            && (landedRecently
                || !effectiveIsGround && trajectoryKind == TrajectoryPatternKind.Landing && airportDistanceNm <= 20
                || !effectiveIsGround && display.VRateFtMin is < -300 && airportDistanceNm <= 15 && relativeAltitudeFt <= 6_000);
        var candidates = schedule?.Index.GetCandidates(state);
        var match = candidates is null
            ? ScheduleMatchResult.None
            : MatchSchedule(candidates, settings, now, nearestAirport, departureMotion, arrivalMotion);

        if (effectiveIsGround)
        {
            if (!match.IsMatched && candidates is not null)
            {
                match = MatchGroundScheduleByIdentity(candidates, settings, now);
            }

            if (!match.IsMatched && candidates is not null)
            {
                match = MatchGroundScheduleFallback(candidates, settings, now);
            }

            var groundState = AircraftDisplayState.Ground;
            if (landedRecently)
            {
                groundState = AircraftDisplayState.LandingRoll;
            }
            else if (display.GroundSpeedKt is >= 45 && airportDistanceNm <= 3.5)
            {
                groundState = AircraftDisplayState.TakeoffRoll;
            }
            else if (match.IsArrival)
            {
                groundState = AircraftDisplayState.LandingRoll;
            }
            else if (match.IsDeparture)
            {
                groundState = AircraftDisplayState.DepartureCandidate;
            }

            if (groundState is AircraftDisplayState.TakeoffRoll or AircraftDisplayState.DepartureCandidate)
            {
                state.OperationalPhaseAirportCode = nearestAirport?.Airport.Code ?? "";
                state.OperationalPhaseEvidenceTime = now;
            }
            else if (groundState == AircraftDisplayState.LandingRoll)
            {
                state.OperationalPhaseAirportCode = nearestAirport?.Airport.Code ?? "";
                state.OperationalPhaseEvidenceTime = now;
            }

            state.DisplayState = groundState;
            state.LastDisplayDistanceNm = airportDistanceNm;
            return new FlightAwareDisplayClassification(
                groundState,
                match,
                BuildScheduleLabelLine(groundState, match),
                BuildScheduleTimeText(match.Entry),
                AircraftDisplayColors.ColorFor(groundState),
                1);
        }

        var displayState = AircraftDisplayState.UnknownAirborne;
        var samePhaseAirport = nearestAirport is { } nearest
            && string.Equals(state.OperationalPhaseAirportCode, nearest.Airport.Code, StringComparison.OrdinalIgnoreCase);
        var keepDeparture = previousState is AircraftDisplayState.DepartureCandidate
                or AircraftDisplayState.TakeoffRoll
                or AircraftDisplayState.ClimbOut
            && samePhaseAirport
            && now - state.OperationalPhaseEvidenceTime <= TimeSpan.FromMinutes(20)
            && display.VRateFtMin is not < -300
            && (airportDistanceNm <= 50 || relativeAltitudeFt is <= 18_000);
        var keepArrival = previousState is AircraftDisplayState.ArrivalCandidate
                or AircraftDisplayState.FinalApproach
                or AircraftDisplayState.LandingRoll
            && samePhaseAirport
            && now - state.OperationalPhaseEvidenceTime <= TimeSpan.FromMinutes(20)
            && display.VRateFtMin is not > 500
            && airportDistanceNm <= 50;
        var classifyArrival = arrivalMotion
            || !departureMotion && (match.IsArrival && (airportDistanceNm <= 50 || relativeAltitudeFt is <= 12_000)
                || keepArrival);
        var classifyDeparture = departureMotion
            || !arrivalMotion && (match.IsDeparture && (airportDistanceNm <= 50 || relativeAltitudeFt is <= 18_000)
                || keepDeparture);

        if (classifyArrival)
        {
            displayState = AircraftDisplayState.ArrivalCandidate;
            if (airportDistanceNm <= settings.FinalApproachDistanceNm
                && relativeAltitudeFt is <= 4000
                && relativeAltitudeFt <= settings.FinalApproachAltitudeFt
                && display.GroundSpeedKt is null or <= 230)
            {
                displayState = AircraftDisplayState.FinalApproach;
            }
            else if (previousState is AircraftDisplayState.FinalApproach or AircraftDisplayState.ArrivalCandidate
                && (relativeAltitudeFt is <= 100 || display.IsGround)
                && airportDistanceNm <= 3.5)
            {
                displayState = AircraftDisplayState.LandingRoll;
            }

            state.OperationalPhaseAirportCode = nearestAirport?.Airport.Code ?? state.OperationalPhaseAirportCode;
            state.OperationalPhaseEvidenceTime = now;
        }
        else if (classifyDeparture)
        {
            displayState = AircraftDisplayState.DepartureCandidate;
            if (relativeAltitudeFt is <= 50 && display.GroundSpeedKt is >= 45 && airportDistanceNm <= 3.5)
            {
                displayState = AircraftDisplayState.TakeoffRoll;
            }
            else if (relativeAltitudeFt > settings.DepartureClimbThresholdFt
                && (departureMotion || previousDistance is null || airportDistanceNm >= previousDistance - 0.3))
            {
                displayState = AircraftDisplayState.ClimbOut;
            }

            state.OperationalPhaseAirportCode = nearestAirport?.Airport.Code ?? state.OperationalPhaseAirportCode;
            state.OperationalPhaseEvidenceTime = now;
        }
        else if (!forceShow && settings.EnableFlightAwareScheduleFilter && schedule is { HasEntries: true })
        {
            if (!settings.ShowUnmatchedAirborne || settings.UnmatchedAirborneMode == UnmatchedAirborneMode.Hide)
            {
                displayState = AircraftDisplayState.FilteredOut;
            }
        }

        var opacity = displayState == AircraftDisplayState.UnknownAirborne
            && !forceShow
            && settings.UnmatchedAirborneMode == UnmatchedAirborneMode.DimGray
            ? 0.42
            : 1.0;
        var labelLine = BuildScheduleLabelLine(displayState, match);
        var timeText = BuildScheduleTimeText(match.Entry);
        var color = displayState == AircraftDisplayState.UnknownAirborne
            && (forceShow || settings.UnmatchedAirborneMode == UnmatchedAirborneMode.Normal)
            ? AirborneMotionColor(display)
            : AircraftDisplayColors.ColorFor(displayState);

        state.DisplayState = displayState;
        state.LastDisplayDistanceNm = airportDistanceNm;

        return new FlightAwareDisplayClassification(
            displayState,
            match,
            labelLine,
            timeText,
            color,
            opacity);
    }

    private static ScheduleMatchResult MatchSchedule(
        AirportScheduleCandidates candidates,
        AppSettings settings,
        DateTime now,
        AirportProximity? nearestAirport,
        bool departureMotion,
        bool arrivalMotion)
    {
        var airportCode = nearestAirport?.Airport.Code ?? "";
        var (arrival, localArrival) = FindScheduleEntries(
            candidates.Arrivals.Flights,
            now,
            TimeSpan.FromMinutes(settings.ArrivalWindowBeforeMinutes),
            TimeSpan.FromMinutes(settings.ArrivalWindowAfterMinutes),
            airportCode, isArrival: true);
        var (departure, localDeparture) = FindScheduleEntries(
            candidates.Departures.Flights,
            now,
            TimeSpan.FromMinutes(settings.DepartureWindowBeforeMinutes),
            TimeSpan.FromMinutes(settings.DepartureWindowAfterMinutes),
            airportCode, isArrival: false);

        if (departureMotion && localDeparture is not null)
        {
            return new ScheduleMatchResult(localDeparture, false, true);
        }

        if (arrivalMotion && localArrival is not null)
        {
            return new ScheduleMatchResult(localArrival, true, false);
        }

        if (localDeparture is not null && localArrival is null)
        {
            return new ScheduleMatchResult(localDeparture, false, true);
        }

        if (localArrival is not null && localDeparture is null)
        {
            return new ScheduleMatchResult(localArrival, true, false);
        }

        if (localDeparture is not null && localArrival is not null)
        {
            return ClosestScheduleDelta(localDeparture, now) <= ClosestScheduleDelta(localArrival, now)
                ? new ScheduleMatchResult(localDeparture, false, true)
                : new ScheduleMatchResult(localArrival, true, false);
        }

        if (departure is null) return arrival is null
            ? ScheduleMatchResult.None
            : new ScheduleMatchResult(arrival, true, false);
        if (arrival is null) return new ScheduleMatchResult(departure, false, true);
        return ClosestScheduleDelta(departure, now) <= ClosestScheduleDelta(arrival, now)
            ? new ScheduleMatchResult(departure, false, true)
            : new ScheduleMatchResult(arrival, true, false);
    }

    private static bool AirportCodeEquals(string candidate, string expected)
        => expected.Length > 0 && string.Equals(candidate.Trim(), expected, StringComparison.OrdinalIgnoreCase);

    private static ScheduleMatchResult MatchGroundScheduleByIdentity(
        AirportScheduleCandidates candidates,
        AppSettings settings,
        DateTime now)
    {
        var (departure, _) = FindScheduleEntries(
            candidates.Departures.Identities,
            now,
            TimeSpan.FromMinutes(settings.DepartureWindowBeforeMinutes),
            TimeSpan.FromMinutes(settings.DepartureWindowAfterMinutes),
            "", isArrival: false);
        if (departure is not null)
        {
            return new ScheduleMatchResult(departure, false, true);
        }

        var (arrival, _) = FindScheduleEntries(
            candidates.Arrivals.Identities,
            now,
            TimeSpan.FromMinutes(settings.ArrivalWindowBeforeMinutes),
            TimeSpan.FromMinutes(settings.ArrivalWindowAfterMinutes),
            "", isArrival: true);
        return arrival is not null
            ? new ScheduleMatchResult(arrival, true, false)
            : ScheduleMatchResult.None;
    }

    private static ScheduleMatchResult MatchGroundScheduleFallback(
        AirportScheduleCandidates candidates,
        AppSettings settings,
        DateTime now)
    {
        var (arrival, arrivalCount) = FindScheduleEntriesByType(
            candidates.Arrivals.AircraftTypes,
            now,
            TimeSpan.FromMinutes(settings.ArrivalWindowBeforeMinutes),
            TimeSpan.FromMinutes(settings.ArrivalWindowAfterMinutes));
        var (departure, departureCount) = FindScheduleEntriesByType(
            candidates.Departures.AircraftTypes,
            now,
            TimeSpan.FromMinutes(settings.DepartureWindowBeforeMinutes),
            TimeSpan.FromMinutes(settings.DepartureWindowAfterMinutes));

        return (arrivalCount, departureCount) switch
        {
            (0, 1) => new ScheduleMatchResult(departure, false, true),
            (1, 0) => new ScheduleMatchResult(arrival, true, false),
            _ => ScheduleMatchResult.None
        };
    }

    private static (AirportScheduleEntry? Entry, int Count) FindScheduleEntriesByType(
        AirportScheduleEntry[] entries,
        DateTime now,
        TimeSpan before,
        TimeSpan after)
    {
        AirportScheduleEntry? match = null;
        foreach (var entry in entries)
        {
            if (!IsWithinTimeWindow(entry, now, before, after)) continue;
            if (match is not null) return (null, 2);
            match = entry;
        }
        return (match, match is null ? 0 : 1);
    }

    private static bool ShouldIgnoreE190UnstableSample(
        AircraftState state,
        AircraftSample sample,
        AppSettings settings,
        double? sampleDistanceNm)
    {
        var latest = state.Samples.LastOrDefault(s => s.PositionTime < sample.PositionTime);
        if (latest is null)
        {
            return false;
        }

        var dt = (sample.PositionTime - latest.PositionTime).TotalSeconds;
        if (dt <= 0.5 || sample.IsGround != latest.IsGround)
        {
            return false;
        }

        var distNm = GeoMath.DistanceNm(latest.Lat, latest.Lon, sample.Lat, sample.Lon);
        var impliedKt = distNm * 3600.0 / dt;
        var lowAltitude = IsE190LowAltitude(latest) || IsE190LowAltitude(sample);
        var nearAirport = sampleDistanceNm is not null
            && sampleDistanceNm.Value <= settings.FinalApproachDistanceNm + 5.0;
        var landingLike = lowAltitude || (nearAirport && sample.AltitudeFt is null or <= E190LowAltitudeFt);
        var largePositionJump = impliedKt > E190ExtremeOutlierMaxKt
            || (landingLike
                && impliedKt > E190LandingOutlierMaxKt
                && distNm > E190OutlierMinDistanceNm);

        if (largePositionJump)
        {
            return true;
        }

        if (landingLike
            && dt <= 20
            && latest.AltitudeFt is { } priorAltitude
            && sample.AltitudeFt is { } altitude
            && Math.Abs(altitude - priorAltitude) > E190OutlierMaxAltitudeJumpFt)
        {
            return true;
        }

        return landingLike
            && dt <= 20
            && latest.GroundSpeedKt is { } priorSpeed
            && sample.GroundSpeedKt is { } speed
            && Math.Abs(speed - priorSpeed) > E190OutlierMaxSpeedJumpKt;
    }

    private static bool ShouldHideStaleE190(
        AircraftState state,
        DisplaySample display,
        bool effectiveIsGround,
        AppSettings settings,
        DateTime now,
        double distanceNm)
    {
        if (!IsE190Type(state.TypeCode) || state.PositionTime == DateTime.MinValue)
        {
            return false;
        }

        var positionAgeSeconds = (now - state.PositionTime).TotalSeconds;
        if (positionAgeSeconds <= E190LandingStaleHideSeconds)
        {
            return false;
        }

        return effectiveIsGround
            || display.AltitudeFt is <= 1500
            || (distanceNm <= settings.FinalApproachDistanceNm + 2.0
                && display.AltitudeFt is null or <= 3000
                && display.GroundSpeedKt is null or <= 200);
    }

    private static bool IsE190LowAltitude(AircraftSample sample)
    {
        return sample.AltitudeFt is null or <= E190LowAltitudeFt;
    }

    private static bool IsE190Type(string? typeCode)
    {
        return AircraftIdentityNormalizer.NormalizeAircraftType(typeCode) == "E190";
    }

    private static (AirportScheduleEntry? Overall, AirportScheduleEntry? Local) FindScheduleEntries(
        AirportScheduleEntry[] entries,
        DateTime now,
        TimeSpan before,
        TimeSpan after,
        string airportCode,
        bool isArrival)
    {
        AirportScheduleEntry? overall = null;
        AirportScheduleEntry? local = null;
        var overallDelta = double.PositiveInfinity;
        var localDelta = double.PositiveInfinity;
        foreach (var entry in entries)
        {
            if (!IsWithinTimeWindow(entry, now, before, after)) continue;
            var delta = ClosestScheduleDelta(entry, now);
            if (delta < overallDelta)
            {
                overall = entry;
                overallDelta = delta;
            }
            if (delta < localDelta && AirportCodeEquals(isArrival ? entry.Destination : entry.Origin, airportCode))
            {
                local = entry;
                localDelta = delta;
            }
        }
        return (overall, local);
    }

    private static bool IsWithinTimeWindow(AirportScheduleEntry entry, DateTime now, TimeSpan before, TimeSpan after)
    {
        bool Includes(DateTime? time) => time is { } value && now >= value - before && now <= value + after;
        return Includes(entry.ActualTime) || Includes(entry.EstimatedTime) || Includes(entry.ScheduledTime);
    }

    private static double ClosestScheduleDelta(AirportScheduleEntry entry, DateTime now)
    {
        double Delta(DateTime? time) => time is { } value
            ? Math.Abs((value - now).TotalSeconds) : double.MaxValue;
        return Math.Min(Delta(entry.ActualTime), Math.Min(Delta(entry.EstimatedTime), Delta(entry.ScheduledTime)));
    }

    private static string BuildScheduleLabelLine(AircraftDisplayState state, ScheduleMatchResult match)
    {
        return state switch
        {
            AircraftDisplayState.ArrivalCandidate => "ARR / Candidate",
            AircraftDisplayState.FinalApproach => "ARR / Final",
            AircraftDisplayState.LandingRoll => "ARR / Landing",
            AircraftDisplayState.DepartureCandidate => "DEP / Candidate",
            AircraftDisplayState.TakeoffRoll => "DEP / Takeoff",
            AircraftDisplayState.ClimbOut => "DEP / Climb",
            AircraftDisplayState.UnknownAirborne => "",
            AircraftDisplayState.Ground => "",
            _ => ""
        };
    }

    private string BuildRouteText(string originCode, string destinationCode)
    {
        var origin = AirportDisplayName(originCode);
        var destination = AirportDisplayName(destinationCode);
        if (!string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(destination))
            return $"{origin}→{destination}";
        if (!string.IsNullOrWhiteSpace(destination)) return $"→{destination}";
        if (!string.IsNullOrWhiteSpace(origin)) return $"{origin}→";
        return "";
    }

    internal string AirportDisplayName(string code)
    {
        var normalized = code.Trim().ToUpperInvariant();
        return _airportDisplayNames.TryGetValue(normalized, out var name)
            ? name
            : AirportDisplayCode(normalized);
    }

    private static string AirportLabelDisplayName(AirportReference airport)
    {
        if (string.Equals(airport.Code, "RJTT", StringComparison.OrdinalIgnoreCase)) return "羽田";
        if (string.Equals(airport.Code, "RJOO", StringComparison.OrdinalIgnoreCase)) return "伊丹";
        return airport.Name
            .Replace("国際空港", "", StringComparison.Ordinal)
            .Replace("空港", "", StringComparison.Ordinal)
            .Replace("飛行場", "", StringComparison.Ordinal)
            .Trim();
    }

    private static string BuildScheduleTimeText(AirportScheduleEntry? entry)
    {
        if (entry is null)
        {
            return "";
        }

        var time = entry.EstimatedTime ?? entry.ActualTime ?? entry.ScheduledTime;
        if (time is null)
        {
            return "";
        }

        var prefix = entry.Direction == AirportScheduleDirection.Arrival ? "ETA" : "ETD";
        return $"{prefix} {time.Value:HH:mm}";
    }

    private static string AirportDisplayCode(string code)
    {
        return code switch
        {
            "RJTT" => "HND",
            _ => code
        };
    }

    private static string AirborneMotionColor(DisplaySample display)
    {
        return display.VRateFtMin is > 100
            ? "#2ee66b"
            : "#38d6ff";
    }

    private static void ApplyStats(ScheduleFilterStatsBuilder stats, FlightAwareDisplayClassification classification)
    {
        if (classification.Match.IsMatched)
        {
            stats.FlightAwareMatchedCount++;
        }

        switch (classification.DisplayState)
        {
            case AircraftDisplayState.Ground:
                stats.GroundBypassCount++;
                break;
            case AircraftDisplayState.ArrivalCandidate:
            case AircraftDisplayState.FinalApproach:
            case AircraftDisplayState.LandingRoll:
                stats.ArrivalCount++;
                break;
            case AircraftDisplayState.DepartureCandidate:
            case AircraftDisplayState.TakeoffRoll:
            case AircraftDisplayState.ClimbOut:
                stats.DepartureCount++;
                break;
            case AircraftDisplayState.UnknownAirborne:
                stats.UnknownAirborneCount++;
                break;
            case AircraftDisplayState.FilteredOut:
                stats.FilteredOutCount++;
                break;
        }
    }

    private static string BuildCompanyText(string flight, string icao)
    {
        var prefix = GetLeadingAsciiLetters(flight);
        if (prefix.Length >= 2) return prefix;

        if (!string.IsNullOrWhiteSpace(flight) && !ContainsAsciiLetters(flight))
        {
            return "";
        }

        var icaoPrefix = GetLeadingAsciiLetters(icao);
        return icaoPrefix.Length >= 2 ? icaoPrefix : "";
    }

    private static string BuildDetailsText(string flight, string typeCode, bool typeIsScheduled,
        in FlightAwareDisplayClassification classification, string routeText, bool isGround, in DisplaySample display)
    {
        // Format directly into one short-lived buffer. Longer metadata can still grow past it.
        var text = new DefaultInterpolatedStringHandler(20, 7, null, stackalloc char[128]);
        AppendLine(ref text, BuildFlightNumberText(flight));
        if (!string.IsNullOrWhiteSpace(typeCode))
        {
            text.AppendFormatted(typeCode);
            text.AppendLiteral(typeIsScheduled ? "★\n" : "\n");
        }
        AppendLine(ref text, classification.LabelLine);
        AppendLine(ref text, routeText);
        AppendLine(ref text, classification.TimeText);
        if (!isGround)
        {
            text.AppendLiteral("Alt: ");
            if (display.AltitudeFt is { } altitude)
            {
                text.AppendFormatted(altitude, "0");
                text.AppendLiteral(" ft\n");
            }
            else text.AppendLiteral("--\n");
        }
        text.AppendLiteral("Spd: ");
        if (display.GroundSpeedKt is { } speed)
        {
            text.AppendFormatted(speed, "0");
            text.AppendLiteral(" kt");
        }
        else text.AppendLiteral("--");
        return text.ToStringAndClear();

        static void AppendLine(ref DefaultInterpolatedStringHandler target, string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            target.AppendFormatted(line);
            target.AppendLiteral("\n");
        }
    }

    private static string BuildFlightNumberText(string flight)
    {
        var text = (flight ?? "").Trim().ToUpperInvariant();
        if (text.Length == 0
            || string.Equals(text, "GND", StringComparison.OrdinalIgnoreCase)
            || !ContainsAsciiLetters(text))
        {
            return "";
        }

        return text;
    }

    private static bool IsGroundTestLikeFlight(string flight, string companyText)
    {
        if (string.Equals(companyText, "TEST", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals((flight ?? "").Trim(), "@@@", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetLeadingAsciiLetters(string value)
    {
        var trimmed = (value ?? "").Trim();
        int count = 0;
        while (count < trimmed.Length && count < 4 && char.IsAsciiLetter(trimmed[count])) count++;
        return trimmed[..count].ToUpperInvariant();
    }

    private static bool ContainsAsciiLetters(string value)
    {
        foreach (var c in value) if (char.IsAsciiLetter(c)) return true;
        return false;
    }

    private static double? EstimateTrackDeg(List<AircraftSample> samples)
    {
        if (samples.Count < 2)
        {
            return null;
        }

        for (var i = samples.Count - 1; i > 0; i--)
        {
            var a = samples[i - 1];
            var b = samples[i];
            if (a.Lat == b.Lat && a.Lon == b.Lon) continue;
            if (GeoMath.DistanceNm(a.Lat, a.Lon, b.Lat, b.Lon) > 0.005)
            {
                return GeoMath.BearingDeg(a.Lat, a.Lon, b.Lat, b.Lon);
            }
        }

        return null;
    }

    private static double? CalculateGroundSpeedChangeKt(AircraftState state, DisplaySample display)
    {
        if (display.GroundSpeedKt is not { } currentSpeed) return null;
        var windowStart = display.SampleTime.AddSeconds(-30);
        var comparisonEnd = display.SampleTime.AddSeconds(-5);
        var samples = state.Samples;
        for (int i = FirstSampleAtOrAfter(samples, windowStart); i < samples.Count; i++)
        {
            var sample = samples[i];
            if (sample.PositionTime > comparisonEnd) break;
            if (sample.GroundSpeedKt is {} previousSpeed)
                return currentSpeed - previousSpeed;
        }
        return null;
    }

    private static TrajectoryPatternKind? ClassifyTrajectoryKind(AircraftState state, DisplaySample display, DateTime now)
    {
        if (!display.IsGround && display.VRateFtMin is < -100)
        {
            return TrajectoryPatternKind.Landing;
        }

        if (!display.IsGround && display.VRateFtMin is > 100)
        {
            return TrajectoryPatternKind.Takeoff;
        }

        // Samples are already ordered by AddSampleNoLock, including late packets.
        var samples = state.Samples;
        if (samples.Count < 2) return null;
        var last = samples[^1];
        int start = FirstSampleAtOrAfter(samples, now.AddSeconds(-120));
        if (start >= samples.Count - 1) return null;
        if (state.HasGroundTransition)
        {
            for (int i = samples.Count - 2; i >= start; i--)
                if (samples[i].IsGround != last.IsGround)
                    return last.IsGround ? TrajectoryPatternKind.Landing : TrajectoryPatternKind.Takeoff;
        }
        var first = samples[start];
        if (first.AltitudeFt is { } firstAltitude && last.AltitudeFt is { } lastAltitude)
        {
            var delta = lastAltitude - firstAltitude;
            if (delta < -300)
            {
                return TrajectoryPatternKind.Landing;
            }

            if (delta > 300)
            {
                return TrajectoryPatternKind.Takeoff;
            }
        }

        return null;
    }

    private void TryCaptureTrajectoryPatternNoLock(AircraftState state, DateTime now)
    {
        if (state.Samples.Count < 4 || !state.HasGroundTransition)
        {
            return;
        }

        for (var i = 1; i < state.Samples.Count; i++)
        {
            var previous = state.Samples[i - 1];
            var current = state.Samples[i];
            TrajectoryPatternKind? kind = null;

            if (!previous.IsGround && current.IsGround)
            {
                kind = TrajectoryPatternKind.Landing;
            }
            else if (previous.IsGround && !current.IsGround)
            {
                kind = TrajectoryPatternKind.Takeoff;
            }

            if (kind is null)
            {
                continue;
            }

            var transitionAgeSeconds = (now - current.PositionTime).TotalSeconds;
            if (transitionAgeSeconds < TrajectoryPatternStore.SecondsAfterTransition)
            {
                continue;
            }

            var transitionKey = $"{kind}:{current.PositionTime:O}";
            if (state.ProcessedTrajectoryTransitions.Contains(transitionKey))
            {
                continue;
            }

            var points = BuildTransitionPatternSamples(state.Samples, current.PositionTime);
            if (points.Count >= 120)
            {
                _trajectoryPatterns.Observe(kind.Value, points);
                state.ProcessedTrajectoryTransitions.Add(transitionKey);
            }
            else if (transitionAgeSeconds > 220)
            {
                state.ProcessedTrajectoryTransitions.Add(transitionKey);
            }
        }
    }

    private static IReadOnlyList<TrajectoryPatternSamplePoint> BuildTransitionPatternSamples(
        IReadOnlyList<AircraftSample> samples,
        DateTime transitionTime)
    {
        if (samples.Count < 2)
        {
            return [];
        }

        if (samples[0].PositionTime > transitionTime.AddSeconds(-60)
            || samples[^1].PositionTime < transitionTime.AddSeconds(60))
        {
            return [];
        }

        // Targets advance by one second. Keep the first sample at or after each
        // target instead of rescanning the same history up to 241 times.
        int next = 0;
        var points = new List<TrajectoryPatternSamplePoint>(
            TrajectoryPatternStore.SecondsBeforeTransition + TrajectoryPatternStore.SecondsAfterTransition + 1);
        for (var second = -TrajectoryPatternStore.SecondsBeforeTransition;
             second <= TrajectoryPatternStore.SecondsAfterTransition;
             second++)
        {
            var target = transitionTime.AddSeconds(second);
            while (next < samples.Count && samples[next].PositionTime < target) next++;
            if (next == samples.Count) break;
            var after = samples[next];
            if (next == 0 && after.PositionTime > target) continue;
            var before = after.PositionTime == target ? after : samples[next - 1];
            var point = InterpolatePatternSample(before, after, target, second);
            if (point is not null)
            {
                points.Add(point);
            }
        }

        return points;
    }

    private static TrajectoryPatternSamplePoint? InterpolatePatternSample(
        AircraftSample before,
        AircraftSample after,
        DateTime target,
        int second)
    {
        var span = (after.PositionTime - before.PositionTime).TotalSeconds;
        if (span > 45)
        {
            return null;
        }

        if (Math.Abs(span) < 0.001)
        {
            return new TrajectoryPatternSamplePoint(
                second,
                before.Lat,
                before.Lon,
                before.AltitudeFt,
                before.GroundSpeedKt,
                before.VRateFtMin,
                before.IsGround);
        }

        var t = Math.Clamp((target - before.PositionTime).TotalSeconds / span, 0, 1);
        var nearestGround = (target - before.PositionTime) <= (after.PositionTime - target)
            ? before.IsGround
            : after.IsGround;

        return new TrajectoryPatternSamplePoint(
            second,
            GeoMath.Lerp(before.Lat, after.Lat, t),
            GeoMath.Lerp(before.Lon, after.Lon, t),
            GeoMath.LerpNullable(before.AltitudeFt, after.AltitudeFt, t),
            GeoMath.LerpNullable(before.GroundSpeedKt, after.GroundSpeedKt, t),
            GeoMath.LerpNullable(before.VRateFtMin, after.VRateFtMin, t),
            nearestGround);
    }

    private bool UpdateDisplayTrail(AircraftState state, DisplaySample display, bool effectiveIsGround,
        AircraftInterpolationFocus? focus, AppSettings settings, DateTime now)
    {
        if (state.Key == settings.RuntimeAircraftOrbitTrailKey)
        {
            var delay = settings.EnableInterpolation ? ResolveDisplayDelaySeconds(settings, focus) : 0;
            if (state.DisplayTrailOrbitDelaySeconds != delay || state.DisplayTrailSeedRetentionSeconds != settings.TrailRetentionSeconds)
            {
                ClearDisplayTrail(state);
                state.DisplayTrailOrbitDelaySeconds = delay;
                state.DisplayTrailSeedRetentionSeconds = settings.TrailRetentionSeconds;
                SeedDisplayTrail(state, delay, settings, now);
            }
            RecordDisplayTrailPoint(state, display, effectiveIsGround, settings, now);
            return true;
        }
        state.DisplayTrailOrbitDelaySeconds = null;

        if (!settings.RuntimeAirportTourTrailsEnableBit)
        {
            if (state.DisplayTrailFocus is not null) ClearDisplayTrail(state);
            RecordDisplayTrailPoint(state, display, effectiveIsGround, settings, now);
            return settings.ShowTrails || state.Key == settings.RuntimePinpTrailKey;
        }

        if (!settings.ShowTrails || focus is null)
        {
            var pane = settings.RuntimeAirportPaneTrailArea;
            var paneNeedsTrail = settings.ShowTrails && pane is not null
                && GeoMath.DistanceNm(pane.Latitude, pane.Longitude, display.Lat, display.Lon) <= pane.RadiusNm;
            if (paneNeedsTrail)
            {
                if (state.DisplayTrailFocus is not null) ClearDisplayTrail(state);
                RecordDisplayTrailPoint(state, display, effectiveIsGround, settings, now);
                return true;
            }
            ClearDisplayTrail(state);
            return false;
        }

        if (state.DisplayTrailFocus != focus || state.DisplayTrailSeedRetentionSeconds != settings.TrailRetentionSeconds)
        {
            ClearDisplayTrail(state);
            state.DisplayTrailFocus = focus;
            state.DisplayTrailSeedRetentionSeconds = settings.TrailRetentionSeconds;
            SeedDisplayTrail(state, Math.Clamp(focus.DisplayDelaySeconds ?? settings.DisplayDelaySeconds, 0, 180), settings, now);
        }
        RecordDisplayTrailPoint(state, display, effectiveIsGround, settings, now, classifyGround: true);
        return true;
    }

    private static void ClearDisplayTrail(AircraftState state)
    {
        state.DisplayTrackHistory.Clear();
        state.DisplayTrailFocus = null;
        state.DisplayTrailOrbitDelaySeconds = null;
        state.CachedGeoTrail = null;
    }

    private void SeedDisplayTrail(AircraftState state, double delay,
        AppSettings settings, DateTime now)
    {
        if (state.Samples.Count == 0 || now <= state.DisplayTrailResetTime) return;
        var end = now.AddSeconds(-delay);
        var start = end.AddSeconds(-settings.TrailRetentionSeconds);
        if (start < state.Samples[0].PositionTime) start = state.Samples[0].PositionTime;
        // Clear-trails must not resurrect the history that the user explicitly removed.
        if (start.AddSeconds(delay) <= state.DisplayTrailResetTime)
            start = state.DisplayTrailResetTime.AddSeconds(-delay).AddTicks(1);
        var historyState = new AircraftState();
        historyState.Samples.AddRange(state.Samples);
        historyState.GroundSampleCount = state.GroundSampleCount;
        for (var time = start; time <= end.AddSeconds(-1); time = time.AddSeconds(1))
        {
            if (time > state.Samples[^1].PositionTime) break;
            if (BuildBaseDisplaySample(historyState, time, allowExtrapolation: false) is not { } sample) continue;
            if (settings.EnableEnhancedInterpolation)
                sample = ApplyEnhancedInterpolation(historyState, sample, time);
            sample = NormalizeDisplaySample(sample);
            var isGround = IsGroundDisplay(sample, settings, FindNearestAirport(sample));
            state.DisplayTrackHistory.Add(new RenderedTrackPoint(sample.Lat, sample.Lon,
                sample.AltitudeFt, isGround, sample.VRateFtMin, time.AddSeconds(delay)));
        }
    }

    private void RecordDisplayTrailPoint(
        AircraftState state,
        DisplaySample display,
        bool effectiveIsGround,
        AppSettings settings,
        DateTime now,
        bool classifyGround = false)
    {
        var retention = TimeSpan.FromSeconds(settings.TrailRetentionSeconds);

        if (now <= state.DisplayTrailResetTime || now - state.PositionTime > retention)
        {
            return;
        }

        var latest = state.DisplayTrackHistory.Count == 0 ? null : state.DisplayTrackHistory[^1];
        if (latest?.Time is {} lastTime && (now - lastTime).TotalSeconds < 1.0)
        {
            return;
        }

        state.DisplayTrackHistory.Add(new RenderedTrackPoint(
            display.Lat,
            display.Lon,
            display.AltitudeFt,
            classifyGround ? IsGroundDisplay(display, settings, FindNearestAirport(display)) : effectiveIsGround,
            display.VRateFtMin,
            now));
    }

    private static IReadOnlyList<System.Numerics.Vector3> BuildTrailPoints(AircraftState state, AppSettings settings, DateTime now)
    {
        var cutoff = now.AddSeconds(-settings.TrailRetentionSeconds);
        var points = new List<System.Numerics.Vector3>();

        foreach (var point in state.DisplayTrackHistory)
        {
            if (point.Time < cutoff)
            {
                continue;
            }

            points.Add(GeoMath.ToLocalMeters(
                point.Lat,
                point.Lon,
                point.AltitudeFt,
                point.IsGround,
                settings.CenterLat,
                settings.CenterLon,
                settings.AltitudeScale));
        }

        return points;
    }

    private static IReadOnlyList<RenderedTrackPoint> BuildGeoTrailPoints(AircraftState state)
    {
        // History is append-only apart from pruning/clearing. Endpoints and count detect
        // every such mutation, including a rolling window whose count stays constant.
        var history = state.DisplayTrackHistory;
        if (state.CachedGeoTrail is { } cached && cached.Count == history.Count
            && (history.Count == 0 || ReferenceEquals(cached[0], history[0]) && ReferenceEquals(cached[^1], history[^1])))
            return cached;
        // RenderedTrackPoint is immutable. Copy references into the versioned
        // snapshot so earlier frames stay valid without cloning every point.
        return state.CachedGeoTrail = new RenderedTrackSnapshot(history);
    }

    private AircraftState[] SnapshotStates()
    {
        lock (_gate) return _states.Values.ToArray();
    }

    private static DateTime SampleCutoff(DateTime now, AppSettings settings)
    {
        double retention = Math.Max(settings.MaxAgeSeconds + settings.DisplayDelaySeconds + 30, 300);
        // Preserve the 100 s descent history even near the end of a long forecast.
        if (settings.LandingPrediction.EnableBit)
            retention = Math.Max(retention, settings.DisplayDelaySeconds + settings.LandingPrediction.MaxSeconds +
                settings.LandingPrediction.FadeSeconds + 101);
        return now.AddSeconds(-retention);
    }

    private static void TrimSamples(AircraftState state, DateTime cutoff)
    {
        var samples = state.Samples;
        int expired = 0;
        while (expired < samples.Count && samples[expired].PositionTime < cutoff)
        {
            if (samples[expired].IsGround) state.GroundSampleCount--;
            expired++;
        }
        if (expired == 0) return;
        samples.RemoveRange(0, expired);
        if (samples.Count == 0) samples.TrimExcess();
    }

    private void PruneNoLock(DateTime now, AppSettings settings)
    {
        var sampleCutoff = SampleCutoff(now, settings);
        var trailCutoff = now.AddSeconds(-settings.TrailRetentionSeconds);
        var removeAfter = TimeSpan.FromSeconds(Math.Max(settings.MaxAgeSeconds * 4, 600));
        foreach (var state in SnapshotStates())
        {
            // A busy aircraft must not hold up maintenance of all other aircraft.
            if (!Monitor.TryEnter(state.SyncRoot)) continue;
            try
            {
                if (now - state.LastSeen > removeAfter || settings.E190AircraftBlockEnableBit && IsE190(state.TypeCode))
                {
                    lock (_gate)
                        if (_states.TryGetValue(state.Key, out var current) && ReferenceEquals(current, state))
                            _states.Remove(state.Key);
                    continue;
                }
                TrimSamples(state, sampleCutoff);
                var trail = state.DisplayTrackHistory;
                int expired = 0;
                while (expired < trail.Count && trail[expired].Time < trailCutoff) expired++;
                if (expired > 0)
                {
                    trail.RemoveRange(0, expired);
                    // A stale or hidden aircraft may not build another snapshot for minutes.
                    // Older displayed frames keep their own immutable copy.
                    state.CachedGeoTrail = null;
                    if (trail.Count == 0) trail.TrimExcess();
                }
            }
            finally { Monitor.Exit(state.SyncRoot); }
        }
    }

    private static AircraftInterpolationFocus? FindInterpolationFocus(
        AppSettings settings,
        double latitude,
        double longitude)
    {
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude)) return null;
        foreach (var focus in settings.RuntimeInterpolationFocusAreas)
        {
            if (!double.IsFinite(focus.Latitude) || !double.IsFinite(focus.Longitude)
                || !double.IsFinite(focus.RadiusNm) || focus.RadiusNm <= 0) continue;
            var latitudeRange = focus.RadiusNm / 60.0;
            var longitudeRange = latitudeRange / Math.Max(0.2, Math.Cos(focus.Latitude * Math.PI / 180.0));
            if (Math.Abs(latitude - focus.Latitude) > latitudeRange
                || Math.Abs(longitude - focus.Longitude) > longitudeRange) continue;
            if (GeoMath.DistanceNm(focus.Latitude, focus.Longitude, latitude, longitude) <= focus.RadiusNm)
                return focus;
        }
        return null;
    }

    private static string GetActiveSourceText(AircraftState state, DateTime now, int maxAgeSeconds)
    {
        var sources = state.Sources;
        var threshold = Math.Max(maxAgeSeconds * 2, 120);
        // Sources can expire or become active again between frames, including on replay.
        // Recheck timestamps every time and reuse only the full, sorted set of names.
        int count = 0;
        string last = "";
        foreach (var source in sources)
        {
            if ((now - source.Value).TotalSeconds > threshold) continue;
            last = source.Key;
            count++;
        }
        if (count <= 1) return last;
        if (count == sources.Count && state.AllSourcesText is { } cached) return cached;
        var names = new string[count];
        int index = 0;
        foreach (var source in sources)
            if ((now - source.Value).TotalSeconds <= threshold) names[index++] = source.Key;
        Array.Sort(names, StringComparer.OrdinalIgnoreCase);
        var text = string.Join('+', names);
        if (count == sources.Count) state.AllSourcesText = text;
        return text;
    }

    private static bool IsE190(string? typeCode)
        => string.Equals((typeCode ?? "").Trim(), "E190", StringComparison.OrdinalIgnoreCase);

    private readonly record struct DisplaySample(
        DateTime SampleTime,
        double Lat,
        double Lon,
        double? AltitudeFt,
        double? GroundSpeedKt,
        double? TrackDeg,
        double? VRateFtMin,
        bool IsGround,
        double? RunwaySurfaceAltitudeFt = null,
        bool Estimated = false,
        double Opacity = 1,
        bool LandingForecast = false);

    private sealed record LandingAltitudeCorrection(double AltitudeFt, bool IsGround);

    private sealed record LandingRunwayApproach(
        AirportReference Airport,
        AirportRunwayPoint RunwayPoint,
        double DistanceNm);

    private sealed record RunwaySurface(
        AirportReference Airport,
        AirportRunwayPoint NearestRunwayPoint,
        double DistanceNm);

    private readonly record struct AirportProximity(
        AirportReference Airport,
        double DistanceNm,
        double? RelativeAltitudeFt);

    private readonly record struct FlightAwareDisplayClassification(
        AircraftDisplayState DisplayState,
        ScheduleMatchResult Match,
        string LabelLine,
        string TimeText,
        string Color,
        double Opacity);

    private sealed class ScheduleFilterStatsBuilder
    {
        public int AdsbAircraftCount { get; set; }
        public int FlightAwareMatchedCount { get; set; }
        public int GroundBypassCount { get; set; }
        public int ArrivalCount { get; set; }
        public int DepartureCount { get; set; }
        public int UnknownAirborneCount { get; set; }
        public int FilteredOutCount { get; set; }

        public ScheduleFilterStats ToStats()
        {
            return new ScheduleFilterStats(
                AdsbAircraftCount,
                FlightAwareMatchedCount,
                GroundBypassCount,
                ArrivalCount,
                DepartureCount,
                UnknownAirborneCount,
                FilteredOutCount);
        }
    }

    private static class AircraftDisplayColors
    {
        public static string ColorFor(AircraftDisplayState state)
        {
            return state switch
            {
                AircraftDisplayState.ArrivalCandidate => "#38d6ff",
                AircraftDisplayState.FinalApproach => "#1ea7ff",
                AircraftDisplayState.LandingRoll => "#38d6ff",
                AircraftDisplayState.DepartureCandidate => "#2ee66b",
                AircraftDisplayState.TakeoffRoll => "#2ee66b",
                AircraftDisplayState.ClimbOut => "#2ee66b",
                AircraftDisplayState.Ground => "#e8edf0",
                AircraftDisplayState.UnknownAirborne => "#9aa3aa",
                AircraftDisplayState.FilteredOut => "#000000",
                _ => "#38d6ff"
            };
        }
    }
}
