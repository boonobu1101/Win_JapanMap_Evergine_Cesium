using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Win_AirMap.Services;
using Win_AirMap.Models;
using Win_JapanMap.Services;
using static Win_AirMap.Services.FlightNetwork;

internal static partial class Program
{
    private readonly record struct LandingPair(LandingAnchor Anchor, double Time, double Truth, bool Ground);

    private static void TrainLanding(string cache, string split, string output)
    {
        var paths = AirportTourPlanner.Airports.SelectMany(a => LandingAltitudeProfileCatalog.RunwaysFor(a.Code)
            .SelectMany(r => new[] {
                new RunwayLandingPath(r.First, r.Second, r.WidthMeters, LandingAltitudeProfileCatalog.SlopeFor(a.Code), a.IataCode),
                new RunwayLandingPath(r.Second, r.First, r.WidthMeters, LandingAltitudeProfileCatalog.SlopeFor(a.Code), a.IataCode)
            })).ToArray();
        var settings = new LandingPredictionSettings();
        var train = new List<LandingPair>();
        var test = new List<LandingPair>();
        int polls = 0, archives = 0, fixes = 0, ground = 0, trains = 0, tests = 0;
        var files = Directory.GetFiles(cache, "*.landing").Order(StringComparer.Ordinal)
            .GroupBy(f => Path.GetFileName(f).Split('-')[2]);
        foreach (var day in files)
        {
            bool held = string.CompareOrdinal(day.Key, split) >= 0;
            var pairs = held ? test : train;
            var flights = new Dictionary<string, List<AircraftSample>>();
            foreach (string file in day)
            {
                archives++;
                using var reader = new BinaryReader(File.OpenRead(file));
                polls += reader.ReadInt32();
                while (reader.BaseStream.Position < reader.BaseStream.Length)
                {
                    string key = reader.ReadString();
                    if (!flights.TryGetValue(key, out var samples)) flights[key] = samples = [];
                    var buffer = new LandingFix[reader.ReadInt32()];
                    reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(buffer.AsSpan()));
                    foreach (var (point, onGround) in buffer)
                    {
                        var time = DateTime.UnixEpoch.AddSeconds(point.Time);
                        if (samples.Count > 0 && (time <= samples[^1].PositionTime ||
                            point.Lat == samples[^1].Lat && point.Lon == samples[^1].Lon)) continue;
                        samples.Add(new(time, time, point.Lat, point.Lon, float.IsFinite(point.Alt) ? point.Alt : null,
                            point.Speed, point.Track, null, onGround, "FR24"));
                        fixes++;
                        if (onGround) ground++;
                    }
                }
            }

            foreach (var samples in flights.Values)
            {
                int count = pairs.Count;
                for (int i = 2; i + 1 < samples.Count; ++i)
                {
                    if (samples[i].AltitudeFt > 3500 ||
                        LandingAnchor.Match(samples, i, paths, settings) is not { } anchor) continue;
                    for (int j = i+1; j < samples.Count; j++)
                    {
                        var target = samples[j];
                        double seconds = (target.PositionTime - samples[i].PositionTime).TotalSeconds;
                        if (seconds > settings.MaxSeconds) break;
                        var pos = anchor.Path.Project(target.Lat, target.Lon);
                        double along = pos.AlongNm * 1852;
                        if (pos.AlongNm > anchor.Path.LengthNm || pos.CrossNm > (along >= 0 ? anchor.Path.SurfaceWidthNm : .085)
                            || target.GroundSpeedKt < settings.EndSpeedKt || target.AltitudeFt > samples[i].AltitudeFt + 75
                            || Math.Abs(GeoMath.ShortestAngleDelta(target.TrackDeg ?? 0, anchor.Path.BearingDeg)) > 20) break;
                        if (seconds < 4 || along <= anchor.Along || (along - anchor.Along) / seconds > 135) continue;
                        // A provider ground flag can precede the runway. Only label
                        // subsequent runway observations as ground for the metrics.
                        bool rollout = along >= anchor.Touchdown;
                        if (rollout && !target.IsGround) continue;
                        pairs.Add(new(anchor, seconds, along, rollout));
                    }
                }
                if (pairs.Count != count) { if (held) tests++; else trains++; }
            }
        }
        Console.WriteLine($"archives={archives} days={files.Count()} polls={polls} low fixes={fixes} ground={ground}");
        Console.WriteLine($"train keys={trains} pairs={train.Count}, unseen from {split} keys={tests} pairs={test.Count}");
        Check(train.Count > 0 && test.Count > 0, "Missing landing data");
        Directory.CreateDirectory(output);

        FlightNetwork Fit(string name)
        {
            var random = new Random(20270102);
            float[] weights = Enumerable.Range(0, Count).Select(_ => (random.NextSingle()-.5f)*.4f).ToArray();
            var model = new FlightNetwork(weights);
            var optimizer = new Adam(weights);
            for (int epoch = 0; epoch < 4; ++epoch)
            {
                random.Shuffle(CollectionsMarshal.AsSpan(train));
                foreach (var pair in train) TrainPair(pair, model, optimizer, settings);
                optimizer.Step();
            }
            Check(weights.All(float.IsFinite), "Nonfinite landing model");
            File.WriteAllText(Path.Combine(output, name + ".json"), JsonSerializer.Serialize(weights));
            Console.WriteLine($"{name}: {train.Count} pairs, {train.Count(p => p.Ground)} rollout, " +
                $"{train.Select(p => p.Anchor.Path.AirportCode).Distinct().Count()} airport codes");
            return model;
        }
        var network = Fit("landing-holdout");
        var baseline = new LandingPredictionSettings { NeuralWeightPercent = 0 };
        void Compare(string name, Func<LandingPair, bool> where)
        {
            int n=0, shown=0;
            double hold=0, physics=0, nn=0;
            var errors = new List<double>();
            foreach (var p in test.Where(where))
            {
                var motion = p.Anchor.Predict(network, settings);
                var simple = p.Anchor.Predict(network, baseline);
                // Include the endpoint even if the animation has already ended.
                // Excluding faded forecasts selectively would bias the comparison.
                double error = Math.Abs(motion.At(p.Time).Along - p.Truth);
                errors.Add(error);
                hold += p.Truth - p.Anchor.Along;
                physics += Math.Abs(simple.At(p.Time).Along - p.Truth);
                nn += error;
                n++;
                if (p.Time <= motion.EndTime) shown++;
            }
            errors.Sort();
            if (n > 0) Console.WriteLine($"{name}: n={n} moving={shown}, MAE m hold={hold/n:F1} physics={physics/n:F1} NN={nn/n:F1} p90 NN={errors[9*n/10]:F1}");
        }
        Compare("all", _ => true);
        Compare("approach", p => !p.Ground);
        Compare("approach to roll", p => p.Anchor.Along < 0 && p.Ground);
        Compare("approach to roll >30s", p => p.Anchor.Along < 0 && p.Ground && p.Time > 30);
        Compare("roll to roll", p => p.Anchor.Along >= p.Anchor.Touchdown && p.Ground);
        train.AddRange(test);
        Fit("landing-prediction");
    }

    private static void TrainPair(LandingPair pair, FlightNetwork network, Adam optimizer, LandingPredictionSettings settings)
    {
        Span<float> x = stackalloc float[Inputs], h = stackalloc float[Hidden], y = stackalloc float[Outputs];
        pair.Anchor.Features(x);
        network.Evaluate(x, h, y);
        double error = pair.Anchor.Motion(y, settings).At(pair.Time).Along - pair.Truth;
        // Differentiate the same constrained trajectory used by the renderer.
        // Bounded influence for irregular fix intervals and delayed ground flags.
        Span<float> gradient = stackalloc float[Outputs];
        for (int i = 0; i < Outputs; i++)
        {
            float original = y[i];
            y[i] = original + .001f;
            double hi = pair.Anchor.Motion(y, settings).At(pair.Time).Along;
            y[i] = original - .001f;
            double lo = pair.Anchor.Motion(y, settings).At(pair.Time).Along;
            y[i] = original;
            gradient[i] = (float)(Math.Clamp(error/45, -1, 1) * (hi-lo) / 2);
        }
        optimizer.Accumulate(x, h, gradient);
    }
}
