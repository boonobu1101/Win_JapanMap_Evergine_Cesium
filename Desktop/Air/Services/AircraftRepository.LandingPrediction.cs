using Win_AirMap.Models;

namespace Win_AirMap.Services;

public sealed partial class AircraftRepository
{
    private DisplaySample? PredictLanding(AircraftState state, ForecastState? history, DateTime time,
        LandingPredictionSettings settings)
    {
        var samples = state.Samples;
        int next = FirstSampleAtOrAfter(samples, time);
        int index = next - 1;
        if (index < 2) return null;
        var last = samples[index];
        if (last.GroundSpeedKt is not (>= 30 and <= 230) || last.AltitudeFt > 6000) return null;

        // A relay timestamp may advance on a frozen point, including during
        // rollout. Do not extend a forecast or restart braking with each poll.
        bool SamePosition(AircraftSample other) => other.Lat == last.Lat && other.Lon == last.Lon;
        while (next < samples.Count && SamePosition(samples[next]) && samples[next].VRateFtMin is not > 200
            && samples[next].AltitudeFt <= last.AltitudeFt + 55) next++;
        if (next < samples.Count)
        {
            // Normal bracketing observations take precedence. When reception
            // resumes after a gap, avoid interpolating backwards across an
            // entire approach while waiting for the delayed clock to catch up.
            var after = samples[next];
            if (history is not { Landing: true, InGap: true } || after.PositionTime <= time
                || after.VRateFtMin > 200 || !after.IsGround && after.AltitudeFt > last.AltitudeFt + 55)
                return null;
        }
        if (last.VRateFtMin > 200) return null;
        while (index > 0 && SamePosition(samples[index-1])) index--;
        var fix = samples[index];
        if (last.AltitudeFt > fix.AltitudeFt + 55 || next < samples.Count && history?.Anchor != fix.PositionTime) return null;
        if (LandingAnchor.Match(samples, index, _landingRunwayPaths, settings) is not { } anchor) return null;

        var path = anchor.Path;
        var motion = anchor.Predict(LandingNetwork.Value, settings);
        double age = (time - fix.PositionTime).TotalSeconds;
        double opacity = age <= motion.EndTime ? 1 : settings.FadeSeconds <= 0 ? 0 :
            1 - SmoothStep((age - motion.EndTime) / settings.FadeSeconds);
        var (along, speed) = motion.At(age);
        bool ground = Math.Min(age, motion.EndTime) >= motion.TouchdownTime;
        double nm = along / 1852;
        double surface = path.SurfaceAltitudeFt(nm);
        var from = path.Centerline(anchor.Along / 1852);
        var center = path.Centerline(nm);
        // Join the centreline smoothly by touchdown. For an anchor already
        // rolling, blend out its small lateral tracking error over three seconds.
        double converge = motion.TouchdownTime > 0 ? Math.Min(10, motion.TouchdownTime) : 3;
        double residual = 1 - SmoothStep(Math.Min(age, motion.EndTime) / converge);
        // Low barometric readings must not cause a climb back up to the nominal glide path.
        double initial = fix.AltitudeFt!.Value - path.SurfaceAltitudeFt(anchor.Along / 1852);
        double nominal = path.ApproachHeightFt(anchor.Along / 1852);
        double Height(double alongNm)
        {
            double profile = path.ApproachHeightFt(alongNm);
            if (initial <= 0 || nominal <= 0) return profile;
            return initial < nominal ? profile * initial / nominal : profile + residual * (initial - nominal);
        }
        double height = ground ? 0 : Math.Max(1, Height(nm));
        return new DisplaySample(fix.PositionTime,
            center.Lat + residual * (fix.Lat - from.Lat), center.Lon + residual * (fix.Lon - from.Lon),
            surface + height, speed / FlightNetwork.MetresPerKnot,
            GeoMath.LerpAngle(path.BearingDeg, fix.TrackDeg, residual),
            ground ? 0 : (Height(nm + speed / 1852) - height) * 60,
            ground, surface, Estimated: true, Opacity: opacity, LandingForecast: true);
    }
}
