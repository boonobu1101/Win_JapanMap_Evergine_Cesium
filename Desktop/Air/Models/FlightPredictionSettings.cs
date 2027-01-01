using Win_AirMap.Infrastructure;

namespace Win_AirMap.Models;

// Keep display prediction independent of the receiver's delay and raw observations.
public sealed class FlightPredictionSettings : ObservableObject
{
    private bool _enableBit;
    private bool _skipRepeatedFixes = true, _predictionEnableBit = true, _avoidStaleTargets = true;
    private double _repeatMinSpeedKt = 80, _neuralWeightPercent = 100;
    private double _cruiseSeconds = 10, _approachSeconds = 15, _recoverySeconds = 3, _fadeSeconds = 5;
    private double _approachDistanceNm = 10, _approachHeightFt = 4000;

    private static double Limit(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    public bool EnableBit
    {
        get => _enableBit;
        set => SetProperty(ref _enableBit, value);
    }

    public bool SkipRepeatedFixes
    {
        get => _skipRepeatedFixes;
        set => SetProperty(ref _skipRepeatedFixes, value);
    }

    public double RepeatMinSpeedKt
    {
        get => _repeatMinSpeedKt;
        set => SetProperty(ref _repeatMinSpeedKt, Limit(value, 10, 300, 80));
    }

    public bool PredictionEnableBit
    {
        get => _predictionEnableBit;
        set => SetProperty(ref _predictionEnableBit, value);
    }

    public double CruiseSeconds
    {
        get => _cruiseSeconds;
        set => SetProperty(ref _cruiseSeconds, Limit(value, 0, 30, 10));
    }

    public double ApproachSeconds
    {
        get => _approachSeconds;
        set => SetProperty(ref _approachSeconds, Limit(value, 0, 30, 15));
    }

    public double ApproachDistanceNm
    {
        get => _approachDistanceNm;
        set => SetProperty(ref _approachDistanceNm, Limit(value, 1, 30, 10));
    }

    public double ApproachHeightFt
    {
        get => _approachHeightFt;
        set => SetProperty(ref _approachHeightFt, Limit(value, 500, 10000, 4000));
    }

    public double NeuralWeightPercent
    {
        get => _neuralWeightPercent;
        set => SetProperty(ref _neuralWeightPercent, Limit(value, 0, 100, 100));
    }

    public double RecoverySeconds
    {
        get => _recoverySeconds;
        set => SetProperty(ref _recoverySeconds, Limit(value, 0, 15, 3));
    }

    public double FadeSeconds
    {
        get => _fadeSeconds;
        set => SetProperty(ref _fadeSeconds, Limit(value, 0, 15, 5));
    }

    public bool AvoidStaleTargets
    {
        get => _avoidStaleTargets;
        set => SetProperty(ref _avoidStaleTargets, value);
    }
}
