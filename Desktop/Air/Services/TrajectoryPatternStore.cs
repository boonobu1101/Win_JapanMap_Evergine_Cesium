using System.Globalization;
using System.IO;
using System.Text;
using Win_AirMap.Models;

namespace Win_AirMap.Services;

public sealed class TrajectoryPatternStore
{
    public const int SecondsBeforeTransition = 120;
    public const int SecondsAfterTransition = 120;
    public const int MaxPatternCount = 10;
    private const string AppDataRoot = @"D:\_codex";
    private const double MatchScoreLimit = 3.5;
    private static readonly byte[] CsvHeader = Encoding.UTF8.GetBytes(
        "PatternId,Kind,TrajectoryCount,Second,PointCount,Lat,Lon,AltitudeFt,GroundSpeedKt,VRateFtMin,GroundRatio,UpdatedAt" + Environment.NewLine);

    private readonly object _gate = new();
    private readonly List<TrajectoryPattern> _patterns = [];
    private readonly Dictionary<TrajectoryPattern, RenderedTrackSnapshot> _renderedTracks = [];

    public TrajectoryPatternStore(string? csvPath = null)
    {
        CsvPath = string.IsNullOrWhiteSpace(csvPath) ? BuildDefaultCsvPath() : csvPath;
        Load();
    }

    public string CsvPath { get; }

    public int PatternCount
    {
        get
        {
            lock (_gate)
            {
                return _patterns.Count;
            }
        }
    }

    public void Observe(TrajectoryPatternKind kind, IReadOnlyList<TrajectoryPatternSamplePoint> points)
    {
        if (points.Count < 60)
        {
            return;
        }

        lock (_gate)
        {
            var pattern = FindUpdatePatternNoLock(kind, points)
                ?? CreatePatternNoLock(kind);

            pattern.TrajectoryCount++;
            pattern.UpdatedAt = DateTime.Now;

            // A capture contains up to 241 samples. Keep the first matching point
            // for duplicate seconds, just as the original sequential lookup did.
            var bySecond = new Dictionary<int, TrajectoryPatternPoint>(Math.Max(pattern.Points.Count, points.Count));
            foreach (var existing in pattern.Points) bySecond.TryAdd(existing.Second, existing);
            foreach (var sample in points)
            {
                if (!bySecond.TryGetValue(sample.Second, out var point))
                {
                    point = new TrajectoryPatternPoint
                    {
                        Second = sample.Second,
                        Count = 1,
                        Lat = sample.Lat,
                        Lon = sample.Lon,
                        AltitudeFt = sample.AltitudeFt,
                        GroundSpeedKt = sample.GroundSpeedKt,
                        VRateFtMin = sample.VRateFtMin,
                        GroundRatio = sample.IsGround ? 1.0 : 0.0
                    };
                    bySecond.Add(point.Second, point);
                    pattern.Points.Add(point);
                    continue;
                }

                point.Count++;
                point.Lat = Average(point.Lat, sample.Lat, point.Count);
                point.Lon = Average(point.Lon, sample.Lon, point.Count);
                point.AltitudeFt = AverageNullable(point.AltitudeFt, sample.AltitudeFt, point.Count);
                point.GroundSpeedKt = AverageNullable(point.GroundSpeedKt, sample.GroundSpeedKt, point.Count);
                point.VRateFtMin = AverageNullable(point.VRateFtMin, sample.VRateFtMin, point.Count);
                point.GroundRatio = Average(point.GroundRatio, sample.IsGround ? 1.0 : 0.0, point.Count);
            }

            pattern.PrepareForLookup();
            _renderedTracks.Clear();
            PrunePatternsNoLock();
            SaveNoLock();
        }
    }

    public IReadOnlyList<RenderedTrackPoint> FindBestTrack(
        TrajectoryPatternKind kind,
        double lat,
        double lon,
        double? altitudeFt,
        bool isGround)
    {
        lock (_gate)
        {
            TrajectoryPattern? bestPattern = null;
            var bestScore = double.MaxValue;

            // Each degree of latitude costs at least 60 NM. All other score
            // penalties are nonnegative, so distant patterns cannot match.
            foreach (var pattern in _patterns)
            {
                if (pattern.Kind != kind || lat < pattern.MinLatitude - MatchScoreLimit / 60
                    || lat > pattern.MaxLatitude + MatchScoreLimit / 60) continue;
                foreach (var point in pattern.Points)
                {
                    if (Math.Abs(lat - point.Lat) * 60 > Math.Min(bestScore, MatchScoreLimit)) continue;
                    var score = ScorePoint(point, lat, lon, altitudeFt, isGround);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestPattern = pattern;
                    }
                }
            }

            if (bestPattern is null || bestScore > MatchScoreLimit)
            {
                return [];
            }

            if (_renderedTracks.TryGetValue(bestPattern, out var cached)) return cached;
            var snapshot = new RenderedTrackSnapshot(bestPattern.Points
                .OrderBy(point => point.Second)
                .Select(point => new RenderedTrackPoint(
                    point.Lat,
                    point.Lon,
                    point.AltitudeFt,
                    point.IsGround,
                    point.VRateFtMin))
                );
            _renderedTracks[bestPattern] = snapshot;
            return snapshot;
        }
    }

    private TrajectoryPattern? FindUpdatePatternNoLock(
        TrajectoryPatternKind kind,
        IReadOnlyList<TrajectoryPatternSamplePoint> points)
    {
        TrajectoryPattern? best = null;
        var bestScore = double.MaxValue;

        foreach (var pattern in _patterns.Where(p => p.Kind == kind))
        {
            var score = ScorePattern(pattern, points);
            if (score < bestScore)
            {
                bestScore = score;
                best = pattern;
            }
        }

        return bestScore <= MatchScoreLimit ? best : null;
    }

    private static double ScorePattern(
        TrajectoryPattern pattern,
        IReadOnlyList<TrajectoryPatternSamplePoint> points)
    {
        int[] anchors = [-90, -45, 0, 45, 90];
        var total = 0.0;
        var count = 0;

        foreach (var second in anchors)
        {
            var patternPoint = pattern.Points.FirstOrDefault(p => p.Second == second);
            var samplePoint = points.FirstOrDefault(p => p.Second == second);
            if (patternPoint is null || samplePoint is null)
            {
                continue;
            }

            total += ScorePoint(
                patternPoint,
                samplePoint.Lat,
                samplePoint.Lon,
                samplePoint.AltitudeFt,
                samplePoint.IsGround);
            count++;
        }

        if (count > 0)
        {
            return total / count;
        }

        var transition = points.FirstOrDefault(p => p.Second == 0) ?? points[points.Count / 2];
        var transitionPoint = pattern.Points.FirstOrDefault(p => p.Second == 0)
            ?? pattern.Points.OrderBy(p => Math.Abs(p.Second)).FirstOrDefault();
        return transitionPoint is null
            ? double.MaxValue
            : ScorePoint(transitionPoint, transition.Lat, transition.Lon, transition.AltitudeFt, transition.IsGround);
    }

    private TrajectoryPattern CreatePatternNoLock(TrajectoryPatternKind kind)
    {
        var prefix = kind == TrajectoryPatternKind.Landing ? "L" : "T";
        for (var i = 1; i <= 99; i++)
        {
            var id = $"{prefix}{i:00}";
            if (_patterns.All(p => !string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)))
            {
                var pattern = new TrajectoryPattern
                {
                    Id = id,
                    Kind = kind,
                    UpdatedAt = DateTime.Now
                };
                _patterns.Add(pattern);
                return pattern;
            }
        }

        var fallback = new TrajectoryPattern
        {
            Id = $"{prefix}{Guid.NewGuid():N}"[..8],
            Kind = kind,
            UpdatedAt = DateTime.Now
        };
        _patterns.Add(fallback);
        return fallback;
    }

    private void PrunePatternsNoLock()
    {
        if (_patterns.Count <= MaxPatternCount)
        {
            return;
        }

        var keep = _patterns
            .OrderByDescending(p => p.TrajectoryCount)
            .ThenByDescending(p => p.UpdatedAt)
            .Take(MaxPatternCount)
            .ToHashSet();

        _patterns.RemoveAll(pattern => !keep.Contains(pattern));
    }

    private static double ScorePoint(
        TrajectoryPatternPoint point,
        double lat,
        double lon,
        double? altitudeFt,
        bool isGround)
    {
        var distanceNm = GeoMath.DistanceNm(lat, lon, point.Lat, point.Lon);
        var altitudePenalty = altitudeFt is { } altitude && point.AltitudeFt is { } patternAltitude
            ? Math.Min(2.0, Math.Abs(altitude - patternAltitude) / 3000.0)
            : 0.0;
        var groundPenalty = isGround == point.IsGround ? 0.0 : 0.6;
        return distanceNm + altitudePenalty + groundPenalty;
    }

    private void Load()
    {
        if (string.IsNullOrWhiteSpace(CsvPath) || !File.Exists(CsvPath))
        {
            return;
        }

        try
        {
            foreach (var line in File.ReadLines(CsvPath).Skip(1))
            {
                var columns = line.Split(',');
                if (columns.Length < 12)
                {
                    continue;
                }

                if (!Enum.TryParse<TrajectoryPatternKind>(columns[1], true, out var kind)
                    || !int.TryParse(columns[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var trajectoryCount)
                    || !int.TryParse(columns[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var second)
                    || !int.TryParse(columns[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pointCount)
                    || !double.TryParse(columns[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
                    || !double.TryParse(columns[6], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon)
                    || !double.TryParse(columns[10], NumberStyles.Float, CultureInfo.InvariantCulture, out var groundRatio))
                {
                    continue;
                }

                var id = columns[0].Trim();
                if (id.Length == 0)
                {
                    continue;
                }

                var pattern = _patterns.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
                if (pattern is null)
                {
                    pattern = new TrajectoryPattern
                    {
                        Id = id,
                        Kind = kind,
                        TrajectoryCount = trajectoryCount
                    };
                    _patterns.Add(pattern);
                }

                pattern.TrajectoryCount = Math.Max(pattern.TrajectoryCount, trajectoryCount);
                pattern.UpdatedAt = ParseDate(columns[11]) ?? pattern.UpdatedAt;
                pattern.Points.Add(new TrajectoryPatternPoint
                {
                    Second = second,
                    Count = Math.Max(1, pointCount),
                    Lat = lat,
                    Lon = lon,
                    AltitudeFt = ParseNullableDouble(columns[7]),
                    GroundSpeedKt = ParseNullableDouble(columns[8]),
                    VRateFtMin = ParseNullableDouble(columns[9]),
                    GroundRatio = groundRatio
                });
            }

            foreach (var pattern in _patterns)
            {
                pattern.PrepareForLookup();
            }

            PrunePatternsNoLock();
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private void SaveNoLock()
    {
        if (string.IsNullOrWhiteSpace(CsvPath))
        {
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(CsvPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tempPath = CsvPath + ".tmp";
            using (var file = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                file.Write(CsvHeader);
                foreach (var pattern in _patterns.OrderBy(p => p.Kind).ThenBy(p => p.Id, StringComparer.OrdinalIgnoreCase))
                    file.Write(pattern.CsvRows());
            }

            File.Move(tempPath, CsvPath, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string BuildDefaultCsvPath()
    {
        var root = Directory.Exists(AppDataRoot)
            ? AppDataRoot
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        return Path.Combine(root, "Win_AirMap", "trajectory_patterns.csv");
    }

    private static DateTime? ParseDate(string value)
        => DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed
            : null;

    private static double? ParseNullableDouble(string value)
        => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;

    private static double Average(double current, double sample, int count)
        => current + (sample - current) / count;

    private static double? AverageNullable(double? current, double? sample, int count)
    {
        if (sample is null)
        {
            return current;
        }

        return current is null ? sample : Average(current.Value, sample.Value, count);
    }

    private sealed class TrajectoryPattern
    {
        public string Id { get; init; } = "";
        public TrajectoryPatternKind Kind { get; init; }
        public int TrajectoryCount { get; set; }
        public DateTime UpdatedAt { get; set; } = DateTime.MinValue;
        public List<TrajectoryPatternPoint> Points { get; } = [];
        public double MinLatitude { get; private set; }
        public double MaxLatitude { get; private set; }
        private byte[]? _csvRows;

        public void PrepareForLookup()
        {
            _csvRows = null;
            Points.Sort(static (a, b) => a.Second.CompareTo(b.Second));
            MinLatitude = double.PositiveInfinity;
            MaxLatitude = double.NegativeInfinity;
            foreach (var point in Points)
            {
                MinLatitude = Math.Min(MinLatitude, point.Lat);
                MaxLatitude = Math.Max(MaxLatitude, point.Lat);
            }
        }

        // Save still replaces the whole file atomically. Only the changed pattern
        // needs another pass through the numeric formatter while holding the lock.
        public byte[] CsvRows()
        {
            if (_csvRows is not null) return _csvRows;
            using var buffer = new MemoryStream(Points.Count * 128);
            using (var writer = new StreamWriter(buffer))
            {
                var header = string.Create(CultureInfo.InvariantCulture, $"{Id},{Kind},{TrajectoryCount}");
                var updated = UpdatedAt.ToString("O", CultureInfo.InvariantCulture);
                foreach (var point in Points)
                {
                    writer.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"{header},{point.Second},{point.Count},{point.Lat:0.########},{point.Lon:0.########}," +
                        $"{point.AltitudeFt:0.########},{point.GroundSpeedKt:0.########},{point.VRateFtMin:0.########}," +
                        $"{point.GroundRatio:0.########},{updated}"));
                }
            }
            return _csvRows = buffer.ToArray();
        }
    }

    private sealed class TrajectoryPatternPoint
    {
        public int Second { get; init; }
        public int Count { get; set; }
        public double Lat { get; set; }
        public double Lon { get; set; }
        public double? AltitudeFt { get; set; }
        public double? GroundSpeedKt { get; set; }
        public double? VRateFtMin { get; set; }
        public double GroundRatio { get; set; }
        public bool IsGround => GroundRatio >= 0.5;
    }
}
