using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Win_AirMap.Models;
using JapanAircraftClassifier = Win_JapanMap.Aircraft.JapanAircraftClassifier;

namespace Win_AirMap.Services;

public sealed class DataPlaybackService
{
    public static string ResolvePlaybackPath(string path)
    {
        if (!Directory.Exists(path)) return path;

        // Resolve once so that polling, schedule and derived fallback use the same recording.
        var polling = ResolveStreamFile(path, "polling");
        return File.Exists(polling) ? polling : ResolveStreamFile(path, "derived");
    }

    public async Task<IReadOnlyList<DataPollingBatch>> LoadPollingBatchesAsync(
        string path, CancellationToken cancellationToken)
    {
        var batches = new List<DataPollingBatch>();
        await foreach (var batch in StreamPollingBatchesAsync(path, cancellationToken).ConfigureAwait(false))
            batches.Add(batch);
        return batches.OrderBy(batch => batch.PollTime).ToArray();
    }

    public async IAsyncEnumerable<DataPollingBatch> StreamPollingBatchesAsync(
        string path, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var reader = new RecordingRowReader(shareText: false);
        await foreach (var line in ReadRecordLinesAsync(path, "polling", cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line)) continue;
            DataPollingBatch? batch = null;
            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (!string.Equals(GetString(root, "Kind"), "polling", StringComparison.OrdinalIgnoreCase)) continue;
                var pollTime = GetDateTime(root, "PollTime") ?? GetDateTime(root, "RecordedAt");
                if (pollTime is null) continue;
                var source = GetString(root, "Source");
                var updates = GetProperty(root, "Updates") is { ValueKind: JsonValueKind.Array } updateArray
                    ? updateArray.EnumerateArray()
                        .Select(update => reader.ReadUpdate(update, source, pollTime.Value))
                        .Where(update => update is not null)
                        .Cast<AircraftUpdate>()
                        .ToArray()
                    : [];
                batch = new DataPollingBatch(pollTime.Value, source, updates);
            }
            catch (JsonException)
            {
                // Ignore a partially written final record and keep the usable history.
            }
            if (batch is not null) yield return batch;
        }

    }

    public async Task<IReadOnlyList<DataScheduleFrame>> LoadScheduleFramesAsync(
        string path, CancellationToken cancellationToken)
    {
        var frames = new List<DataScheduleFrame>();
        var reader = new RecordingRowReader(shareText: true);
        await foreach (var line in ReadRecordLinesAsync(path, "flightaware", cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (!string.Equals(GetString(root, "Kind"), "flightaware", StringComparison.OrdinalIgnoreCase)) continue;
                var recordedAt = GetDateTime(root, "RecordedAt") ?? GetDateTime(root, "SnapshotUpdatedAt");
                if (recordedAt is null) continue;
                var updatedAt = GetDateTime(root, "SnapshotUpdatedAt") ?? recordedAt.Value;
                var entries = GetProperty(root, "Entries") is { ValueKind: JsonValueKind.Array } entryArray
                    ? entryArray.EnumerateArray().Select(entry => reader.ReadEntry(entry, updatedAt)).ToArray()
                    : [];
                frames.Add(new DataScheduleFrame(recordedAt.Value, new AirportScheduleSnapshot(
                    entries, updatedAt, GetBool(root, "IsFromCache") ?? false, GetString(root, "Message"))));
            }
            catch (JsonException)
            {
                // Ignore a partially written final record and keep the usable history.
            }
        }

        return frames.OrderBy(frame => frame.RecordedAt).ToArray();
    }

    public Task<IReadOnlyList<DataPlaybackFrame>> LoadDerivedFramesAsync(string path, CancellationToken cancellationToken)
        => LoadDerivedFramesAsync(path, null, cancellationToken);

    public async Task<IReadOnlyList<DataPlaybackFrame>> LoadDerivedFramesAsync(
        string path, AppSettings? settings, CancellationToken cancellationToken)
    {
        var filePath = ResolveStreamFile(path, "derived");
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            throw new FileNotFoundException("Recorded aircraft data was not found.", filePath);
        }

        var frames = new List<DataPlaybackFrame>();
        await foreach (var line in ReadRecordLinesAsync(filePath, "derived", cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (!string.Equals(GetString(root, "Kind"), "derived", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var displayTime = GetDateTime(root, "DisplayTime") ?? GetDateTime(root, "RecordedAt") ?? DateTime.Now;
                var aircraft = GetProperty(root, "Aircraft") is { ValueKind: JsonValueKind.Array } aircraftArray
                    ? aircraftArray.EnumerateArray().Select(a => ToRenderedAircraft(a, settings)).Where(a => a is not null).Cast<RenderedAircraft>().ToArray()
                    : [];
                frames.Add(new DataPlaybackFrame(displayTime, aircraft));
            }
            catch (JsonException)
            {
                // Keep playback tolerant of partially written or manually edited log lines.
            }
        }

        return frames
            .OrderBy(frame => frame.DisplayTime)
            .ToArray();
    }

    private static string ResolveStreamFile(string path, string streamName)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "";
        }

        var fullPath = Path.GetFullPath(path.Trim());
        if (File.Exists(fullPath))
        {
            if (string.Equals(Path.GetExtension(fullPath), ".zip", StringComparison.OrdinalIgnoreCase)) return fullPath;
            var expectedName = streamName + ".jsonl";
            if (string.Equals(Path.GetFileName(fullPath), expectedName, StringComparison.OrdinalIgnoreCase)) return fullPath;
            if (string.Equals(Path.GetExtension(fullPath), ".jsonl", StringComparison.OrdinalIgnoreCase))
            {
                var sibling = Path.Combine(Path.GetDirectoryName(fullPath)!, expectedName);
                if (File.Exists(sibling)) return sibling;
            }
            return fullPath;
        }

        if (!Directory.Exists(fullPath))
        {
            return fullPath;
        }

        var fileName = streamName + ".jsonl";
        var direct = Path.Combine(fullPath, fileName);
        if (File.Exists(direct))
        {
            return direct;
        }

        var jsonl = Directory
            .EnumerateFiles(fullPath, fileName, SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(jsonl)) return jsonl;

        return Directory
            .EnumerateFiles(fullPath, "aircraft-recordings-*.zip", SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault() ?? direct;
    }

    private static async IAsyncEnumerable<string> ReadRecordLinesAsync(
        string path,
        string streamName,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var filePath = ResolveStreamFile(path, streamName);
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) yield break;

        if (string.Equals(Path.GetExtension(filePath), ".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var archive = ZipFile.OpenRead(filePath);
            foreach (var entry in archive.Entries
                         .Where(entry => entry.FullName.StartsWith(streamName + "/", StringComparison.OrdinalIgnoreCase)
                             || string.Equals(Path.GetFileName(entry.FullName), streamName + ".jsonl", StringComparison.OrdinalIgnoreCase))
                         .OrderBy(entry => entry.FullName, StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                await using var stream = entry.Open();
                using var reader = new StreamReader(stream);
                if (entry.FullName.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
                {
                    while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
                    {
                        if (!string.IsNullOrWhiteSpace(line)) yield return line;
                    }
                }
                else
                {
                    var json = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(json)) yield return json;
                }
            }
            yield break;
        }

        using var fileStream = File.OpenRead(filePath);
        using var fileReader = new StreamReader(fileStream);
        while (await fileReader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (!string.IsNullOrWhiteSpace(line)) yield return line;
        }
    }

    // One reader per stream. Each board repeats the same flight numbers, airports and match
    // keys, so the in-memory schedule can share identical strings. Streaming updates do not
    // keep a history of values and each row always owns its times and match key order.
    private sealed class RecordingRowReader(bool shareText)
    {
        private readonly Dictionary<string, JsonElement> _fields = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string>? _strings = shareText ? new(StringComparer.Ordinal) : null;

        private void ReadFields(JsonElement element)
        {
            // Read each JSON property name once, preserving the first case-insensitive match.
            _fields.Clear();
            foreach (var field in element.EnumerateObject()) _fields.TryAdd(field.Name, field.Value);
        }

        internal AircraftUpdate? ReadUpdate(JsonElement element, string batchSource, DateTime pollTime)
        {
            ReadFields(element);
            var key = Text("Key");
            if (string.IsNullOrWhiteSpace(key)) return null;
            var dataTime = Time("DataTime") ?? pollTime;
            return new AircraftUpdate
            {
                Key = key,
                Source = FirstNonBlank(Text("Source"), batchSource),
                Flight = Text("Flight"),
                OriginAirportCode = Text("OriginAirportCode"),
                DestinationAirportCode = Text("DestinationAirportCode"),
                DivertedToAirportCode = NullIfBlank(Text("DivertedToAirportCode")),
                Reg = Text("Reg"),
                TypeCode = Text("TypeCode"),
                Category = Text("Category"),
                IsMilitary = Flag("IsMilitary"),
                Squawk = Text("Squawk"),
                AltitudeFt = Number("AltitudeFt"),
                GroundSpeedKt = Number("GroundSpeedKt"),
                TrackDeg = Number("TrackDeg"),
                VRateFtMin = Number("VRateFtMin"),
                Lat = Number("Lat"),
                Lon = Number("Lon"),
                IsGround = Flag("IsGround"),
                PositionTime = Time("PositionTime") ?? dataTime,
                DataTime = dataTime
            };
        }

        internal AirportScheduleEntry ReadEntry(JsonElement element, DateTime snapshotUpdatedAt)
        {
            ReadFields(element);
            var direction = Enum.TryParse<AirportScheduleDirection>(Text("Direction"), true, out var parsedDirection)
                ? parsedDirection : AirportScheduleDirection.Arrival;
            return new AirportScheduleEntry(
                Text("FlightNumber"), Text("Airline"), Text("Origin"), Text("Destination"),
                Time("ScheduledTime"), Time("EstimatedTime"), Time("ActualTime"),
                Text("Status"), Text("AircraftType"), direction, Time("SourceUpdatedTime") ?? snapshotUpdatedAt)
            {
                DetailUrl = Text("DetailUrl"),
                AircraftRegistration = Text("AircraftRegistration"),
                AircraftIcaoHex = Text("AircraftIcaoHex"),
                MatchKeys = MatchKeys()
            };
        }

        private string Text(string name) => Share(StringValue(_fields.GetValueOrDefault(name)));
        private DateTime? Time(string name) => ParseTime(StringValue(_fields.GetValueOrDefault(name)));
        private double? Number(string name) => DoubleValue(_fields.GetValueOrDefault(name));
        private bool? Flag(string name) => BoolValue(_fields.GetValueOrDefault(name));

        private string Share(string value)
        {
            if (_strings is null || value.Length == 0) return value;
            if (_strings.TryGetValue(value, out var existing)) return existing;
            _strings.Add(value);
            return value;
        }

        private string[] MatchKeys()
        {
            if (_fields.GetValueOrDefault("MatchKeys") is not { ValueKind: JsonValueKind.Array } array) return [];
            var keys = new string[array.GetArrayLength()];
            int count = 0;
            foreach (var item in array.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { } key && !string.IsNullOrWhiteSpace(key))
                    keys[count++] = Share(key);
            if (count != keys.Length) Array.Resize(ref keys, count);
            return keys;
        }
    }

    private static string? NullIfBlank(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static RenderedAircraft? ToRenderedAircraft(JsonElement element, AppSettings? settings)
    {
        var key = FirstNonBlank(GetString(element, "Key"), GetString(element, "ICAO"));
        var lat = GetDouble(element, "Lat");
        var lon = GetDouble(element, "Lon");
        if (string.IsNullOrWhiteSpace(key) || lat is null || lon is null)
        {
            return null;
        }

        var isGround = GetBool(element, "IsGround") ?? false;
        var flight = GetString(element, "Flight");
        var icao = FirstNonBlank(GetString(element, "ICAO"), key);
        var companyText = FirstNonBlank(GetString(element, "CompanyText"), BuildCompanyText(flight));
        var registration = GetString(element, "Reg");
        var typeCode = GetString(element, "TypeCode");
        var category = GetString(element, "Category");
        var surface = JapanAircraftClassifier.SurfaceKind(category, typeCode, flight, registration, icao, isGround);
        var vehicle = surface == Win_JapanMap.Aircraft.AircraftObjectClassification.AirportVehicle;
        if (vehicle) isGround = true;
        var preFilter = settings is null ? AircraftVisibilityPreFilterResult.Continue
            : AircraftVisibilityPreFilter.Evaluate(
                new AircraftState { Key = key, ICAO = icao, Flight = flight, Reg = registration, TypeCode = typeCode },
                flight, companyText, typeCode, icao, settings);
        if (preFilter == AircraftVisibilityPreFilterResult.Hide) return null;
        var airlineType = GetEnum(element, "AirlineType", AirlineClassifier.Classify(flight, companyText, isGround));
        var displayState = vehicle ? AircraftDisplayState.Ground : GetEnum(element, "DisplayState", isGround ? AircraftDisplayState.Ground : AircraftDisplayState.UnknownAirborne);
        var profile = AircraftMeshFactory.GetProfile(airlineType, isGround);
        var details = GetString(element, "DetailsText");
        var label = GetString(element, "Label");
        details = string.IsNullOrWhiteSpace(details)
            ? BuildDetailsText(element, displayState)
            : details;
        label = string.IsNullOrWhiteSpace(label)
            ? BuildLabelText(flight, icao, key, details)
            : label;

        return new RenderedAircraft
        {
            Key = key,
            ICAO = icao,
            Flight = flight,
            OriginAirportCode = GetString(element, "OriginAirportCode"),
            DestinationAirportCode = GetString(element, "DestinationAirportCode"),
            DivertedToAirportCode = GetString(element, "DivertedToAirportCode"),
            Reg = registration,
            TypeCode = typeCode,
            Category = category,
            SurfaceKind = surface,
            IsMilitary = GetBool(element, "IsMilitary"),
            CompanyText = companyText,
            AirlineType = airlineType,
            VisualProfile = profile,
            AircraftModelKey = AircraftMeshFactory.GetModelKey(airlineType, isGround),
            IsForceShown = preFilter == AircraftVisibilityPreFilterResult.ForceShow,
            DisplayState = displayState,
            DisplayStateText = GetString(element, "DisplayStateText"),
            DisplayColor = FirstNonBlank(GetString(element, "DisplayColor"), ColorFor(displayState)),
            DisplayOpacity = GetDouble(element, "DisplayOpacity") ?? 1,
            IsPositionEstimated = GetBool(element, "IsPositionEstimated") ?? false,
            AvoidNewTracking = GetBool(element, "AvoidNewTracking") ?? false,
            PositionOpacity = GetDouble(element, "PositionOpacity") ?? 1,
            IsScheduleMatched = GetBool(element, "IsScheduleMatched") ?? false,
            ScheduleFlightNumber = GetString(element, "ScheduleFlightNumber"),
            ScheduleRouteText = GetString(element, "ScheduleRouteText"),
            ScheduleTimeText = GetString(element, "ScheduleTimeText"),
            Lat = lat.Value,
            Lon = lon.Value,
            Position = GetVector3(element, "Position"),
            AltitudeFt = GetDouble(element, "AltitudeFt"),
            GroundSpeedKt = GetDouble(element, "GroundSpeedKt"),
            GroundSpeedChangeKt = GetDouble(element, "GroundSpeedChangeKt"),
            TrackDeg = GetDouble(element, "TrackDeg"),
            VRateFtMin = GetDouble(element, "VRateFtMin"),
            IsGround = isGround,
            Label = label,
            DetailsText = details,
            SourceText = GetString(element, "SourceText"),
            AgeSeconds = GetDouble(element, "AgeSeconds") ?? 0,
            PositionAgeSeconds = GetDouble(element, "PositionAgeSeconds") ?? GetDouble(element, "AgeSeconds") ?? 0,
            DistanceNm = GetDouble(element, "DistanceNm"),
            GeoTrackPoints = GetTrackPoints(element, "Track"),
            PatternGeoTrackPoints = GetTrackPoints(element, "PatternTrack"),
            PatternKind = GetString(element, "PatternKind")
        };
    }

    private static IReadOnlyList<RenderedTrackPoint> GetTrackPoints(JsonElement element, string propertyName)
    {
        if (GetProperty(element, propertyName) is not { ValueKind: JsonValueKind.Array } array)
        {
            return [];
        }

        var points = new List<RenderedTrackPoint>();
        foreach (var item in array.EnumerateArray())
        {
            var lat = GetDouble(item, "Lat");
            var lon = GetDouble(item, "Lon");
            if (lat is null || lon is null)
            {
                continue;
            }

            points.Add(new RenderedTrackPoint(
                lat.Value,
                lon.Value,
                GetDouble(item, "AltitudeFt"),
                GetBool(item, "IsGround") ?? false,
                GetDouble(item, "VRateFtMin"), GetDateTime(item, "Time")));
        }

        return points;
    }

    private static string BuildDetailsText(JsonElement element, AircraftDisplayState displayState)
    {
        var lines = new List<string>();
        AddIfPresent(lines, GetString(element, "Flight"));
        AddIfPresent(lines, GetString(element, "TypeCode"));
        AddIfPresent(lines, GetString(element, "DisplayStateText"));
        AddIfPresent(lines, GetString(element, "ScheduleRouteText"));
        AddIfPresent(lines, GetString(element, "ScheduleTimeText"));
        if (GetBool(element, "IsGround") != true && GetDouble(element, "AltitudeFt") is { } altitude)
        {
            lines.Add($"Alt: {altitude:0} ft");
        }

        if (GetDouble(element, "GroundSpeedKt") is { } speed)
        {
            lines.Add($"Spd: {speed:0} kt");
        }

        if (lines.Count == 0 && displayState != AircraftDisplayState.UnknownAirborne)
        {
            lines.Add(displayState.ToString());
        }

        return string.Join('\n', lines);
    }

    private static string BuildLabelText(string flight, string icao, string key, string details)
    {
        var title = FirstNonBlank(flight, icao, key);
        return string.IsNullOrWhiteSpace(details) ? title : $"{title}\n{details}";
    }

    private static string BuildCompanyText(string flight)
    {
        var prefix = new string((flight ?? "")
            .Trim()
            .ToUpperInvariant()
            .TakeWhile(char.IsAsciiLetter)
            .Take(4)
            .ToArray());
        return prefix;
    }

    private static string ColorFor(AircraftDisplayState state)
    {
        return state switch
        {
            AircraftDisplayState.ArrivalCandidate => "#38d6ff",
            AircraftDisplayState.FinalApproach => "#1ea7ff",
            AircraftDisplayState.LandingRoll => "#22d3c5",
            AircraftDisplayState.DepartureCandidate => "#2ee66b",
            AircraftDisplayState.TakeoffRoll => "#2ee66b",
            AircraftDisplayState.ClimbOut => "#2ee66b",
            AircraftDisplayState.GoAround => "#d85cff",
            AircraftDisplayState.Ground => "#dce6eb",
            AircraftDisplayState.UnknownAirborne => "#9aa3aa",
            _ => "#38d6ff"
        };
    }

    private static void AddIfPresent(List<string> lines, string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            lines.Add(value);
        }
    }

    private static Vector3 GetVector3(JsonElement element, string propertyName)
    {
        if (GetProperty(element, propertyName) is not { ValueKind: JsonValueKind.Object } vector)
        {
            return Vector3.Zero;
        }

        return new Vector3(
            (float)(GetDouble(vector, "X") ?? 0),
            (float)(GetDouble(vector, "Y") ?? 0),
            (float)(GetDouble(vector, "Z") ?? 0));
    }

    private static T GetEnum<T>(JsonElement element, string propertyName, T fallback)
        where T : struct, Enum
    {
        var value = GetString(element, propertyName);
        return Enum.TryParse<T>(value, true, out var parsed) ? parsed : fallback;
    }

    private static string FirstNonBlank(params string[] values)
    {
        return values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "";
    }

    private static JsonElement? GetProperty(JsonElement element, string propertyName)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value;
            }
        }

        return null;
    }

    private static string GetString(JsonElement element, string propertyName)
        => StringValue(GetProperty(element, propertyName) ?? default);

    private static string StringValue(JsonElement property)
    {
        return property.ValueKind switch
        {
            JsonValueKind.String => property.GetString() ?? "",
            JsonValueKind.Number => property.ToString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => ""
        };
    }

    private static double? GetDouble(JsonElement element, string propertyName)
        => DoubleValue(GetProperty(element, propertyName) ?? default);

    private static double? DoubleValue(JsonElement property)
    {
        if (property.ValueKind == JsonValueKind.Number && property.TryGetDouble(out var number))
        {
            return number;
        }

        if (property.ValueKind == JsonValueKind.String
            && double.TryParse(property.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var textNumber))
        {
            return textNumber;
        }

        return null;
    }

    private static bool? GetBool(JsonElement element, string propertyName)
        => BoolValue(GetProperty(element, propertyName) ?? default);

    private static bool? BoolValue(JsonElement property)
    {
        return property.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(property.GetString(), out var value) => value,
            _ => null
        };
    }

    private static DateTime? GetDateTime(JsonElement element, string propertyName)
        => ParseTime(GetString(element, propertyName));

    private static DateTime? ParseTime(string value)
    {
        return DateTime.TryParse(value, null, System.Globalization.DateTimeStyles.RoundtripKind, out var date)
            ? date
            : null;
    }
}

public sealed record DataPlaybackFrame(DateTime DisplayTime, IReadOnlyList<RenderedAircraft> Aircraft);
public sealed record DataPollingBatch(DateTime PollTime, string Source, IReadOnlyList<AircraftUpdate> Updates);
public sealed record DataScheduleFrame(DateTime RecordedAt, AirportScheduleSnapshot Snapshot);
