using Win_AirMap.Models;

namespace Win_AirMap.Services;

// A runway match must be supported by the preceding descent. A ground bit by
// itself is unreliable near the threshold, and fast departures also use the runway.
internal readonly record struct LandingAnchor(RunwayLandingPath Path, double Along, double Speed,
    double PreviousSpeed, double Interval, double MeasuredSpeed)
{
    internal double Touchdown => Path.TouchdownDistanceNm * 1852;
    internal double Length => Path.LengthNm * 1852;

    internal static LandingAnchor? Match(List<AircraftSample> samples, int index,
        IReadOnlyList<RunwayLandingPath> paths, LandingPredictionSettings settings)
    {
        if (index < 2) return null;
        var fix = samples[index];
        if (fix.GroundSpeedKt is not (>= 30 and <= 230) || fix.TrackDeg is not (>= 0 and <= 360)
            || fix.AltitudeFt is not (>= -500 and <= 6000) || fix.VRateFtMin > 200) return null;

        LandingAnchor? best = null;
        double score = double.PositiveInfinity;
        foreach (var path in paths)
        {
            if (Math.Abs(path.Entry.Latitude - fix.Lat) > .1 || Math.Abs(path.Entry.Longitude - fix.Lon) > .16) continue;
            double heading = Math.Abs(GeoMath.ShortestAngleDelta(fix.TrackDeg.Value, path.BearingDeg));
            if (heading > settings.HeadingToleranceDeg) continue;
            var p = path.Project(fix.Lat, fix.Lon);
            if (p.AlongNm < -settings.ApproachDistanceNm || p.AlongNm * 1852 >= path.LengthNm * 1852 - settings.RunwayMarginMeters
                || p.CrossNm * 1852 > settings.CrossTrackMeters
                || p.AlongNm >= 0 && p.CrossNm > path.SurfaceWidthNm) continue;

            if ((path.LengthNm - path.TouchdownDistanceNm) * 1852 <= settings.RunwayMarginMeters) continue;
            bool roll = p.AlongNm >= path.TouchdownDistanceNm;
            var speed = fix.GroundSpeedKt.Value;
            if (roll ? !settings.RolloutEnableBit || speed <= settings.EndSpeedKt : speed < path.MinimumApproachSpeedKt)
                continue;
            double height = Math.Max(0, fix.AltitudeFt.Value - path.SurfaceAltitudeFt(p.AlongNm));
            if (height > settings.ApproachHeightFt || height > path.ApproachHeightFt(p.AlongNm) + (p.AlongNm >= 0 ? 120 : 360)
                || fix.IsGround && p.AlongNm < -.5) continue;
            double rank = p.CrossNm * 1852 + 2 * heading;
            if (rank >= score) continue;

            double previousSpeed = 0, observed = 0, duration = 0;
            int aligned = 0;
            bool descent = false;
            for (int j = index - 1; j >= 0; --j)
            {
                var prior = samples[j];
                double dt = (fix.PositionTime - prior.PositionTime).TotalSeconds;
                if (dt > 100) break;
                if (dt < 1 || prior.Lat == fix.Lat && prior.Lon == fix.Lon) continue;
                var before = path.Project(prior.Lat, prior.Lon);
                double distance = (p.AlongNm - before.AlongNm) * 1852;
                if (before.CrossNm > .14 || distance <= 0 || prior.TrackDeg is not (>= 0 and <= 360) ||
                    Math.Abs(GeoMath.ShortestAngleDelta(path.BearingDeg, prior.TrackDeg.Value)) > 25) break;
                if (aligned++ == 0)
                {
                    if (dt > 25 || prior.GroundSpeedKt is not (>= 30 and <= 240)
                        || distance / dt is < 5 or > 165 || prior.AltitudeFt < fix.AltitudeFt - 55
                        || roll && speed > prior.GroundSpeedKt + 8) break;
                    previousSpeed = prior.GroundSpeedKt.Value;
                    observed = distance / dt;
                    duration = dt;
                }
                if (aligned >= 2 && distance >= 330 && before.AlongNm < 0 && !prior.IsGround
                    && prior.AltitudeFt >= Math.Max(fix.AltitudeFt.Value, path.Entry.ElevationFt) + 40)
                {
                    descent = true;
                    break;
                }
            }
            if (!descent) continue;
            score = rank;
            best = new(path, p.AlongNm * 1852, speed, previousSpeed, duration, observed);
        }
        return best;
    }

    internal void Features(Span<float> x)
    {
        double course = Path.BearingDeg * Math.PI / 180;
        x[0] = (float)((Speed - 130) / 40);
        x[1] = (float)((Speed - PreviousSpeed) / Interval);
        x[2] = (float)((MeasuredSpeed - Speed * FlightNetwork.MetresPerKnot) / 15);
        x[3] = (float)((Length - 2600) / 850);
        x[4] = (float)(Math.Min(Along, 0) / 2700);
        x[5] = (float)(Math.Max(Along, 0) / 800);
        x[6] = (float)Math.Cos(course);
        x[7] = (float)Math.Sin(course);
        x[8] = (float)((Path.Entry.Latitude - 35) / 6);
        x[9] = (float)((Path.Entry.Longitude - 136) / 7);
        for (int i = 0; i < x.Length; i++) x[i] = Math.Clamp(x[i], -2, 2);
    }

    internal LandingMotion Predict(FlightNetwork network, LandingPredictionSettings settings)
    {
        Span<float> x = stackalloc float[FlightNetwork.Inputs], h = stackalloc float[FlightNetwork.Hidden],
            y = stackalloc float[FlightNetwork.Outputs];
        Features(x);
        network.Evaluate(x, h, y);
        return Motion(y, settings);
    }

    // The MLP estimates approach velocity correction, braking strength and
    // coasting time as a single trajectory. Never regress each frame separately.
    internal LandingMotion Motion(ReadOnlySpan<float> y, LandingPredictionSettings settings)
    {
        double mix = settings.NeuralWeightPercent / 100;
        double speed = Speed * FlightNetwork.MetresPerKnot;
        double velocity = speed + mix * Math.Min(10, speed * .2) * Math.Tanh(y[0]);
        double braking = Math.Clamp(settings.DecelerationMps2 + mix * (.2 + 1.2 * Math.Tanh(y[1])), .5, 3.5);
        double coast = mix * 4 * (1 + Math.Tanh(y[2])) * Math.Clamp(1 - (Along - Touchdown) / 500, 0, 1);
        double touchdownTime = Math.Max(0, Touchdown - Along) / velocity;
        double remaining = Length - settings.RunwayMarginMeters - Math.Max(Touchdown, Along);
        double endSpeed = Math.Min(velocity, settings.EndSpeedKt * FlightNetwork.MetresPerKnot);
        coast = Math.Min(coast, Math.Max(0, remaining * .25 / velocity));
        // For a short runway increase braking rather than run through the far end.
        braking = Math.Max(braking, (velocity * velocity - endSpeed * endSpeed) / (2 * Math.Max(.01, remaining - velocity * coast)));
        double end = touchdownTime;
        if (settings.RolloutEnableBit && remaining > 0)
            end += coast + (velocity - endSpeed) / braking;
        return new(Along, velocity, braking, touchdownTime, touchdownTime + coast, Math.Min(end, settings.MaxSeconds));
    }
}

internal readonly record struct LandingMotion(double Start, double Speed, double Braking,
    double TouchdownTime, double BrakeTime, double EndTime)
{
    internal (double Along, double Speed) At(double seconds)
    {
        double t = Math.Min(seconds, EndTime);
        double brakingTime = Math.Max(0, t - BrakeTime);
        return (Start + Speed * t - .5 * Braking * brakingTime * brakingTime, Speed - Braking * brakingTime);
    }
}
