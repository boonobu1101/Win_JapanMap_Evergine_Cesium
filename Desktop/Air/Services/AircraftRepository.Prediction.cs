using System.IO;
using System.Text.Json;
using Win_AirMap.Models;

namespace Win_AirMap.Services;

public sealed partial class AircraftRepository
{
    // Display-only state. Never send model output back to the observation list,
    // landing detector, or the next forecast as if it had been measured.
    internal sealed class ForecastState
    {
        internal DateTime Anchor, LastTime, RecoveryStart, ResumeAt;
        internal double Delay, Lat, Lon, Height, Opacity = 1;
        internal double LatOffset, LonOffset, HeightOffset, StartOpacity;
        internal bool InGap, Landing;
    }

    private static readonly Lazy<FlightNetwork> Network = LoadNetwork("flight");
    private static readonly Lazy<FlightNetwork> LandingNetwork = LoadNetwork("landing");

    private static Lazy<FlightNetwork> LoadNetwork(string name) => new(() =>
    {
        using var stream = typeof(AircraftRepository).Assembly.GetManifestResourceStream(
            $"Win_JapanMap.Data.{name}-prediction.json") ?? throw new InvalidDataException($"Missing {name} network");
        var weights = JsonSerializer.Deserialize<float[]>(stream);
        if (weights?.Length != FlightNetwork.Count || !weights.All(float.IsFinite))
            throw new InvalidDataException($"Invalid {name} network");
        return new FlightNetwork(weights);
    });

    private static bool Repeated(List<AircraftSample> samples, int index, FlightPredictionSettings settings)
    {
        if (index <= 0) return false;
        var current = samples[index];
        var prior = samples[index-1];
        return !current.IsGround && !prior.IsGround && current.GroundSpeedKt >= settings.RepeatMinSpeedKt
            && current.Lat == prior.Lat && current.Lon == prior.Lon;
    }

    private DisplaySample ApplyFlightPrediction(AircraftState state, DisplaySample sample,
        FlightPredictionSettings settings, LandingPredictionSettings? landing, DateTime time, double delay)
    {
        var history = state.Forecast;
        if (history != null && (time < history.LastTime || delay != history.Delay || time - history.LastTime > TimeSpan.FromSeconds(5)))
            state.Forecast = history = null;

        var estimate = landing == null ? null : PredictLanding(state, history, time, landing);
        bool onRunwayPath = estimate.HasValue;
        if (estimate.HasValue) sample = estimate.Value;
        else if (history is { Landing: true, InGap: true } && sample.SampleTime == history.Anchor)
            state.Forecast = history = null; // A setting excluded the same fix. No new observation to recover to.
        double age = (time - sample.SampleTime).TotalSeconds;
        bool gap = onRunwayPath || settings.EnableBit && age > 0 && !sample.IsGround &&
            sample.GroundSpeedKt is >= 40 and < double.PositiveInfinity;
        if (!gap && history == null) return sample;
        history ??= state.Forecast = new ForecastState { Delay = delay };
        var sourceTime = sample.SampleTime;
        if (gap && !onRunwayPath)
        {
            // Test the same anchor throughout a gap, not the evolving predicted
            // position. Avoid a second airport lookup for long-expired targets.
            bool approach = age < Math.Max(settings.CruiseSeconds,settings.ApproachSeconds) + settings.FadeSeconds
                && sample.VRateFtMin is not > 300 && state.DisplayState != AircraftDisplayState.ClimbOut
                && FindNearestAirport(sample) is {} near && near.DistanceNm <= settings.ApproachDistanceNm
                && near.RelativeAltitudeFt <= settings.ApproachHeightFt;
            double limit = settings.PredictionEnableBit && sample.TrackDeg is {} track && double.IsFinite(track)
                ? (approach ? settings.ApproachSeconds : settings.CruiseSeconds) : 0;
            double opacity = age <= limit ? 1 : settings.FadeSeconds <= 0 ? 0 :
                1 - SmoothStep((age - limit) / settings.FadeSeconds);
            if (opacity > 0 && limit > 0)
                sample = EstimatePosition(state, sample, settings, Math.Min(age,limit), approach);
            sample = sample with { Estimated = true, Opacity = opacity };
        }

        bool useLandingSettings = onRunwayPath || history.Landing && !gap;
        double fadeSeconds = useLandingSettings ? landing!.FadeSeconds : settings.FadeSeconds;
        double recoverySeconds = useLandingSettings ? landing!.RecoverySeconds : settings.RecoverySeconds;

        // If a long gap already faded out, do not show a fictitious slow trip
        // across it when the first ground report arrives ahead of the display clock.
        // Latch the first new fix. The interpolation window's right edge keeps
        // advancing and need not ever coincide with an actual display tick.
        if (history.ResumeAt == default && history.InGap && history.Opacity <= 0 && !gap &&
            sourceTime > time && (sourceTime-history.Anchor).TotalSeconds > delay + fadeSeconds)
            history.ResumeAt = sourceTime;
        if (time < history.ResumeAt)
        {
            history.LastTime = time;
            return sample with { Estimated = true, Opacity = 0 };
        }
        history.ResumeAt = default;

        if (history.InGap && (!gap || history.Anchor != sourceTime))
        {
            double dt = (time - history.LastTime).TotalSeconds;
            var expected = GeoMath.MoveByBearing(history.Lat,history.Lon,sample.TrackDeg ?? 0,
                (sample.GroundSpeedKt ?? 0) * dt / 3600);
            bool relocate = history.Opacity <= 0 || GeoMath.DistanceNm(expected.Lat,expected.Lon,sample.Lat,sample.Lon) > 1;
            history.LatOffset = relocate ? 0 : expected.Lat - sample.Lat;
            history.LonOffset = relocate ? 0 : expected.Lon - sample.Lon;
            history.HeightOffset = relocate ? 0 : Math.Clamp(history.Height - (sample.AltitudeFt ?? 0), -250, 250);
            history.StartOpacity = relocate ? 0 : history.Opacity;
            history.RecoveryStart = time;
        }
        double elapsed = (time - history.RecoveryStart).TotalSeconds;
        bool recovering = elapsed < recoverySeconds;
        if (recovering)
        {
            double weight = 1 - SmoothStep(elapsed / recoverySeconds);
            double? altitude = sample.AltitudeFt;
            if (!sample.IsGround && altitude.HasValue)
                altitude = Math.Max(sample.RunwaySurfaceAltitudeFt ?? 0, altitude.Value + history.HeightOffset * weight);
            sample = sample with
            {
                Lat = sample.Lat + history.LatOffset * weight,
                Lon = sample.Lon + history.LonOffset * weight,
                AltitudeFt = altitude,
                Estimated = true,
                Opacity = sample.Opacity * (1 - (1-history.StartOpacity) * weight)
            };
        }
        history.Landing = useLandingSettings;
        history.Anchor = sourceTime;
        history.InGap = gap;
        history.LastTime = time;
        history.Lat = sample.Lat;
        history.Lon = sample.Lon;
        history.Height = sample.AltitudeFt ?? 0;
        history.Opacity = sample.Opacity;
        if (!gap && !recovering) state.Forecast = null;
        return sample;
    }

    private static double SmoothStep(double x)
    {
        x = Math.Clamp(x,0,1);
        return x*x*(3-2*x);
    }

    private static DisplaySample EstimatePosition(AircraftState state, DisplaySample current,
        FlightPredictionSettings settings, double seconds, bool approach)
    {
        double course = current.TrackDeg!.Value;
        double forward = current.GroundSpeedKt!.Value * FlightNetwork.MetresPerKnot, right = 0;
        double climb = Math.Clamp((current.VRateFtMin ?? 0)/60, -80, 80);
        var samples = state.Samples;
        int index = FirstSampleAtOrAfter(samples,current.SampleTime)-1;
        while (index>=0 && samples[index].Lat==current.Lat && samples[index].Lon==current.Lon) index--;
        if (index>=0 && samples[index] is { IsGround:false, TrackDeg:{} heading, GroundSpeedKt:{} speed, AltitudeFt:{} alt } prev &&
            current.AltitudeFt is {} height && double.IsFinite(alt+heading+speed+height+forward))
        {
            double dt = (current.SampleTime-prev.PositionTime).TotalSeconds;
            if (dt is >= 1 and <= 20)
            {
                var a = new FlightNetwork.Point(prev.Lat,prev.Lon,alt,speed,heading);
                var b = new FlightNetwork.Point(current.Lat,current.Lon,height,current.GroundSpeedKt.Value,course);
                (forward,right,climb) = Network.Value.Predict(a,b,dt,seconds,settings.NeuralWeightPercent/100);
            }
        }
        double bearing = course + Math.Atan2(right,forward)*180/Math.PI;
        var position = GeoMath.MoveByBearing(current.Lat,current.Lon,bearing,double.Hypot(forward,right)*seconds/1852);
        var surface = current.RunwaySurfaceAltitudeFt;
        double? altitude = current.AltitudeFt + climb*seconds;
        if (approach && state.RunwayLanding is {} landing && current.AltitudeFt is {} start && surface.HasValue)
        {
            // Continue the active published approach, allowing only a small NN
            // deviation. Predictions must not invent touchdown or a ground roll.
            var path = landing.Path;
            var from = path.Project(current.Lat,current.Lon);
            var to = path.Project(position.Lat,position.Lon);
            if (to.AlongNm >= from.AlongNm && path.MatchCourse(position.Lat,position.Lon,to,bearing,35) != null)
            {
                double profileDelta = path.ApproachHeightFt(to.AlongNm) - path.ApproachHeightFt(from.AlongNm);
                double floor = path.SurfaceAltitudeFt(to.AlongNm);
                double residual = Math.Clamp(climb*seconds-profileDelta,-seconds*2,seconds*2);
                altitude = floor + Math.Max(1,start-surface.Value+profileDelta+residual);
                surface = floor;
            }
        }
        else if (approach && state.LandingAltitudeInterpolationActive && current.AltitudeFt is {} corrected)
        {
            // The legacy correction uses an airport-specific descent gradient
            // for sites with no active detailed runway path.
            double Remaining(double lat,double lon) => GeoMath.DistanceNm(lat,lon,
                state.LandingAltitudeRunwayLatitude,state.LandingAltitudeRunwayLongitude);
            double from = Remaining(current.Lat,current.Lon);
            double to = Remaining(position.Lat,position.Lon);
            if (to < from)
            {
                double slope = state.LandingAltitudeSlopeFtPerNm;
                double drop = (from-to)*slope;
                double residual = Math.Clamp(climb*seconds+drop,-seconds*2,seconds*2);
                surface = state.LandingAltitudeAirportElevationFt;
                altitude = Math.Min(corrected-drop+residual,surface.Value+to*slope);
            }
        }
        if (altitude.HasValue) altitude = Math.Max((surface ?? 0)+1,altitude.Value);
        return current with { Lat=position.Lat, Lon=position.Lon, AltitudeFt=altitude,
            RunwaySurfaceAltitudeFt=surface, TrackDeg=GeoMath.NormalizeDegrees(bearing) };
    }
}
