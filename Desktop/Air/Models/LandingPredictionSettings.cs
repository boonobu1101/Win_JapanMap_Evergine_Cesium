using Win_AirMap.Infrastructure;

namespace Win_AirMap.Models;

// Runway-based prediction is opt-in independently of ordinary in-flight smoothing.
public sealed class LandingPredictionSettings : ObservableObject
{
    private bool _enableBit, _rolloutEnableBit = true;
    private double _approachDistanceNm = 3, _approachHeightFt = 1500;
    private double _headingToleranceDeg = 15, _crossTrackMeters = 150;
    private double _maxSeconds = 120, _neuralWeightPercent = 100;
    private double _recoverySeconds = 5, _fadeSeconds = 5;
    private double _decelerationMps2 = 1.5, _endSpeedKt = 30, _runwayMarginMeters = 100;

    private static double Limit(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    public bool EnableBit
    {
        get => _enableBit;
        set => SetProperty(ref _enableBit, value);
    }

    public double ApproachDistanceNm
    {
        get => _approachDistanceNm;
        set => SetProperty(ref _approachDistanceNm, Limit(value, .5, 5, 3));
    }

    public double ApproachHeightFt
    {
        get => _approachHeightFt;
        set => SetProperty(ref _approachHeightFt, Limit(value, 200, 3000, 1500));
    }

    public double HeadingToleranceDeg
    {
        get => _headingToleranceDeg;
        set => SetProperty(ref _headingToleranceDeg, Limit(value, 2, 25, 15));
    }

    public double CrossTrackMeters
    {
        get => _crossTrackMeters;
        set => SetProperty(ref _crossTrackMeters, Limit(value, 20, 200, 150));
    }

    public double MaxSeconds
    {
        get => _maxSeconds;
        set => SetProperty(ref _maxSeconds, Limit(value, 10, 180, 120));
    }

    public double NeuralWeightPercent
    {
        get => _neuralWeightPercent;
        set => SetProperty(ref _neuralWeightPercent, Limit(value, 0, 100, 100));
    }

    public double RecoverySeconds
    {
        get => _recoverySeconds;
        set => SetProperty(ref _recoverySeconds, Limit(value, 0, 15, 5));
    }

    public double FadeSeconds
    {
        get => _fadeSeconds;
        set => SetProperty(ref _fadeSeconds, Limit(value, 0, 15, 5));
    }

    public bool RolloutEnableBit
    {
        get => _rolloutEnableBit;
        set => SetProperty(ref _rolloutEnableBit, value);
    }

    public double DecelerationMps2
    {
        get => _decelerationMps2;
        set => SetProperty(ref _decelerationMps2, Limit(value, .6, 3, 1.5));
    }

    public double EndSpeedKt
    {
        get => _endSpeedKt;
        set => SetProperty(ref _endSpeedKt, Limit(value, 5, 60, 30));
    }

    public double RunwayMarginMeters
    {
        get => _runwayMarginMeters;
        set => SetProperty(ref _runwayMarginMeters, Limit(value, 30, 300, 100));
    }
}
