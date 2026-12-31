using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Win_AirMap.Models;

namespace Win_AirMap.Services;

public sealed class DataRecordingService : IAsyncDisposable
{
    private const string DefaultFolder = @"D:\_codex\Win_AirMap\Data";
    private const int QueueCapacity = 256;
    private const int MaximumBatchSize = 64;
    private readonly Channel<QueueItem> _writeQueue;
    private readonly Task _writerTask;
    private int _pendingWrites;
    private int _disposed;
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    public DataRecordingService()
    {
        _writeQueue = Channel.CreateBounded<QueueItem>(new BoundedChannelOptions(QueueCapacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false
        });
        _writerTask = Task.Factory.StartNew(
            ProcessWriteQueueAsync,
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default).Unwrap();
    }

    public event EventHandler<DataRecordingWriteCompletedEventArgs>? WriteCompleted;
    public int PendingWriteCount => Math.Max(0, Volatile.Read(ref _pendingWrites));

    public bool TryQueuePolling(
        AppSettings settings,
        string source,
        string url,
        ApiFetchResult result,
        DateTime pollTime)
        => !ShouldRecordFr24Raw(settings, source) || TryQueueWrite(
            CreateTarget(settings), "polling", CreatePollingPayload(source, url, result, pollTime));

    public async Task RecordPollingAsync(
        AppSettings settings,
        string source,
        string url,
        ApiFetchResult result,
        DateTime pollTime,
        CancellationToken cancellationToken)
    {
        if (!ShouldRecordFr24Raw(settings, source))
        {
            return;
        }

        await EnqueueAndWaitAsync(CreateTarget(settings), "polling",
            CreatePollingPayload(source, url, result, pollTime), cancellationToken).ConfigureAwait(false);
    }

    public bool TryQueuePollingError(
        AppSettings settings,
        string source,
        IReadOnlyList<string> urls,
        string message,
        int cooldownSeconds,
        DateTime pollTime)
        => !ShouldRecordFr24Raw(settings, source) || TryQueueWrite(
            CreateTarget(settings), "polling",
            CreatePollingErrorPayload(source, urls, message, cooldownSeconds, pollTime));

    public async Task RecordPollingErrorAsync(
        AppSettings settings,
        string source,
        IReadOnlyList<string> urls,
        string message,
        int cooldownSeconds,
        DateTime pollTime,
        CancellationToken cancellationToken)
    {
        if (!ShouldRecordFr24Raw(settings, source))
        {
            return;
        }

        await EnqueueAndWaitAsync(CreateTarget(settings), "polling",
            CreatePollingErrorPayload(source, urls, message, cooldownSeconds, pollTime), cancellationToken)
            .ConfigureAwait(false);
    }

    public bool TryQueueFlightAware(AppSettings settings, AirportScheduleSnapshot snapshot)
        => !settings.DerivedDataRecordingEnableBit || TryQueueWrite(
            CreateTarget(settings), "flightaware", CreateFlightAwarePayload(snapshot));

    public async Task RecordFlightAwareAsync(
        AppSettings settings,
        AirportScheduleSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        if (!settings.DerivedDataRecordingEnableBit)
        {
            return;
        }

        await EnqueueAndWaitAsync(CreateTarget(settings), "flightaware",
            CreateFlightAwarePayload(snapshot), cancellationToken).ConfigureAwait(false);
    }

    public bool TryQueueFlightAwareError(
        AppSettings settings,
        string message,
        int cooldownSeconds,
        DateTime pollTime)
        => !settings.DerivedDataRecordingEnableBit || TryQueueWrite(
            CreateTarget(settings), "flightaware",
            CreateFlightAwareErrorPayload(message, cooldownSeconds, pollTime));

    public async Task RecordFlightAwareErrorAsync(
        AppSettings settings,
        string message,
        int cooldownSeconds,
        DateTime pollTime,
        CancellationToken cancellationToken)
    {
        if (!settings.DerivedDataRecordingEnableBit)
        {
            return;
        }

        await EnqueueAndWaitAsync(CreateTarget(settings), "flightaware",
            CreateFlightAwareErrorPayload(message, cooldownSeconds, pollTime), cancellationToken)
            .ConfigureAwait(false);
    }

    public bool TryQueueDerivedSnapshot(
        AppSettings settings,
        DateTime displayTime,
        IReadOnlyList<RenderedAircraft> aircraft,
        ScheduleFilterStats stats)
        => !settings.DerivedDataRecordingEnableBit || TryQueueWrite(
            CreateTarget(settings), "derived", CreateDerivedPayload(displayTime, aircraft, stats));

    public async Task RecordDerivedSnapshotAsync(
        AppSettings settings,
        DateTime displayTime,
        IReadOnlyList<RenderedAircraft> aircraft,
        ScheduleFilterStats stats,
        CancellationToken cancellationToken)
    {
        if (!settings.DerivedDataRecordingEnableBit)
        {
            return;
        }

        await EnqueueAndWaitAsync(CreateTarget(settings), "derived",
            CreateDerivedPayload(displayTime, aircraft, stats), cancellationToken).ConfigureAwait(false);
    }

    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _writeQueue.Writer.WriteAsync(new FlushQueueItem(completion), cancellationToken)
            .ConfigureAwait(false);
        await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static bool ShouldRecordFr24Raw(AppSettings settings, string source)
        => settings.Fr24RawDataRecordingEnableBit
            && string.Equals(source?.Trim(), "FR24", StringComparison.OrdinalIgnoreCase);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _writeQueue.Writer.TryComplete();
        await _writerTask.ConfigureAwait(false);
    }

    private bool TryQueueWrite(RecordingTarget target, string streamName, object payload)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var item = new WriteQueueItem(target, DateTimeOffset.Now, streamName, payload, null);
        Interlocked.Increment(ref _pendingWrites);
        if (_writeQueue.Writer.TryWrite(item))
        {
            return true;
        }

        Interlocked.Decrement(ref _pendingWrites);
        return false;
    }

    private async Task EnqueueAndWaitAsync(
        RecordingTarget target,
        string streamName,
        object payload,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var item = new WriteQueueItem(target, DateTimeOffset.Now, streamName, payload, completion);
        Interlocked.Increment(ref _pendingWrites);
        try
        {
            await _writeQueue.Writer.WriteAsync(item, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Interlocked.Decrement(ref _pendingWrites);
            throw;
        }

        await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task ProcessWriteQueueAsync()
    {
        var batch = new List<WriteQueueItem>(MaximumBatchSize);
        while (await _writeQueue.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            batch.Clear();
            while (batch.Count < MaximumBatchSize && _writeQueue.Reader.TryRead(out var item))
            {
                if (item is WriteQueueItem writeItem)
                {
                    batch.Add(writeItem);
                    continue;
                }

                await WriteBatchAsync(batch).ConfigureAwait(false);
                batch.Clear();
                ((FlushQueueItem)item).Completion.TrySetResult(true);
            }

            await WriteBatchAsync(batch).ConfigureAwait(false);
        }
    }

    private async Task WriteBatchAsync(List<WriteQueueItem> batch)
    {
        var offset = 0;
        while (offset < batch.Count)
        {
            var archivePath = GetArchivePath(batch[offset]);
            var end = offset + 1;
            while (end < batch.Count && string.Equals(
                       GetArchivePath(batch[end]), archivePath, StringComparison.OrdinalIgnoreCase))
            {
                end++;
            }

            Exception? error = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(archivePath)!);
                var exists = File.Exists(archivePath) && new FileInfo(archivePath).Length > 0;
                await using var output = new FileStream(
                    archivePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 81920, useAsync: true);
                using var archive = new ZipArchive(
                    output, exists ? ZipArchiveMode.Update : ZipArchiveMode.Create, leaveOpen: false);
                for (var index = offset; index < end; index++)
                {
                    var writeItem = batch[index];
                    var entryName = $"{writeItem.StreamName}/{writeItem.EnqueuedAt:yyyyMMdd-HHmmss.fffffff}-{Guid.NewGuid():N}.json";
                    var entry = archive.CreateEntry(entryName, CompressionLevel.SmallestSize);
                    await using var entryStream = entry.Open();
                    await JsonSerializer.SerializeAsync(entryStream, writeItem.Payload, _jsonOptions)
                        .ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                error = ex;
            }

            for (var index = offset; index < end; index++)
            {
                CompleteWrite(batch[index], error);
            }

            offset = end;
        }
    }

    private void CompleteWrite(WriteQueueItem item, Exception? error)
    {
        var pendingWrites = Math.Max(0, Interlocked.Decrement(ref _pendingWrites));
        if (error is null)
        {
            item.Completion?.TrySetResult(true);
        }
        else
        {
            item.Completion?.TrySetException(error);
        }

        try
        {
            WriteCompleted?.Invoke(this,
                new DataRecordingWriteCompletedEventArgs(item.StreamName, pendingWrites, error));
        }
        catch
        {
            // A status subscriber must not stop the background writer.
        }
    }

    private static string GetArchivePath(WriteQueueItem item)
    {
        var intervalTicks = TimeSpan.FromMinutes(item.Target.ArchiveMinutes).Ticks;
        var windowStart = new DateTimeOffset(
            item.EnqueuedAt.Ticks - (item.EnqueuedAt.Ticks % intervalTicks), item.EnqueuedAt.Offset);
        var windowEnd = windowStart.AddMinutes(item.Target.ArchiveMinutes);
        var dayDirectory = Path.Combine(item.Target.Root, windowStart.ToString("yyyyMMdd"));
        return Path.Combine(dayDirectory,
            $"aircraft-recordings-{windowStart:yyyyMMdd-HHmm}-{windowEnd:HHmm}.zip");
    }

    private static RecordingTarget CreateTarget(AppSettings settings)
        => new(
            ResolveFolder(settings.DataRecordingFolder),
            Math.Clamp(settings.DataRecordingArchiveMinutes, 1, 1440));

    private static object CreatePollingPayload(
        string source,
        string url,
        ApiFetchResult result,
        DateTime pollTime)
        => new
        {
            Kind = "polling",
            RecordedAt = DateTimeOffset.Now,
            PollTime = pollTime,
            Source = source,
            Url = url,
            Count = result.Count,
            ParsedCount = result.Updates.Count,
            Updates = result.Updates.Select(ToRecord).ToArray()
        };

    private static object CreatePollingErrorPayload(
        string source,
        IReadOnlyList<string> urls,
        string message,
        int cooldownSeconds,
        DateTime pollTime)
        => new
        {
            Kind = "polling_error",
            RecordedAt = DateTimeOffset.Now,
            PollTime = pollTime,
            Source = source,
            Urls = urls.ToArray(),
            Message = message,
            CooldownSeconds = cooldownSeconds
        };

    private static object CreateFlightAwarePayload(AirportScheduleSnapshot snapshot)
        => new
        {
            Kind = "flightaware",
            RecordedAt = DateTimeOffset.Now,
            SnapshotUpdatedAt = snapshot.UpdatedAt,
            snapshot.IsFromCache,
            snapshot.Message,
            ArrivalCount = snapshot.Arrivals.Count,
            DepartureCount = snapshot.Departures.Count,
            Entries = snapshot.Entries.Select(ToScheduleRecord).ToArray()
        };

    private static object CreateFlightAwareErrorPayload(
        string message,
        int cooldownSeconds,
        DateTime pollTime)
        => new
        {
            Kind = "flightaware_error",
            RecordedAt = DateTimeOffset.Now,
            PollTime = pollTime,
            Message = message,
            CooldownSeconds = cooldownSeconds
        };

    private static object CreateDerivedPayload(
        DateTime displayTime,
        IReadOnlyList<RenderedAircraft> aircraft,
        ScheduleFilterStats stats)
        => new
        {
            Kind = "derived",
            RecordedAt = DateTimeOffset.Now,
            DisplayTime = displayTime,
            AircraftCount = aircraft.Count,
            Stats = stats,
            Aircraft = aircraft.Select(ToRenderedRecord).ToArray()
        };

    private static string ResolveFolder(string folder)
    {
        var path = string.IsNullOrWhiteSpace(folder) ? DefaultFolder : folder.Trim();
        return Path.GetFullPath(path);
    }

    private static object ToRecord(AircraftUpdate update)
    {
        return new
        {
            update.Key,
            update.Source,
            update.Flight,
            update.OriginAirportCode,
            update.DestinationAirportCode,
            update.DivertedToAirportCode,
            update.Reg,
            update.TypeCode,
            update.Category,
            update.IsMilitary,
            update.Squawk,
            update.AltitudeFt,
            update.GroundSpeedKt,
            update.TrackDeg,
            update.VRateFtMin,
            update.Lat,
            update.Lon,
            update.IsGround,
            update.PositionTime,
            update.DataTime
        };
    }

    private static object ToScheduleRecord(AirportScheduleEntry entry)
    {
        return new
        {
            entry.FlightNumber,
            entry.Airline,
            entry.Origin,
            entry.Destination,
            entry.ScheduledTime,
            entry.EstimatedTime,
            entry.ActualTime,
            entry.Status,
            entry.AircraftType,
            Direction = entry.Direction.ToString(),
            entry.SourceUpdatedTime,
            entry.DetailUrl,
            entry.AircraftRegistration,
            entry.AircraftIcaoHex,
            MatchKeys = entry.MatchKeys.ToArray()
        };
    }

    private static object ToRenderedRecord(RenderedAircraft aircraft)
    {
        return new
        {
            aircraft.Key,
            aircraft.ICAO,
            aircraft.Flight,
            aircraft.OriginAirportCode,
            aircraft.DestinationAirportCode,
            aircraft.DivertedToAirportCode,
            aircraft.Reg,
            aircraft.TypeCode,
            aircraft.Category,
            aircraft.IsMilitary,
            aircraft.CompanyText,
            AirlineType = aircraft.AirlineType.ToString(),
            DisplayState = aircraft.DisplayState.ToString(),
            aircraft.DisplayStateText,
            aircraft.DisplayColor,
            aircraft.DisplayOpacity,
            aircraft.IsScheduleMatched,
            aircraft.ScheduleFlightNumber,
            aircraft.ScheduleRouteText,
            aircraft.ScheduleTimeText,
            aircraft.Lat,
            aircraft.Lon,
            Position = new { aircraft.Position.X, aircraft.Position.Y, aircraft.Position.Z },
            aircraft.AltitudeFt,
            aircraft.GroundSpeedKt,
            aircraft.GroundSpeedChangeKt,
            aircraft.TrackDeg,
            aircraft.VRateFtMin,
            aircraft.IsGround,
            aircraft.Label,
            aircraft.DetailsText,
            aircraft.SourceText,
            aircraft.AgeSeconds,
            aircraft.PositionAgeSeconds,
            aircraft.DistanceNm,
            aircraft.PatternKind,
            Track = aircraft.GeoTrackPoints.Select(ToTrackPoint).ToArray(),
            PatternTrack = aircraft.PatternGeoTrackPoints.Select(ToTrackPoint).ToArray()
        };
    }

    private static object ToTrackPoint(RenderedTrackPoint point)
    {
        return new
        {
            point.Lat,
            point.Lon,
            point.AltitudeFt,
            point.IsGround,
            point.VRateFtMin,
            point.Time
        };
    }

    private abstract record QueueItem;

    private sealed record WriteQueueItem(
        RecordingTarget Target,
        DateTimeOffset EnqueuedAt,
        string StreamName,
        object Payload,
        TaskCompletionSource<bool>? Completion) : QueueItem;

    private sealed record FlushQueueItem(TaskCompletionSource<bool> Completion) : QueueItem;

    private sealed record RecordingTarget(string Root, int ArchiveMinutes);
}

public sealed class DataRecordingWriteCompletedEventArgs : EventArgs
{
    public DataRecordingWriteCompletedEventArgs(string streamName, int pendingWrites, Exception? error)
    {
        StreamName = streamName;
        PendingWrites = pendingWrites;
        Error = error;
    }

    public string StreamName { get; }
    public int PendingWrites { get; }
    public Exception? Error { get; }
}
