using Win_AirMap.Models;

namespace Win_AirMap.Services;

internal sealed class RunwayLandingCorrection(RunwayLandingPath path)
{
    private const double AltitudeBlendStartDistanceNm = 4.5;
    private const double FullyCorrectedDistanceNm = 2.0;
    private DateTime _lastTime;
    private DateTime? _touchdownTime;
    private double _lastAlongNm;
    private double? _lastRawAltitudeFt;
    private RunwayLandingEstimate _lastEstimate;
    private double? _missingAltitudeScale;
    private bool _holdForGlidePath;
    private double _approachSpeedKt;
    private double _minimumRollSpeedKt = double.PositiveInfinity;

    internal RunwayLandingPath Path { get; } = path;

    internal static RunwayLandingEstimate? EstimateDeparture(
        AircraftUpdate update, AircraftState aircraft, DateTime time, IReadOnlyList<RunwayLandingPath> paths)
    {
        if (update.GroundSpeedKt is not >= 110 || update.TrackDeg is not { } track
            || update.AltitudeFt is > 25 || update.VRateFtMin is < -250) return null;

        foreach (var path in paths)
        {
            if ((update.OriginAirportCode is { Length: 3 } && path.AirportCode.Length == 3
                    && !string.Equals(update.OriginAirportCode, path.AirportCode, StringComparison.OrdinalIgnoreCase))
                || Math.Abs(GeoMath.ShortestAngleDelta(path.BearingDeg, track)) > 15) continue;
            var position = path.Project(update.Lat!.Value, update.Lon!.Value);
            // A fast, accelerating departure can still carry the ground flag after rotation.
            var liftOff = update.IsGround is false || update.GroundSpeedKt >= 145
                ? path.LengthNm * 0.50 : path.LengthNm + 0.06;
            if (position.AlongNm <= liftOff || position.AlongNm > path.LengthNm + 1.0
                || position.CrossNm > path.SurfaceWidthNm) continue;

            var sawAcceleratingRoll = aircraft.Samples.Any(sample =>
            {
                var age = (time - sample.PositionTime).TotalSeconds;
                if (age is <= 0 or > 55 || sample.Source != "FR24" || !sample.IsGround
                    || sample.GroundSpeedKt is not (>= 35 and <= 100)
                    || sample.TrackDeg is not { } rollTrack
                    || Math.Abs(GeoMath.ShortestAngleDelta(path.BearingDeg, rollTrack)) > 15) return false;
                var roll = path.Project(sample.Lat, sample.Lon);
                if (roll.AlongNm < 0 || roll.AlongNm >= Math.Min(liftOff, path.LengthNm)
                    || roll.CrossNm > path.SurfaceWidthNm) return false;
                var impliedSpeed = (position.AlongNm - roll.AlongNm) * 3600 / age;
                return impliedSpeed >= sample.GroundSpeedKt * 0.8 && impliedSpeed <= update.GroundSpeedKt * 1.2;
            });
            if (!sawAcceleratingRoll) continue;

            var floor = path.SurfaceAltitudeFt(position.AlongNm);
            return new RunwayLandingEstimate(floor + (position.AlongNm - liftOff) * 300, floor, false);
        }
        return null;
    }

    internal static RunwayLandingEstimate? Apply(
        AircraftUpdate update, AircraftState aircraft, DateTime time, IReadOnlyList<RunwayLandingPath> paths)
    {
        var latitude = update.Lat!.Value;
        var longitude = update.Lon!.Value;
        if (aircraft.RunwayLanding is { } current)
        {
            var result = current.Continue(update, time, latitude, longitude, aircraft.TrackDeg);
            if (result is not null) return result;
            aircraft.RunwayLanding = null;
            return null;
        }

        if (update.GroundSpeedKt is not { } speed || speed < 45
            || update.TrackDeg is not { } track
            || update.AltitudeFt is > 2100
            || update.VRateFtMin is > 250)
        {
            return null;
        }

        RunwayLandingCorrection? best = null;
        RunwayLandingEstimate? estimate = null;
        var bestScore = double.PositiveInfinity;
        foreach (var candidate in paths)
        {
            if (speed < candidate.MinimumApproachSpeedKt || !candidate.IsNear(latitude, longitude)) continue;
            var position = candidate.Project(latitude, longitude);
            var hasAltitude = HasAirborneAltitude(update);
            var isDistant = position.AlongNm < -AltitudeBlendStartDistanceNm;
            if (position.AlongNm < -RunwayLandingPath.MaximumApproachDistanceNm
                || isDistant && hasAltitude
                || position.AlongNm > candidate.LengthNm)
            {
                continue;
            }
            var course = candidate.MatchCourse(latitude, longitude, position, track, 23);
            if (course is null) continue;

            var sighting = AssessDescent(candidate, position.AlongNm, aircraft.Samples, time, isDistant);
            if (sighting is not { } descent
                || isDistant && !descent.SupportsDistantCorrection(candidate, course.Value)) continue;

            var score = course.Value.CrossNm + descent.MeanCrossNm
                + course.Value.HeadingDifferenceDeg * 0.001
                - descent.PublishedApproachAgreement * 0.025;
            if (score >= bestScore) continue;

            var proposed = new RunwayLandingCorrection(candidate);
            var initial = proposed.Start(update, time, position, descent, isDistant);
            if (initial is null) continue;
            bestScore = score;
            best = proposed;
            estimate = initial;
        }

        aircraft.RunwayLanding = best;
        return estimate;
    }

    private RunwayLandingEstimate? Start(
        AircraftUpdate update, DateTime time, RunwayPosition position, DescentEvidence descent, bool isDistant)
    {
        var hasAltitude = HasAirborneAltitude(update);
        if (hasAltitude && descent.AltitudeOffsetFt < 120) return null;
        if (!hasAltitude && update.IsGround is not true && update.AltitudeFt is null) return null;
        if (!hasAltitude && descent.LastAlongNm < position.AlongNm - 1.8) return null;

        _lastAlongNm = descent.LastAlongNm;
        _holdForGlidePath = isDistant && descent.DescentFtPerNm < 120;
        _lastEstimate = new RunwayLandingEstimate(
            descent.LastAltitudeFt, Path.SurfaceAltitudeFt(_lastAlongNm), false);
        return Estimate(update, time, position, hasAltitude);
    }

    private RunwayLandingEstimate? Continue(
        AircraftUpdate update, DateTime time, double latitude, double longitude, double? previousTrack)
    {
        if (time == _lastTime) return _lastEstimate;
        var position = Path.Project(latitude, longitude);
        var interval = (time - _lastTime).TotalSeconds;
        var track = update.TrackDeg ?? previousTrack;
        var rawAltitude = update.AltitudeFt;
        var floor = Path.SurfaceAltitudeFt(position.AlongNm);
        var rising = rawAltitude > floor + 85 && update.IsGround is not true
            && (update.VRateFtMin is > 250
                || _lastRawAltitudeFt > floor + 60 && rawAltitude > _lastRawAltitudeFt + 60
                || _touchdownTime is not null && update.GroundSpeedKt >= _minimumRollSpeedKt + 12
                || _touchdownTime is null && rawAltitude > floor + Path.ApproachHeightFt(position.AlongNm) + 240);

        var impliedSpeed = (position.AlongNm - _lastAlongNm) * 3600 / interval;
        var returnedToSameApproach = interval is > 30 and <= 90
            && position.AlongNm < 0 && _touchdownTime is null && !HasAirborneAltitude(update)
            && update.GroundSpeedKt is { } speed && speed > 0
            && impliedSpeed >= speed * 0.5 && impliedSpeed <= speed * 1.8;
        if (interval < 0 || interval > 30 && !returnedToSameApproach
            || rising || position.AlongNm < _lastAlongNm - 0.08
            || position.AlongNm > Path.LengthNm + 0.03)
        {
            return null;
        }

        if (_touchdownTime is { } touchdown)
        {
            if (update.GroundSpeedKt is { } rollSpeed) _minimumRollSpeedKt = Math.Min(_minimumRollSpeedKt, rollSpeed);
            return position.CrossNm <= Path.SurfaceWidthNm && (time - touchdown).TotalSeconds <= 45
                ? Store(update, time, position.AlongNm, floor, floor, isGround: true)
                : null;
        }

        if (track is null || Path.MatchCourse(latitude, longitude, position, track.Value, 32) is null)
            return null;

        return Estimate(update, time, position, HasAirborneAltitude(update));
    }

    private RunwayLandingEstimate? Estimate(
        AircraftUpdate update, DateTime time, RunwayPosition position, bool hasAltitude)
    {
        var along = Math.Max(_lastAlongNm, position.AlongNm);
        var floor = Path.SurfaceAltitudeFt(along);
        var targetHeight = Path.ApproachHeightFt(along);
        var slowingOnRunway = position.AlongNm >= 0.08 && update.IsGround is true
            && update.GroundSpeedKt <= _approachSpeedKt - 20;
        var stoppedOnRunway = position.AlongNm >= 0.08 && update.IsGround is true
            && _lastAlongNm >= 0.08 && Math.Abs(position.AlongNm - _lastAlongNm) <= 0.008
            && (time - _lastTime).TotalSeconds >= 3;
        if (position.AlongNm >= Path.TouchdownDistanceNm || slowingOnRunway || stoppedOnRunway)
        {
            if (position.CrossNm > Path.SurfaceWidthNm) return null;
            if (_touchdownTime is null && hasAltitude && update.AltitudeFt > floor + 100) return null;
            _touchdownTime = time;
            if (update.GroundSpeedKt is { } rollSpeed) _minimumRollSpeedKt = rollSpeed;
            return Store(update, time, along, floor, floor, isGround: true);
        }
        if (update.GroundSpeedKt is { } speed && along is >= -1 and < 0)
            _approachSpeedKt = along >= -0.25 ? speed : Math.Max(_approachSpeedKt, speed);

        double height;
        if (hasAltitude)
        {
            _missingAltitudeScale = null;
            _holdForGlidePath = false;
            var progress = Math.Clamp((AltitudeBlendStartDistanceNm + along)
                / (AltitudeBlendStartDistanceNm - FullyCorrectedDistanceNm), 0, 1);
            var blend = progress * progress * (3 - 2 * progress);
            height = GeoMath.Lerp(update.AltitudeFt!.Value - floor, targetHeight, blend);
        }
        else if (_holdForGlidePath)
        {
            // An aircraft can intercept the published glide path from level flight.
            // Keep its last observed altitude until that path descends through it.
            height = targetHeight;
        }
        else
        {
            var previousTargetHeight = Path.ApproachHeightFt(_lastAlongNm);
            var previousHeight = _lastEstimate.AltitudeFt - _lastEstimate.SurfaceAltitudeFt;
            _missingAltitudeScale ??= Math.Clamp(previousHeight / Math.Max(1, previousTargetHeight), 0.15, 1.15);
            height = targetHeight * _missingAltitudeScale.Value;
        }

        var altitude = Math.Max(floor + 0.5, Math.Min(floor + height, _lastEstimate.AltitudeFt));
        return Store(update, time, along, altitude, floor, isGround: false);
    }

    private RunwayLandingEstimate Store(AircraftUpdate update, DateTime time, double along,
        double altitude, double floor, bool isGround)
    {
        _lastTime = time;
        _lastAlongNm = along;
        _lastRawAltitudeFt = update.AltitudeFt;
        _lastEstimate = new RunwayLandingEstimate(altitude, floor, isGround);
        return _lastEstimate;
    }

    private static bool HasAirborneAltitude(AircraftUpdate update)
        => update.IsGround is not true && update.AltitudeFt is > 25;

    private static DescentEvidence? AssessDescent(
        RunwayLandingPath path, double currentAlongNm, List<AircraftSample> history, DateTime time, bool isDistant)
    {
        var offsets = new List<double>(8);
        double lastAlong = 0, lastAltitude = 0, lastRawAltitude = 0, earliestAlong = 0, earliestAltitude = 0;
        double crossSum = 0;
        var publishedMatches = 0;
        for (var index = history.Count - 1; index >= 0 && offsets.Count < 8; index--)
        {
            var sample = history[index];
            var age = (time - sample.PositionTime).TotalSeconds;
            if (age > 85) break;
            if (age <= 0 || sample.Source != "FR24") continue;
            var projected = path.Project(sample.Lat, sample.Lon);
            var rawAltitude = sample.RunwaySurfaceAltitudeFt is null ? sample.AltitudeFt : sample.ReportedLandingAltitudeFt;
            var rawGround = sample.RunwaySurfaceAltitudeFt is null ? sample.IsGround : sample.ReportedLandingIsGround;
            if (rawGround is true || rawAltitude is null || rawAltitude <= path.Entry.ElevationFt + 32
                || sample.GroundSpeedKt is not { } speed || speed < path.MinimumApproachSpeedKt
                || projected.AlongNm >= Math.Min(0, currentAlongNm - 0.03)
                || projected.AlongNm < -RunwayLandingPath.MaximumApproachDistanceNm - 3
                || sample.TrackDeg is not { } track)
            {
                continue;
            }
            var course = path.MatchCourse(sample.Lat, sample.Lon, projected, track, 25);
            if (course is null) continue;
            if (offsets.Count > 0 && projected.AlongNm >= earliestAlong - 0.035) continue;

            if (sample.VRateFtMin is > 350 || offsets.Count == 1 && rawAltitude < lastRawAltitude - 65)
                return null;

            if (offsets.Count == 0)
            {
                if (age > 45) return null;
                lastAlong = projected.AlongNm;
                lastAltitude = sample.AltitudeFt ?? rawAltitude.Value;
                lastRawAltitude = rawAltitude.Value;
            }
            earliestAlong = projected.AlongNm;
            earliestAltitude = rawAltitude.Value;
            crossSum += course.Value.CrossNm;
            if (course.Value.Published) publishedMatches++;
            offsets.Add(path.Entry.ElevationFt + path.ApproachHeightFt(projected.AlongNm) - rawAltitude.Value);
        }

        var spanNm = lastAlong - earliestAlong;
        if (offsets.Count < 3 || spanNm < 0.18
            || earliestAltitude < lastRawAltitude + (isDistant ? -75 : 35))
            return null;
        offsets.Sort();
        var descentFtPerNm = (earliestAltitude - lastRawAltitude) / spanNm;
        return new DescentEvidence(lastAlong, lastAltitude, offsets[offsets.Count / 2],
            crossSum / offsets.Count, (double)publishedMatches / offsets.Count, descentFtPerNm,
            offsets.Count, spanNm);
    }

    private readonly record struct DescentEvidence(
        double LastAlongNm, double LastAltitudeFt, double AltitudeOffsetFt,
        double MeanCrossNm, double PublishedApproachAgreement, double DescentFtPerNm,
        int SampleCount, double SpanNm)
    {
        internal bool SupportsDistantCorrection(RunwayLandingPath path, RunwayCourseMatch currentCourse)
        {
            var expected = path.ApproachHeightFt(LastAlongNm);
            var height = LastAltitudeFt - path.Entry.ElevationFt;
            if (height < expected * 0.32 || height > expected * 1.35
                || PublishedApproachAgreement < 0.5 && MeanCrossNm > 0.08)
                return false;
            if (DescentFtPerNm is >= 120 and <= 650) return true;

            return (SampleCount >= 4 || SpanNm >= 0.5)
                && DescentFtPerNm is >= -85 and < 120
                && height <= expected * 1.25 && currentCourse.CrossNm <= 0.05 && MeanCrossNm <= 0.065;
        }
    }
}

internal readonly record struct RunwayLandingEstimate(double AltitudeFt, double SurfaceAltitudeFt, bool IsGround);
internal readonly record struct RunwayPosition(double AlongNm, double CrossNm);
internal readonly record struct RunwayCourseMatch(double CrossNm, double HeadingDifferenceDeg, bool Published);

internal sealed class RunwayLandingPath
{
    internal const double MaximumApproachDistanceNm = 12;
    private const double NmPerLatitudeDegree = 60;
    private readonly double _nmPerLongitudeDegree;
    private readonly double _east;
    private readonly double _north;
    private readonly double _endElevationFt;
    private readonly double _slopeFtPerNm;
    private readonly double _crossingHeightFt;
    private readonly Segment[] _publishedSegments;

    internal RunwayLandingPath(
        LandingRunwayThreshold entry, LandingRunwayThreshold end, double widthMeters, double defaultSlopeFtPerNm,
        string airportCode)
    {
        Entry = entry;
        AirportCode = airportCode;
        _endElevationFt = end.ElevationFt;
        _nmPerLongitudeDegree = NmPerLatitudeDegree * Math.Cos(entry.Latitude * Math.PI / 180);
        var (x, y) = ProjectLocal(end.Latitude, end.Longitude);
        LengthNm = Math.Sqrt(x * x + y * y);
        _east = x / LengthNm;
        _north = y / LengthNm;
        BearingDeg = GeoMath.BearingDeg(entry.Latitude, entry.Longitude, end.Latitude, end.Longitude);
        SurfaceWidthNm = (widthMeters / 2 + 27) / GeoMath.NauticalMileToMeters;
        _slopeFtPerNm = entry.GlideSlopeDeg is { } angle
            ? Math.Tan(angle * Math.PI / 180) * GeoMath.NauticalMileToMeters / GeoMath.FeetToMeters
            : defaultSlopeFtPerNm;
        _crossingHeightFt = entry.CrossingHeightFt ?? 52;
        var waypoints = entry.FinalApproachFixes
            .Select(fix => ProjectLocal(fix.Latitude, fix.Longitude)).Append((X: 0d, Y: 0d)).ToArray();
        _publishedSegments = waypoints.Zip(waypoints.Skip(1), (from, to) =>
            new Segment(from.X, from.Y, to.X, to.Y)).ToArray();
    }

    internal LandingRunwayThreshold Entry { get; }
    internal string AirportCode { get; }
    internal double BearingDeg { get; }
    internal double LengthNm { get; }
    internal double SurfaceWidthNm { get; }
    private const double ApproachWidthNm = 0.11;
    internal double MinimumApproachSpeedKt => LengthNm < 0.65 ? 45 : 55;
    internal double TouchdownDistanceNm => Math.Min(0.24, LengthNm * 0.35);

    internal bool IsNear(double latitude, double longitude)
    {
        var (x, y) = ProjectLocal(latitude, longitude);
        var extent = MaximumApproachDistanceNm + ApproachWidthNm;
        if (Math.Abs(x) > extent || Math.Abs(y) > extent) return false;
        if (Math.Abs(x) <= 3.8 && Math.Abs(y) <= 3.8) return true;
        var along = x * _east + y * _north;
        return along >= -MaximumApproachDistanceNm && along < 0
            && (Math.Abs(x * _north - y * _east) <= ApproachWidthNm
                || _publishedSegments.Any(segment => segment.DistanceNm(x, y) <= ApproachWidthNm));
    }

    internal RunwayPosition Project(double latitude, double longitude)
    {
        var (x, y) = ProjectLocal(latitude, longitude);
        return new RunwayPosition(x * _east + y * _north, Math.Abs(x * _north - y * _east));
    }

    internal (double Lat, double Lon) Centerline(double alongNm) =>
        (Entry.Latitude + alongNm * _north / NmPerLatitudeDegree,
         Entry.Longitude + alongNm * _east / _nmPerLongitudeDegree);

    internal double SurfaceAltitudeFt(double alongNm)
        => GeoMath.Lerp(Entry.ElevationFt, _endElevationFt, Math.Clamp(alongNm / LengthNm, 0, 1));

    internal double ApproachHeightFt(double alongNm)
    {
        if (alongNm < 0) return _crossingHeightFt - alongNm * _slopeFtPerNm;

        // Match the approach grade at the threshold and flatten at touchdown.
        var progress = Math.Min(1, alongNm / TouchdownDistanceNm);
        var curve = 2 - _slopeFtPerNm * TouchdownDistanceNm / _crossingHeightFt;
        return _crossingHeightFt * (1 - progress) * (1 - progress) * (1 + curve * progress);
    }

    internal RunwayCourseMatch? MatchCourse(
        double latitude, double longitude, RunwayPosition position, double track, double maximumHeadingDifference)
    {
        var difference = Math.Abs(GeoMath.ShortestAngleDelta(BearingDeg, track));
        RunwayCourseMatch? best = position.CrossNm <= ApproachWidthNm && difference <= maximumHeadingDifference
            ? new RunwayCourseMatch(position.CrossNm, difference, false)
            : null;
        if (position.AlongNm >= -0.35 || _publishedSegments.Length == 0) return best;

        var (x, y) = ProjectLocal(latitude, longitude);
        foreach (var segment in _publishedSegments)
        {
            var cross = segment.DistanceNm(x, y);
            if (cross > ApproachWidthNm) continue;
            var segmentDifference = Math.Abs(GeoMath.ShortestAngleDelta(segment.BearingDeg, track));
            if (segmentDifference > maximumHeadingDifference) continue;
            var publishedMatch = cross <= 0.065;
            if (best is null || cross <= best.Value.CrossNm + (publishedMatch ? 0.012 : 0))
                best = new RunwayCourseMatch(cross, segmentDifference, publishedMatch);
        }
        return best;
    }

    private (double X, double Y) ProjectLocal(double latitude, double longitude)
        => ((longitude - Entry.Longitude) * _nmPerLongitudeDegree,
            (latitude - Entry.Latitude) * NmPerLatitudeDegree);

    private readonly record struct Segment(double StartX, double StartY, double EndX, double EndY)
    {
        internal double BearingDeg { get; } = GeoMath.NormalizeDegrees(
            Math.Atan2(EndX - StartX, EndY - StartY) * 180 / Math.PI);

        internal double DistanceNm(double x, double y)
        {
            var dx = EndX - StartX;
            var dy = EndY - StartY;
            var squaredLength = dx * dx + dy * dy;
            var t = squaredLength <= 0 ? 0
                : Math.Clamp(((x - StartX) * dx + (y - StartY) * dy) / squaredLength, 0, 1);
            var deltaX = x - (StartX + t * dx);
            var deltaY = y - (StartY + t * dy);
            return Math.Sqrt(deltaX * deltaX + deltaY * deltaY);
        }
    }
}
