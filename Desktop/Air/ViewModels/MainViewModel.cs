using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using HelixToolkit.SharpDX;
using Win_AirMap.Infrastructure;
using Win_AirMap.Models;
using Win_AirMap.Services;
using HxCamera = HelixToolkit.Wpf.SharpDX.Camera;
using HxPerspectiveCamera = HelixToolkit.Wpf.SharpDX.PerspectiveCamera;

namespace Win_AirMap.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    public Func<string, string, string, DateTime, AircraftLabelMetadata?>? LabelMetadataLookup
    {
        get => _repository.LabelMetadataLookup;
        set => _repository.LabelMetadataLookup = value;
    }
    private readonly Dispatcher _dispatcher;
    private readonly AircraftRepository _repository = new();
    private readonly ApiClient _apiClient = new();
    private readonly FlightAwareAirportScheduleProvider _scheduleProvider = new();
    private readonly DataRecordingService _dataRecorder = new();
    private readonly DataPlaybackService _dataPlaybackService = new();
    private readonly MlitRunwayOperationClient _mlitRunwayClient = new();
    private readonly YouTubeChatRelayEventWriter _youTubeChatRelayWriter = new();
    private readonly Dictionary<string, EndpointRuntime> _endpoints = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AircraftDisplayState> _youTubeRelayAircraftStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _youTubeRelayLastEventTimes = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _renderTimer;
    private readonly RelayCommand _startCommand;
    private readonly RelayCommand _stopCommand;
    private readonly RelayCommand _playViewpointsCommand;
    private readonly RelayCommand _playSelectedViewpointColumnCommand;
    private readonly RelayCommand _orbitViewpointsCommand;
    private readonly RelayCommand _orbitTimerViewpointsCommand;
    private readonly RelayCommand _stopViewpointsCommand;
    private readonly RelayCommand _recordWideViewpointCommand;
    private readonly RelayCommand _deleteWideViewpointsCommand;
    private readonly RelayCommand _recordAirportViewpointCommand;
    private readonly RelayCommand _deleteAirportViewpointsCommand;
    private readonly RelayCommand _deleteSelectedViewpointCommand;
    private readonly RelayCommand _browseDataRecordingFolderCommand;
    private readonly RelayCommand _browseDataPlaybackFileCommand;
    private readonly RelayCommand _browseDataPlaybackFolderCommand;
    private readonly RelayCommand _browseRemoteControlSaveFolderCommand;
    private readonly RelayCommand _playDataCommand;
    private readonly RelayCommand _stopDataPlaybackCommand;
    private readonly DispatcherTimer _settingsSaveTimer;
    private readonly SemaphoreSlim _pollGate = new(1, 1);
    private readonly string? _settingsPath;
    private CancellationTokenSource? _pollingCts;
    private CancellationTokenSource? _dataPlaybackCts;
    private Task _playbackTask = Task.CompletedTask;
    private Task[]? _pollingTasks;
    private bool _isRunning;
    private int _aircraftCount;
    private string _statusText = "Stopped";
    private DateTime _lastListUpdate = DateTime.MinValue;
    private bool _isViewpointPlaying;
    private bool _areViewpointControlsReady;
    private int _viewpointPlaybackGeneration;
    private bool _isUpdatingViewpointSelection;
    private string _selectedViewpointOption = "Manual";
    private int _selectedSharedViewpointIndex = -1;
    private volatile AirportScheduleSnapshot _scheduleSnapshot = AirportScheduleSnapshot.Empty;
    private volatile AirportScheduleSnapshot _playbackScheduleSnapshot = AirportScheduleSnapshot.Empty;
    private volatile IReadOnlyList<string> _upcomingScheduleAircraft = [];
    private ScheduleFilterStats _lastScheduleStats = ScheduleFilterStats.Empty;
    private DateTime _flightAwareLastPoll = DateTime.MinValue;
    private DateTime _flightAwareNextPoll = DateTime.MinValue;
    private int _flightAwareFailCount;
    private DateTime _lastDataRecordingSnapshot = DateTime.MinValue;
    private string _dataRecordingStatus = "off";
    private bool _isDataPlaying;
    private string _dataPlaybackStatus = "stopped";
    private DateTime? _dataPlaybackTime;
    private string _remoteControlStatus = "not started";
    private string _mlitRunwayCameraStatus = "off";
    private string _youTubeChatCameraStatus = "off";
    private bool _youTubeRelayHasAircraftBaseline;
    private string _lastYouTubeRelayRunwayKey = "";

    public MainViewModel(Dispatcher dispatcher)
        : this(dispatcher, AppSettingsStore.Load(), AppSettingsStore.DefaultSettingsPath)
    {
    }

    public MainViewModel(Dispatcher dispatcher, string settingsPath, bool generateLocalTrackPoints = true)
        : this(dispatcher, AppSettingsStore.Load(settingsPath), settingsPath, generateLocalTrackPoints)
    {
    }

    internal MainViewModel(Dispatcher dispatcher, AppSettings settings, string? settingsPath, bool generateLocalTrackPoints = true)
    {
        _dispatcher = dispatcher;
        _repository.GenerateLocalTrackPoints = generateLocalTrackPoints;
        Settings = settings;
        _settingsPath = settingsPath;
        EffectsManager = new DefaultEffectsManager();
        Camera = new HxPerspectiveCamera
        {
            Position = new Point3D(-46_000, 32_000, -50_000),
            LookDirection = new Vector3D(46_000, -28_000, 50_000),
            UpDirection = new Vector3D(0, 1, 0),
            NearPlaneDistance = 5,
            FarPlaneDistance = 500_000
        };

        SourceStatuses.Add(new SourceStatus("FI"));
        SourceStatuses.Add(new SourceStatus("LOL"));
        SourceStatuses.Add(new SourceStatus("OS"));
        SourceStatuses.Add(new SourceStatus("ONE"));
        SourceStatuses.Add(new SourceStatus("FR24"));
        SourceStatuses.Add(new SourceStatus("FA"));

        foreach (var status in SourceStatuses)
        {
            _endpoints[status.Name] = new EndpointRuntime(status.Name);
        }

        _startCommand = new RelayCommand(Start, () => !IsRunning && !IsDataPlaying);
        _stopCommand = new RelayCommand(() => _ = StopAsync(), () => IsRunning);
        _playViewpointsCommand = new RelayCommand(StartViewpointPlayback, CanPlayViewpoints);
        _playSelectedViewpointColumnCommand = new RelayCommand(StartSelectedViewpointColumnPlayback, CanPlaySelectedViewpointColumn);
        _orbitViewpointsCommand = new RelayCommand(StartViewpointOrbit360, CanPlayViewpointOrbit360);
        _orbitTimerViewpointsCommand = new RelayCommand(StartViewpointOrbit360Timer, CanPlayViewpointOrbit360Timer);
        _stopViewpointsCommand = new RelayCommand(StopViewpointPlayback, () => IsViewpointPlaying);
        _recordWideViewpointCommand = new RelayCommand(() => RequestViewpointAction(ViewpointActionKind.Record, ViewpointTarget.Wide), CanRecordWideViewpoint);
        _deleteWideViewpointsCommand = new RelayCommand(() => RequestViewpointAction(ViewpointActionKind.Delete, ViewpointTarget.Wide), CanDeleteWideViewpoints);
        _recordAirportViewpointCommand = new RelayCommand(() => RequestViewpointAction(ViewpointActionKind.Record, ViewpointTarget.Airport), CanRecordAirportViewpoint);
        _deleteAirportViewpointsCommand = new RelayCommand(() => RequestViewpointAction(ViewpointActionKind.Delete, ViewpointTarget.Airport), CanDeleteAirportViewpoints);
        _deleteSelectedViewpointCommand = new RelayCommand(DeleteSelectedViewpoint, CanDeleteSelectedViewpoint);
        _browseDataRecordingFolderCommand = new RelayCommand(() => DataRecordingFolderBrowseRequested?.Invoke(this, EventArgs.Empty));
        _browseDataPlaybackFileCommand = new RelayCommand(() => DataPlaybackFileBrowseRequested?.Invoke(this, EventArgs.Empty));
        _browseDataPlaybackFolderCommand = new RelayCommand(() => DataPlaybackFolderBrowseRequested?.Invoke(this, EventArgs.Empty));
        _browseRemoteControlSaveFolderCommand = new RelayCommand(() => RemoteControlSaveFolderBrowseRequested?.Invoke(this, EventArgs.Empty));
        _playDataCommand = new RelayCommand(() =>
        {
            if (!IsDataPlaying) _playbackTask = StartDataPlaybackAsync();
        }, () => !IsDataPlaying);
        _stopDataPlaybackCommand = new RelayCommand(StopDataPlayback, () => IsDataPlaying);
        Settings.PropertyChanged += SettingsOnPropertyChanged;
        _dataRecorder.WriteCompleted += DataRecorderOnWriteCompleted;

        _settingsSaveTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(750)
        };
        Settings.FlightPrediction.PropertyChanged += (_, _) => QueueSettingsSave();
        Settings.LandingPrediction.PropertyChanged += (_, _) => QueueSettingsSave();
        _settingsSaveTimer.Tick += (_, _) =>
        {
            _settingsSaveTimer.Stop();
            SaveSettings();
        };

        _renderTimer = new DispatcherTimer(DispatcherPriority.Render, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _renderTimer.Tick += (_, _) => UpdateRenderedFrame();

        RefreshViewpointUi();
        ConfigureDisabledStatuses();
    }

    public AppSettings Settings { get; }
    public ObservableCollection<SourceStatus> SourceStatuses { get; } = [];
    public event Action<string, DateTime, IReadOnlyList<AircraftUpdate>>? AircraftUpdatesReceived;
    public event Action<string, DateTime, IReadOnlyList<AircraftUpdate>>? DiagnosticPollingReceived;
    public ObservableCollection<RenderedAircraft> AircraftRows { get; } = [];
    public ObservableCollection<string> WideViewpointDescriptions { get; } = [];
    public ObservableCollection<string> AirportViewpointDescriptions { get; } = [];
    public ObservableCollection<string> SharedViewpointDescriptions { get; } = [];
    public ObservableCollection<ViewpointGridRow> ViewpointGridRows { get; } = [];
    public ObservableCollection<string> ViewpointSelectionOptions { get; } = ["Manual"];
    public ObservableCollection<string> Orbit360ViewpointSelectionOptions { get; } = [];
    public IReadOnlyList<int> TrailRetentionOptions { get; } = [30, 60, 90, 120, 240, 300];
    public IReadOnlyList<UnmatchedAirborneMode> UnmatchedAirborneModes { get; } =
        [UnmatchedAirborneMode.Hide, UnmatchedAirborneMode.DimGray, UnmatchedAirborneMode.Normal];

    internal string DestinationName(RenderedAircraft plane)
    {
        var code = string.IsNullOrWhiteSpace(plane.DivertedToAirportCode)
            ? plane.DestinationAirportCode : plane.DivertedToAirportCode;
        if (!string.IsNullOrWhiteSpace(code)) return _repository.AirportDisplayName(code);
        // Older recordings can have the route label without separate airport codes.
        int arrow = plane.ScheduleRouteText.LastIndexOf('→');
        return arrow < 0 ? "" : plane.ScheduleRouteText[(arrow+1)..].Trim();
    }

    public void SetReferenceAirports(IEnumerable<AirportReference> airports)
        => _repository.SetReferenceAirports(airports);

    public void SetFlightAwareAirportCodes(IEnumerable<string> airportCodes)
        => _scheduleProvider.SetAirportCodes(airportCodes);

    public Task<int> PrepareUpcomingScheduleCandidatesAsync(string[] aircraftKeys)
    {
        _upcomingScheduleAircraft = aircraftKeys;
        if (aircraftKeys.Length == 0 || !Settings.EnableFlightAwareScheduleFilter)
            return Task.FromResult(0);

        var playback = IsDataPlaying;
        return Task.Run(() => ReferenceEquals(_upcomingScheduleAircraft, aircraftKeys)
            ? _repository.PrepareScheduleCandidates(
                playback ? _playbackScheduleSnapshot : _scheduleSnapshot, aircraftKeys)
            : 0);
    }

    public void ClearUpcomingScheduleAircraft() => _upcomingScheduleAircraft = [];

    public IReadOnlyList<AirlineStyleMarkMode> AirlineStyleMarkModes { get; } =
        [AirlineStyleMarkMode.None, AirlineStyleMarkMode.FloatingLabel, AirlineStyleMarkMode.TailOnly, AirlineStyleMarkMode.FuselageSide, AirlineStyleMarkMode.TailAndFuselage];
    public IReadOnlyList<MapSettingOption> CesiumMapModeOptions { get; } =
    [
        new(CesiumMapSettings.DefaultMode, "既存地図"),
        new(CesiumMapSettings.Japan3DMode, "Japan 3D Buildings"),
        new(CesiumMapSettings.OsmBuildingsMode, "OSM Buildings + Bing Aerial"),
        new(CesiumMapSettings.PlateauUrlMode, "PLATEAU URL"),
        new(CesiumMapSettings.FlatBackgroundMode, "背景画像モード")
    ];
    public IReadOnlyList<MapSettingOption> CameraPresetOptions { get; } =
    [
        new(CameraPreset.C1, "C1"),
        new(CameraPreset.HanedaWide, "羽田空港 広域"),
        new(CameraPreset.HanedaTerminal3, "羽田 第3ターミナル"),
        new(CameraPreset.TokyoWide, "東京 広域"),
        new(CameraPreset.TokyoStation, "東京駅"),
        new(CameraPreset.Shinjuku, "新宿"),
        new(CameraPreset.Shibuya, "渋谷"),
        new(CameraPreset.Yokohama, "横浜"),
        new(CameraPreset.Nagoya, "名古屋"),
        new(CameraPreset.Osaka, "大阪"),
        new(CameraPreset.Kyoto, "京都")
    ];
    public IEffectsManager EffectsManager { get; }
    public HxCamera Camera { get; }
    public RelayCommand StartCommand => _startCommand;
    public RelayCommand StopCommand => _stopCommand;
    public RelayCommand PlayViewpointsCommand => _playViewpointsCommand;
    public RelayCommand PlaySelectedViewpointColumnCommand => _playSelectedViewpointColumnCommand;
    public RelayCommand OrbitViewpointsCommand => _orbitViewpointsCommand;
    public RelayCommand OrbitTimerViewpointsCommand => _orbitTimerViewpointsCommand;
    public RelayCommand StopViewpointsCommand => _stopViewpointsCommand;
    public RelayCommand RecordWideViewpointCommand => _recordWideViewpointCommand;
    public RelayCommand DeleteWideViewpointsCommand => _deleteWideViewpointsCommand;
    public RelayCommand RecordAirportViewpointCommand => _recordAirportViewpointCommand;
    public RelayCommand DeleteAirportViewpointsCommand => _deleteAirportViewpointsCommand;
    public RelayCommand DeleteSelectedViewpointCommand => _deleteSelectedViewpointCommand;
    public RelayCommand BrowseDataRecordingFolderCommand => _browseDataRecordingFolderCommand;
    public RelayCommand BrowseDataPlaybackFileCommand => _browseDataPlaybackFileCommand;
    public RelayCommand BrowseDataPlaybackFolderCommand => _browseDataPlaybackFolderCommand;
    public RelayCommand BrowseRemoteControlSaveFolderCommand => _browseRemoteControlSaveFolderCommand;
    public RelayCommand PlayDataCommand => _playDataCommand;
    public RelayCommand StopDataPlaybackCommand => _stopDataPlaybackCommand;

    public event EventHandler<IReadOnlyList<RenderedAircraft>>? RenderedAircraftUpdated;
    public event EventHandler? StaticSceneChanged;
    public event EventHandler? TrailsResetRequested;
    public event EventHandler<ViewpointActionRequest>? ViewpointActionRequested;
    public event EventHandler? DataRecordingFolderBrowseRequested;
    public event EventHandler? DataPlaybackFileBrowseRequested;
    public event EventHandler? DataPlaybackFolderBrowseRequested;
    public event EventHandler? RemoteControlSaveFolderBrowseRequested;

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (SetProperty(ref _isRunning, value))
            {
                _startCommand.RaiseCanExecuteChanged();
                _stopCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public int AircraftCount
    {
        get => _aircraftCount;
        private set => SetProperty(ref _aircraftCount, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string DataRecordingStatus
    {
        get => _dataRecordingStatus;
        private set => SetProperty(ref _dataRecordingStatus, value);
    }

    public bool IsDataPlaying
    {
        get => _isDataPlaying;
        private set
        {
            if (SetProperty(ref _isDataPlaying, value))
            {
                _startCommand.RaiseCanExecuteChanged();
                _playDataCommand.RaiseCanExecuteChanged();
                _stopDataPlaybackCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string DataPlaybackStatus
    {
        get => _dataPlaybackStatus;
        private set => SetProperty(ref _dataPlaybackStatus, value);
    }

    public DateTime? DataPlaybackTime
    {
        get => _dataPlaybackTime;
        private set => SetProperty(ref _dataPlaybackTime, value);
    }

    public string RemoteControlStatus
    {
        get => _remoteControlStatus;
        private set => SetProperty(ref _remoteControlStatus, value);
    }

    public string MlitRunwayCameraStatus
    {
        get => _mlitRunwayCameraStatus;
        private set => SetProperty(ref _mlitRunwayCameraStatus, value);
    }

    public string YouTubeChatCameraStatus
    {
        get => _youTubeChatCameraStatus;
        private set => SetProperty(ref _youTubeChatCameraStatus, value);
    }

    public bool IsViewpointPlaying
    {
        get => _isViewpointPlaying;
        private set
        {
            if (SetProperty(ref _isViewpointPlaying, value))
            {
                UpdateViewpointCommandStates();
            }
        }
    }

    public bool AreViewpointControlsReady
    {
        get => _areViewpointControlsReady;
        private set
        {
            if (SetProperty(ref _areViewpointControlsReady, value))
            {
                UpdateViewpointCommandStates();
            }
        }
    }

    public int WideViewpointCount => ViewpointGrid.CountRecorded(Settings.WideViewpoints);
    public int AirportViewpointCount => ViewpointGrid.CountRecorded(Settings.AirportViewpoints);
    public int SharedViewpointCount => ViewpointGrid.SlotCount;

    public int SelectedSharedViewpointIndex
    {
        get => _selectedSharedViewpointIndex;
        set
        {
            if (SetProperty(ref _selectedSharedViewpointIndex, value))
            {
                if (!_isUpdatingViewpointSelection && ViewpointGrid.IsValidIndex(value))
                {
                    SetSelectedViewpointOption(ViewpointGrid.GetLabel(value));
                }

                _deleteSelectedViewpointCommand.RaiseCanExecuteChanged();
                _playSelectedViewpointColumnCommand.RaiseCanExecuteChanged();
                _orbitTimerViewpointsCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string SelectedViewpointOption
    {
        get => _selectedViewpointOption;
        set
        {
            if (!SetProperty(ref _selectedViewpointOption, value))
            {
                return;
            }

            if (_isUpdatingViewpointSelection || string.Equals(value, "Manual", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var index = GetViewpointIndex(value);
            if (index >= 0)
            {
                SelectedSharedViewpointIndex = index;
                ViewpointActionRequested?.Invoke(this, new ViewpointActionRequest(ViewpointActionKind.Select, ViewpointIndex: index));
            }
        }
    }

    public void SetViewpointControlsReady(bool ready)
    {
        AreViewpointControlsReady = ready;
    }

    public void SetManualViewpointSelection()
    {
        SetSelectedViewpointOption("Manual");
    }

    public void SetSelectedViewpointByIndex(int index)
    {
        if (!ViewpointGrid.IsValidIndex(index))
        {
            SetManualViewpointSelection();
            return;
        }

        SelectedSharedViewpointIndex = index;
        SetSelectedViewpointOption(ViewpointGrid.GetLabel(index));
    }

    public void Start()
    {
        // The caller awaits StopAsync before reusing the aircraft repository.
        if (IsRunning || IsDataPlaying)
        {
            return;
        }

        _pollingCts = new CancellationTokenSource();
        IsRunning = true;
        StatusText = "Running";
        DataRecordingStatus = BuildDataRecordingModeStatus(running: true);
        ConfigureDisabledStatuses();
        _renderTimer.Start();
        var cancellationToken = _pollingCts.Token;
        _pollingTasks = BuildEndpointDefinitions()
            .Select(definition => Task.Run(() => PollEndpointLoopAsync(definition.Name, cancellationToken), cancellationToken))
            .Append(Task.Run(() => PollFlightAwareLoopAsync(cancellationToken), cancellationToken))
            .Append(Task.Run(() => MonitorMlitRunwayCameraLoopAsync(cancellationToken), cancellationToken))
            .ToArray();
    }

    public void SaveSettings()
    {
        try
        {
            AppSettingsStore.Save(Settings, _settingsPath);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public async Task StopAsync()
    {
        if (IsDataPlaying)
        {
            // Cancellation alone does not drain the current MergeRange or snapshot.
            StopDataPlayback();
            await _playbackTask.ConfigureAwait(true);
            return;
        }
        await StopLiveAsync().ConfigureAwait(true);
    }

    private async Task StopLiveAsync()
    {
        if (!IsRunning)
        {
            await FlushDataRecordingAsync().ConfigureAwait(true);
            return;
        }

        var cts = _pollingCts;
        _pollingCts = null;
        cts?.Cancel();
        _renderTimer.Stop();

        try
        {
            if (_pollingTasks is not null)
            {
                await Task.WhenAll(_pollingTasks).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            await FlushDataRecordingAsync().ConfigureAwait(true);
            cts?.Dispose();
            _pollingTasks = null;
            IsRunning = false;
            _repository.ClearTrailHistory();
            TrailsResetRequested?.Invoke(this, EventArgs.Empty);
            StatusText = "Stopped";
            UpdateStatusCountdowns(DateTime.Now);
        }
    }

    private async Task StartDataPlaybackAsync()
    {
        var path = string.IsNullOrWhiteSpace(Settings.DataPlaybackFile)
            ? Settings.DataRecordingFolder
            : Settings.DataPlaybackFile;
        _dataPlaybackCts = new CancellationTokenSource();
        var cancellationToken = _dataPlaybackCts.Token;
        IsDataPlaying = true;
        DataPlaybackStatus = "loading";

        try
        {
            if (IsRunning)
                await StopLiveAsync().ConfigureAwait(true);
            else
                TrailsResetRequested?.Invoke(this, EventArgs.Empty);

            cancellationToken.ThrowIfCancellationRequested();
            path = DataPlaybackService.ResolvePlaybackPath(path);
            await using var pollingBatches = _dataPlaybackService
                .StreamPollingBatchesAsync(path, cancellationToken)
                .GetAsyncEnumerator(cancellationToken);
            if (await pollingBatches.MoveNextAsync())
            {
                // Playback is forward-only. Dequeue consumed boards so their flight
                // indexes can be collected as soon as the next board takes over.
                var scheduleFrames = new Queue<DataScheduleFrame>(await _dataPlaybackService
                    .LoadScheduleFramesAsync(path, cancellationToken).ConfigureAwait(true));
                await PlayPollingHistoryAsync(
                    pollingBatches.Current, pollingBatches, scheduleFrames, cancellationToken).ConfigureAwait(true);
                return;
            }

            // Recordings made before raw polling playback was introduced only
            // contain derived frames. Keep those files usable as a legacy path.
            var frames = new Queue<DataPlaybackFrame>(await _dataPlaybackService
                .LoadDerivedFramesAsync(path, Settings, cancellationToken).ConfigureAwait(true));
            if (frames.Count == 0)
            {
                DataPlaybackStatus = "no polling or derived frames";
                return;
            }
            await PlayDerivedHistoryAsync(frames, cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            DataPlaybackStatus = "stopped";
        }
        catch (Exception ex)
        {
            DataPlaybackStatus = "ERR " + ex.Message;
        }
        finally
        {
            _dataPlaybackCts?.Dispose();
            _dataPlaybackCts = null;
            _playbackScheduleSnapshot = AirportScheduleSnapshot.Empty;
            _lastScheduleStats = ScheduleFilterStats.Empty;
            ClearUpcomingScheduleAircraft();
            _repository.Clear();
            // Both raw and legacy playback finish here, including DataStop and errors.
            // Publish an empty frame before the next source can start. Otherwise
            // the last recorded ages would remain frozen in the Orbit candidates.
            if (_dispatcher.CheckAccess()) ClearPlaybackFrame();
            else await _dispatcher.InvokeAsync(ClearPlaybackFrame);
        }
    }

    private void ClearPlaybackFrame()
    {
        DataPlaybackTime = null;
        AircraftRows.Clear();
        AircraftCount = 0;
        IsDataPlaying = false;
        RenderedAircraftUpdated?.Invoke(this, []);
    }

    private async Task PlayPollingHistoryAsync(
        DataPollingBatch firstBatch,
        IAsyncEnumerator<DataPollingBatch> batches,
        Queue<DataScheduleFrame> scheduleFrames,
        CancellationToken cancellationToken)
    {
        const double framesPerSecond = 30;
        var frameDelay = TimeSpan.FromSeconds(1 / framesPerSecond);
        var virtualTime = firstBatch.PollTime;
        var nextBatch = firstBatch;
        var hasNextBatch = true;
        var batchCount = 0;
        var frameCount = 0;
        var playbackSchedule = AirportScheduleSnapshot.Empty;
        _repository.Clear();

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            while (hasNextBatch && nextBatch.PollTime <= virtualTime)
            {
                await Task.Run(() => _repository.MergeRange(nextBatch.Updates, Settings, nextBatch.PollTime), cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                AircraftUpdatesReceived?.Invoke(nextBatch.Source, DateTime.Now, nextBatch.Updates);
                batchCount++;
                hasNextBatch = await Task.Run(async () => await batches.MoveNextAsync(), cancellationToken);
                if (hasNextBatch) nextBatch = batches.Current;
            }
            var previousSchedule = playbackSchedule;
            while (scheduleFrames.TryPeek(out var nextSchedule) && nextSchedule.RecordedAt <= virtualTime)
            {
                playbackSchedule = scheduleFrames.Dequeue().Snapshot;
            }
            if (!ReferenceEquals(previousSchedule, playbackSchedule) && playbackSchedule.HasEntries)
            {
                await Task.Run(() =>
                {
                    _ = playbackSchedule.Index;
                    if (Settings.EnableFlightAwareScheduleFilter)
                        _repository.PrepareScheduleCandidates(playbackSchedule, _upcomingScheduleAircraft);
                }, cancellationToken).ConfigureAwait(true);
                cancellationToken.ThrowIfCancellationRequested();
            }
            _playbackScheduleSnapshot = playbackSchedule;

            var (aircraft, filterStats) = await Task.Run(() =>
            {
                var snapshot = _repository.BuildRenderedSnapshot(Settings, virtualTime, playbackSchedule, out var stats);
                return (snapshot, stats);
            }, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            _lastScheduleStats = filterStats;
            ApplyDataPlaybackFrame(new DataPlaybackFrame(virtualTime, aircraft), updateList: frameCount % 15 == 0);
            frameCount++;
            if (frameCount % 8 == 1)
                DataPlaybackStatus = $"live replay {batchCount} polls {virtualTime:HH:mm:ss.fff}";

            if (!hasNextBatch) break;
            await Task.Delay(frameDelay, cancellationToken).ConfigureAwait(true);
            var playbackSpeed = Math.Clamp(Settings.DataPlaybackSpeed, 0.1, 20);
            virtualTime = virtualTime.AddSeconds(playbackSpeed / framesPerSecond);
        }

        DataPlaybackStatus = $"complete {batchCount} polls {frameCount} frames";
    }

    private async Task PlayDerivedHistoryAsync(
        Queue<DataPlaybackFrame> frames,
        CancellationToken cancellationToken)
    {
        var frameCount = frames.Count;
        DataPlaybackStatus = $"legacy playback 1/{frameCount}";
        var trails = new Dictionary<string, List<RenderedTrackPoint>>();
        var previousTime = DateTime.MinValue;
        for (var i = 0; i < frameCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var frame = frames.Dequeue();
            if (i > 0)
            {
                var deltaSeconds = Math.Max(0, (frame.DisplayTime - previousTime).TotalSeconds);
                var playbackSpeed = Math.Clamp(Settings.DataPlaybackSpeed, 0.1, 20);
                var delay = TimeSpan.FromSeconds(Math.Min(60, deltaSeconds / playbackSpeed));
                if (delay > TimeSpan.Zero) await Task.Delay(delay, cancellationToken).ConfigureAwait(true);
            }

            previousTime = frame.DisplayTime;
            var cutoff = frame.DisplayTime.AddSeconds(-90);
            foreach (var key in trails.Keys.ToArray())
            {
                trails[key].RemoveAll(point => point.Time < cutoff);
                if (trails[key].Count == 0) trails.Remove(key);
            }
            foreach (var aircraft in frame.Aircraft)
            {
                if (aircraft.GeoTrackPoints.Any(point => point.Time.HasValue))
                {
                    aircraft.GeoTrackPoints = aircraft.GeoTrackPoints.Where(point => point.Time >= cutoff && point.Time <= frame.DisplayTime).ToArray();
                    continue;
                }
                if (!trails.TryGetValue(aircraft.Key, out var trail)) trails[aircraft.Key] = trail = [];
                if (trail.Count == 0 || frame.DisplayTime - trail[^1].Time >= TimeSpan.FromSeconds(1))
                    trail.Add(new RenderedTrackPoint(aircraft.Lat, aircraft.Lon, aircraft.AltitudeFt, aircraft.IsGround, aircraft.VRateFtMin, frame.DisplayTime));
                aircraft.GeoTrackPoints = trail.ToArray();
            }
            ApplyDataPlaybackFrame(frame);
            DataPlaybackStatus = $"legacy playback {i + 1}/{frameCount} {frame.DisplayTime:HH:mm:ss}";
        }

        DataPlaybackStatus = $"complete legacy {frameCount} frames";
    }

    private void StopDataPlayback()
    {
        _dataPlaybackCts?.Cancel();
    }

    private void ApplyDataPlaybackFrame(DataPlaybackFrame frame, bool updateList = true)
    {
        var source = _dataPlaybackCts;
        void Apply()
        {
            if (source == null || source != _dataPlaybackCts || source.IsCancellationRequested) return;
            AircraftCount = frame.Aircraft.Count;
            var time = frame.DisplayTime;
            DataPlaybackTime = time.AddTicks(-(time.Ticks % TimeSpan.TicksPerSecond));
            RenderedAircraftUpdated?.Invoke(this, frame.Aircraft);
            if (!updateList) return;
            AircraftRows.Clear();
            foreach (var aircraft in frame.Aircraft.Take(200))
            {
                AircraftRows.Add(aircraft);
            }
        }

        if (_dispatcher.CheckAccess())
        {
            Apply();
        }
        else
        {
            _dispatcher.BeginInvoke(Apply);
        }
    }

    private void StartViewpointPlayback()
    {
        if (IsViewpointPlaying || !HasAnyViewpoints())
        {
            return;
        }

        IsViewpointPlaying = true;
        ViewpointActionRequested?.Invoke(this, new ViewpointActionRequest(ViewpointActionKind.Play));
    }

    private void StartSelectedViewpointColumnPlayback()
    {
        if (IsViewpointPlaying || !CanPlaySelectedViewpointColumn())
        {
            return;
        }

        if (!TryGetSelectedViewpointBasePosition(out var basePosition))
        {
            return;
        }

        IsViewpointPlaying = true;
        ViewpointActionRequested?.Invoke(
            this,
            new ViewpointActionRequest(
                ViewpointActionKind.PlayColumn,
                ViewpointIndex: basePosition));
    }

    private void StartViewpointOrbit360()
    {
        if (IsViewpointPlaying || !CanPlayViewpointOrbit360())
        {
            return;
        }

        if (!TryGetOrbit360ViewpointIndex(out var index))
        {
            return;
        }

        IsViewpointPlaying = true;
        ViewpointActionRequested?.Invoke(
            this,
            new ViewpointActionRequest(
                ViewpointActionKind.Orbit360,
                ViewpointIndex: index));
    }

    private void StartViewpointOrbit360Timer()
    {
        if (IsViewpointPlaying || !CanPlayViewpointOrbit360Timer())
        {
            return;
        }

        if (!TryGetOrbit360ViewpointIndex(out var index))
        {
            return;
        }

        IsViewpointPlaying = true;
        ViewpointActionRequested?.Invoke(
            this,
            new ViewpointActionRequest(
                ViewpointActionKind.Orbit360Timer,
                ViewpointIndex: index));
    }

    private async Task CompleteFiniteViewpointPlaybackAsync(double seconds, int generation)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(seconds, 5, 3600) + 0.5)).ConfigureAwait(true);
            if (generation == _viewpointPlaybackGeneration)
            {
                IsViewpointPlaying = false;
            }
        }
        catch (TaskCanceledException)
        {
        }
    }

    private void StopViewpointPlayback()
    {
        if (!IsViewpointPlaying)
        {
            return;
        }

        _viewpointPlaybackGeneration++;
        IsViewpointPlaying = false;
        ViewpointActionRequested?.Invoke(this, new ViewpointActionRequest(ViewpointActionKind.Stop));
    }

    public void CompleteViewpointPlayback()
    {
        _viewpointPlaybackGeneration++;
        IsViewpointPlaying = false;
    }

    private void RequestViewpointAction(ViewpointActionKind kind, ViewpointTarget target)
    {
        ViewpointActionRequested?.Invoke(this, new ViewpointActionRequest(kind, target));
    }

    private void DeleteSelectedViewpoint()
    {
        if (!CanDeleteSelectedViewpoint())
        {
            return;
        }

        ViewpointActionRequested?.Invoke(this, new ViewpointActionRequest(ViewpointActionKind.DeleteSelected, ViewpointIndex: SelectedSharedViewpointIndex));
    }

    private bool CanPlayViewpoints()
        => AreViewpointControlsReady && !IsViewpointPlaying && HasAnyViewpoints();

    private bool CanPlaySelectedViewpointColumn()
        => AreViewpointControlsReady
           && !IsViewpointPlaying
           && TryGetSelectedViewpointBasePosition(out var basePosition)
           && (HasRecordedViewpointInBasePosition(Settings.WideViewpoints, basePosition)
               || HasRecordedViewpointInBasePosition(Settings.AirportViewpoints, basePosition));

    private bool CanPlayViewpointOrbit360()
        => AreViewpointControlsReady
           && !IsViewpointPlaying
           && TryGetOrbit360ViewpointIndex(out var index)
           && ViewpointGrid.Get(Settings.WideViewpoints, index) is not null;

    private bool CanPlayViewpointOrbit360Timer()
        => AreViewpointControlsReady
           && !IsViewpointPlaying
           && TryGetOrbit360ViewpointIndex(out var index)
           && ViewpointGrid.Get(Settings.WideViewpoints, index) is not null;

    private bool CanRecordWideViewpoint()
        => AreViewpointControlsReady && !IsViewpointPlaying;

    private bool CanDeleteWideViewpoints()
        => AreViewpointControlsReady && !IsViewpointPlaying && ViewpointGrid.HasAny(Settings.WideViewpoints);

    private bool CanRecordAirportViewpoint()
        => AreViewpointControlsReady && !IsViewpointPlaying;

    private bool CanDeleteAirportViewpoints()
        => AreViewpointControlsReady && !IsViewpointPlaying && ViewpointGrid.HasAny(Settings.AirportViewpoints);

    private bool CanDeleteSelectedViewpoint()
        => AreViewpointControlsReady
           && !IsViewpointPlaying
           && ViewpointGrid.IsValidIndex(SelectedSharedViewpointIndex)
           && (ViewpointGrid.Get(Settings.WideViewpoints, SelectedSharedViewpointIndex) is not null
               || ViewpointGrid.Get(Settings.AirportViewpoints, SelectedSharedViewpointIndex) is not null);

    private bool HasAnyViewpoints()
        => ViewpointGrid.HasAny(Settings.WideViewpoints) || ViewpointGrid.HasAny(Settings.AirportViewpoints);

    private void UpdateViewpointCommandStates()
    {
        _playViewpointsCommand.RaiseCanExecuteChanged();
        _playSelectedViewpointColumnCommand.RaiseCanExecuteChanged();
        _orbitViewpointsCommand.RaiseCanExecuteChanged();
        _orbitTimerViewpointsCommand.RaiseCanExecuteChanged();
        _stopViewpointsCommand.RaiseCanExecuteChanged();
        _recordWideViewpointCommand.RaiseCanExecuteChanged();
        _deleteWideViewpointsCommand.RaiseCanExecuteChanged();
        _recordAirportViewpointCommand.RaiseCanExecuteChanged();
        _deleteAirportViewpointsCommand.RaiseCanExecuteChanged();
        _deleteSelectedViewpointCommand.RaiseCanExecuteChanged();
    }

    private void RefreshViewpointUi(ViewpointTarget? target = null)
    {
        if (target is null or ViewpointTarget.Wide)
        {
            RebuildViewpointDescriptions(Settings.WideViewpoints, WideViewpointDescriptions);
            OnPropertyChanged(nameof(WideViewpointCount));
        }

        if (target is null or ViewpointTarget.Airport)
        {
            RebuildViewpointDescriptions(Settings.AirportViewpoints, AirportViewpointDescriptions);
            OnPropertyChanged(nameof(AirportViewpointCount));
        }

        RebuildSharedViewpointDescriptions();
        RebuildViewpointGridRows();
        OnPropertyChanged(nameof(SharedViewpointCount));
        RebuildViewpointSelectionOptions();
        UpdateViewpointCommandStates();
    }

    private static void RebuildViewpointDescriptions(IReadOnlyList<ViewpointRecord?> viewpoints, ObservableCollection<string> output)
    {
        output.Clear();
        for (var i = 0; i < ViewpointGrid.SlotCount; i++)
        {
            if (ViewpointGrid.Get(viewpoints, i) is { } viewpoint)
            {
                output.Add(FormatViewpointDescription(ViewpointGrid.GetLabel(i), viewpoint));
            }
        }
    }

    private static string FormatViewpointDescription(string label, ViewpointRecord viewpoint)
    {
        return $"{label}: {viewpoint.Latitude:0.0000}, {viewpoint.Longitude:0.0000}  H:{viewpoint.HeightMeters:0}m  Hdg:{viewpoint.HeadingDeg:0}deg  Pit:{viewpoint.PitchDeg:0}deg";
    }

    private void RebuildSharedViewpointDescriptions()
    {
        var previous = SelectedSharedViewpointIndex;
        SharedViewpointDescriptions.Clear();

        for (var i = 0; i < ViewpointGrid.SlotCount; i++)
        {
            var label = ViewpointGrid.GetLabel(i);
            var wideText = ViewpointGrid.Get(Settings.WideViewpoints, i) is { } wide ? FormatCompactViewpoint(wide) : "--";
            var airportText = ViewpointGrid.Get(Settings.AirportViewpoints, i) is { } airport ? FormatCompactViewpoint(airport) : "--";
            SharedViewpointDescriptions.Add($"{label}: Wide {wideText} / Airport {airportText}");
        }

        SelectedSharedViewpointIndex = previous >= 0 && previous < SharedViewpointDescriptions.Count ? previous : -1;
    }

    private void RebuildViewpointGridRows()
    {
        ViewpointGridRows.Clear();
        for (var row = 0; row < ViewpointGrid.BasePositionCount; row++)
        {
            ViewpointGridRows.Add(new ViewpointGridRow
            {
                Base = ((char)('A' + row)).ToString(),
                Slot1 = FormatViewpointCell(row, 0),
                Slot2 = FormatViewpointCell(row, 1),
                Slot3 = FormatViewpointCell(row, 2),
                Slot4 = FormatViewpointCell(row, 3),
                Slot5 = FormatViewpointCell(row, 4)
            });
        }
    }

    private string FormatViewpointCell(int row, int column)
    {
        var index = ViewpointGrid.ToIndex(row, column);
        var wideText = ViewpointGrid.Get(Settings.WideViewpoints, index) is { } wide ? FormatCompactViewpoint(wide) : "--";
        var airportText = ViewpointGrid.Get(Settings.AirportViewpoints, index) is { } airport ? FormatCompactViewpoint(airport) : "--";
        return $"Wide {wideText} / Airport {airportText}";
    }

    private static string FormatCompactViewpoint(ViewpointRecord viewpoint)
    {
        return $"{viewpoint.Latitude:0.0000}, {viewpoint.Longitude:0.0000} H:{viewpoint.HeightMeters:0}m";
    }

    private void RebuildViewpointSelectionOptions()
    {
        var previous = SelectedViewpointOption;
        var previousOrbit = Settings.ViewpointOrbitCell;
        ViewpointSelectionOptions.Clear();
        Orbit360ViewpointSelectionOptions.Clear();
        ViewpointSelectionOptions.Add("Manual");

        for (var i = 0; i < ViewpointGrid.SlotCount; i++)
        {
            var label = ViewpointGrid.GetLabel(i);
            ViewpointSelectionOptions.Add(label);
            Orbit360ViewpointSelectionOptions.Add(label);
        }

        SetSelectedViewpointOption(ViewpointSelectionOptions.Contains(previous) ? previous : "Manual");
        Settings.ViewpointOrbitCell = Orbit360ViewpointSelectionOptions.Contains(previousOrbit) ? previousOrbit : "A1";
    }

    private void SetSelectedViewpointOption(string value)
    {
        _isUpdatingViewpointSelection = true;
        try
        {
            SelectedViewpointOption = value;
        }
        finally
        {
            _isUpdatingViewpointSelection = false;
        }
    }

    private static int GetViewpointIndex(string? value)
        => ViewpointGrid.ParseLabel(value);

    private List<ViewpointRecord?> GetViewpointList(ViewpointTarget target)
        => target == ViewpointTarget.Wide ? Settings.WideViewpoints : Settings.AirportViewpoints;

    public void AddViewpoint(ViewpointTarget target, ViewpointRecord viewpoint)
    {
        var list = GetViewpointList(target);
        var index = GetSelectedViewpointSlotIndexOrDefault();
        if (!ViewpointGrid.IsValidIndex(index))
        {
            return;
        }

        list[index] = viewpoint;
        RefreshViewpointUi(target);
        QueueSettingsSave();
    }

    public void ClearViewpoints(ViewpointTarget target)
    {
        var list = GetViewpointList(target);
        if (!ViewpointGrid.HasAny(list))
        {
            return;
        }

        for (var i = 0; i < ViewpointGrid.SlotCount; i++)
        {
            list[i] = null;
        }

        RefreshViewpointUi(target);
        QueueSettingsSave();
    }

    public void DeleteSharedViewpoint(int index)
    {
        if (!ViewpointGrid.IsValidIndex(index))
        {
            return;
        }

        Settings.WideViewpoints[index] = null;
        Settings.AirportViewpoints[index] = null;

        RefreshViewpointUi();
        QueueSettingsSave();
    }

    private int GetSelectedViewpointSlotIndexOrDefault()
    {
        if (ViewpointGrid.IsValidIndex(SelectedSharedViewpointIndex))
        {
            return SelectedSharedViewpointIndex;
        }

        var selectedIndex = ViewpointGrid.ParseLabel(SelectedViewpointOption);
        return ViewpointGrid.IsValidIndex(selectedIndex)
            ? selectedIndex
            : ViewpointGrid.ToIndex(0, ViewpointGrid.AngleVariantCount - 1);
    }

    private bool TryGetSelectedViewpointIndex(out int index)
    {
        if (ViewpointGrid.IsValidIndex(SelectedSharedViewpointIndex))
        {
            index = SelectedSharedViewpointIndex;
            return true;
        }

        index = ViewpointGrid.ParseLabel(SelectedViewpointOption);
        return ViewpointGrid.IsValidIndex(index);
    }

    private bool TryGetOrbit360ViewpointIndex(out int index)
    {
        index = ViewpointGrid.ParseLabel(Settings.ViewpointOrbitCell);
        return ViewpointGrid.IsValidIndex(index);
    }

    private bool TryGetSelectedViewpointBasePosition(out int basePosition)
    {
        if (ViewpointGrid.IsValidIndex(SelectedSharedViewpointIndex))
        {
            basePosition = SelectedSharedViewpointIndex / ViewpointGrid.AngleVariantCount;
            return true;
        }

        var selectedIndex = ViewpointGrid.ParseLabel(SelectedViewpointOption);
        if (ViewpointGrid.IsValidIndex(selectedIndex))
        {
            basePosition = selectedIndex / ViewpointGrid.AngleVariantCount;
            return true;
        }

        basePosition = -1;
        return false;
    }

    private static bool HasRecordedViewpointInBasePosition(IReadOnlyList<ViewpointRecord?> list, int basePosition)
    {
        if (!ViewpointGrid.IsValidBasePosition(basePosition))
        {
            return false;
        }

        var start = basePosition * ViewpointGrid.AngleVariantCount;
        for (var angle = 0; angle < ViewpointGrid.AngleVariantCount; angle++)
        {
            if (ViewpointGrid.Get(list, start + angle) is not null)
            {
                return true;
            }
        }

        return false;
    }

    public ViewpointRecord? GetViewpoint(ViewpointTarget target, int index)
        => ViewpointGrid.Get(GetViewpointList(target), index);

    public IReadOnlyList<ViewpointRecord> GetRecordedViewpoints(ViewpointTarget target)
        => ViewpointGrid.Recorded(GetViewpointList(target));

    public IReadOnlyList<ViewpointRecord> GetRecordedViewpoints(ViewpointTarget target, int basePosition)
    {
        if (!ViewpointGrid.IsValidBasePosition(basePosition))
        {
            return [];
        }

        var list = GetViewpointList(target);
        var output = new List<ViewpointRecord>(ViewpointGrid.AngleVariantCount);
        for (var angle = 0; angle < ViewpointGrid.AngleVariantCount; angle++)
        {
            if (ViewpointGrid.Get(list, ViewpointGrid.ToIndex(basePosition, angle)) is { } viewpoint)
            {
                output.Add(viewpoint);
            }
        }

        return output;
    }

    public void SetLastViewpoint(ViewpointTarget target, ViewpointRecord viewpoint)
    {
        var copy = new ViewpointRecord
        {
            Latitude = viewpoint.Latitude,
            Longitude = viewpoint.Longitude,
            HeightMeters = viewpoint.HeightMeters,
            HeadingDeg = viewpoint.HeadingDeg,
            PitchDeg = viewpoint.PitchDeg,
            RollDeg = viewpoint.RollDeg
        };

        if (target == ViewpointTarget.Wide)
        {
            Settings.LastWideViewpoint = copy;
        }
        else
        {
            Settings.LastAirportViewpoint = copy;
        }
    }

    public void SetMapCenter(MapCenterRecord center)
    {
        if (!double.IsFinite(center.Latitude) || !double.IsFinite(center.Longitude))
        {
            return;
        }

        Settings.CenterLat = Math.Clamp(center.Latitude, -90, 90);
        Settings.CenterLon = Math.Clamp(center.Longitude, -180, 180);
    }

    public void SetDataRecordingFolder(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        Settings.DataRecordingFolder = folder.Trim();
        DataRecordingStatus = "folder selected";
        QueueSettingsSave();
    }

    public void SetDataPlaybackFile(string file)
    {
        if (string.IsNullOrWhiteSpace(file))
        {
            return;
        }

        Settings.DataPlaybackFile = file.Trim();
        DataPlaybackStatus = Directory.Exists(Settings.DataPlaybackFile) ? "folder selected" : "file selected";
        QueueSettingsSave();
    }

    public void SetRemoteControlSaveFolder(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        Settings.RemoteControlSaveFolder = folder.Trim();
        RemoteControlStatus = "save folder selected";
        QueueSettingsSave();
    }

    public void SetRemoteControlStatus(string status)
    {
        RemoteControlStatus = string.IsNullOrWhiteSpace(status) ? "not started" : status.Trim();
    }

    public void SetYouTubeChatCameraStatus(string status)
    {
        YouTubeChatCameraStatus = string.IsNullOrWhiteSpace(status) ? "off" : status.Trim();
    }

    private async Task PollEndpointLoopAsync(string sourceName, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var definition = BuildEndpointDefinitions().First(d => string.Equals(d.Name, sourceName, StringComparison.OrdinalIgnoreCase));
            var runtime = _endpoints[definition.Name];
            runtime.IntervalSeconds = definition.IntervalSeconds;
            var now = DateTime.Now;

            if (!definition.Enabled)
            {
                runtime.NextAllowed = DateTime.MinValue;
                SetSourceStatus(definition.Name, status =>
                {
                    status.Status = "OFF";
                    status.Message = definition.OffMessage;
                    status.ErrorText = "";
                    status.NextPollSeconds = 0;
                    status.CooldownRemainingSeconds = 0;
                });
                await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (now < runtime.NextAllowed)
            {
                var wait = (int)Math.Ceiling((runtime.NextAllowed - now).TotalSeconds);
                SetSourceStatus(definition.Name, status =>
                {
                    status.Status = "WAIT";
                    status.Message = $"{Math.Max(0, wait)}s {runtime.LastError}".Trim();
                    status.CooldownRemainingSeconds = Math.Max(0, wait);
                });
                await Task.Delay(Math.Min(1000, Math.Max(50, wait * 1000)), cancellationToken).ConfigureAwait(false);
                continue;
            }

            var elapsedSeconds = (now - runtime.LastPoll).TotalSeconds;
            if (elapsedSeconds < definition.IntervalSeconds)
            {
                var waitSeconds = definition.IntervalSeconds - elapsedSeconds;
                SetSourceStatus(definition.Name, status =>
                {
                    status.Status = "WAIT";
                    status.Message = $"{Math.Max(0, (int)Math.Ceiling(waitSeconds))}s";
                    status.CooldownRemainingSeconds = 0;
                });
                await Task.Delay(Math.Min(1000, Math.Max(50, (int)(waitSeconds * 1000))), cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (!_pollGate.Wait(0))
            {
                SetSourceStatus(definition.Name, status =>
                {
                    status.Status = "WAIT";
                    status.Message = "busy";
                });
                await _pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            try
            {
                definition = BuildEndpointDefinitions().First(d => string.Equals(d.Name, sourceName, StringComparison.OrdinalIgnoreCase));
                runtime.IntervalSeconds = definition.IntervalSeconds;
                if (definition.Enabled)
                {
                    await PollEndpointAsync(definition, runtime, cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                _pollGate.Release();
            }
        }
    }

    private async Task PollEndpointAsync(EndpointDefinition definition, EndpointRuntime runtime, CancellationToken cancellationToken)
    {
        runtime.LastPoll = DateTime.Now;
        SetSourceStatus(definition.Name, status =>
        {
            status.LastPoll = runtime.LastPoll;
            status.Message = "fetching";
        });

        Exception? lastError = null;
        var urls = definition.BuildUrls(Settings);
        foreach (var url in urls)
        {
            try
            {
                var result = definition.Kind switch
                {
                    EndpointKind.OpenSky => await _apiClient.FetchOpenSkyAsync(url, Settings.TimeoutSeconds, cancellationToken).ConfigureAwait(false),
                    EndpointKind.Fr24Relay => await _apiClient.FetchFr24RelayAsync(url, Settings.TimeoutSeconds, Settings.Fr24RelayStaleSeconds, cancellationToken).ConfigureAwait(false),
                    _ => await _apiClient.FetchAdsbxLikeAsync(url, definition.Name, Settings.TimeoutSeconds, cancellationToken).ConfigureAwait(false)
                };

                _repository.MergeRange(result.Updates, Settings);
                var receivedAt = DateTime.Now;
                try
                {
                    AircraftUpdatesReceived?.Invoke(definition.Name, receivedAt, result.Updates);
                    DiagnosticPollingReceived?.Invoke(definition.Name, runtime.LastPoll, result.Updates);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.WriteLine("Aircraft polling observer: " + ex.Message);
                }
                await RecordPollingResultAsync(definition.Name, url, result, runtime.LastPoll, cancellationToken).ConfigureAwait(false);
                runtime.FailCount = 0;
                runtime.NextAllowed = DateTime.MinValue;
                runtime.LastError = "";
                SetSourceStatus(definition.Name, status =>
                {
                    status.Status = "OK";
                    status.Message = $"{result.Count} rows";
                    status.LastCount = result.Count;
                    status.FailCount = 0;
                    status.NextAllowed = DateTime.MinValue;
                    status.ErrorText = "";
                    status.CooldownRemainingSeconds = 0;
                });
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }

        runtime.FailCount++;
        var message = CooldownPolicy.GetErrorText(lastError);
        var cooldownSeconds = CooldownPolicy.GetCooldownSeconds(
            lastError,
            runtime.FailCount,
            Settings.ErrorCooldownSeconds,
            Settings.MaxCooldownSeconds);
        runtime.NextAllowed = DateTime.Now.AddSeconds(cooldownSeconds);
        runtime.LastError = message;
        await RecordPollingErrorAsync(definition.Name, urls, message, cooldownSeconds, runtime.LastPoll, cancellationToken).ConfigureAwait(false);

        SetSourceStatus(definition.Name, status =>
        {
            status.Status = "ERR";
            status.Message = $"{message}; wait {cooldownSeconds}s";
            status.NextAllowed = runtime.NextAllowed;
            status.FailCount = runtime.FailCount;
            status.ErrorText = message;
            status.CooldownRemainingSeconds = cooldownSeconds;
        });
    }

    private async Task PollFlightAwareLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            if (!Settings.EnableFlightAwareScheduleFilter)
            {
                SetSourceStatus("FA", status =>
                {
                    status.Status = "OFF";
                    status.Message = "FlightAware filter disabled";
                    status.ErrorText = "";
                    status.NextPollSeconds = 0;
                    status.CooldownRemainingSeconds = 0;
                });
                await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var now = DateTime.Now;
            if (now < _flightAwareNextPoll)
            {
                var wait = Math.Max(0, (int)Math.Ceiling((_flightAwareNextPoll - now).TotalSeconds));
                SetSourceStatus("FA", status =>
                {
                    status.Status = "WAIT";
                    status.NextPollSeconds = wait;
                    status.CooldownRemainingSeconds = _flightAwareFailCount > 0 ? wait : 0;
                });
                await Task.Delay(Math.Min(1000, Math.Max(50, wait * 1000)), cancellationToken).ConfigureAwait(false);
                continue;
            }

            try
            {
                _flightAwareLastPoll = now;
                SetSourceStatus("FA", status =>
                {
                    status.Status = "WAIT";
                    status.LastPoll = _flightAwareLastPoll;
                    status.Message = "fetching FlightAware";
                });

                var snapshot = await _scheduleProvider.FetchAsync(Settings, cancellationToken).ConfigureAwait(false);
                _ = snapshot.Index;
                cancellationToken.ThrowIfCancellationRequested();
                _scheduleSnapshot = snapshot;
                _repository.PrepareScheduleCandidates(snapshot, _upcomingScheduleAircraft);
                await RecordFlightAwareSnapshotAsync(snapshot, cancellationToken).ConfigureAwait(false);
                _flightAwareFailCount = snapshot.IsFromCache ? Math.Max(1, _flightAwareFailCount) : 0;
                _flightAwareNextPoll = DateTime.Now.AddSeconds(Settings.FlightAwareRefreshSeconds);
                SetSourceStatus("FA", status =>
                {
                    status.Status = snapshot.IsFromCache ? "WAIT" : "OK";
                    status.LastPoll = _flightAwareLastPoll;
                    status.LastCount = snapshot.Entries.Count;
                    status.FailCount = _flightAwareFailCount;
                    status.NextPollSeconds = Settings.FlightAwareRefreshSeconds;
                    status.CooldownRemainingSeconds = 0;
                    status.ErrorText = snapshot.IsFromCache ? snapshot.Message : "";
                    status.Message = BuildFlightAwareStatusMessage(snapshot, _lastScheduleStats);
                });
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _flightAwareFailCount++;
                var cooldown = Math.Clamp(
                    Settings.ErrorCooldownSeconds * (int)Math.Pow(2, Math.Min(_flightAwareFailCount - 1, 5)),
                    30,
                    Settings.MaxCooldownSeconds);
                _flightAwareNextPoll = DateTime.Now.AddSeconds(cooldown);
                await RecordFlightAwareErrorAsync(ex.Message, cooldown, _flightAwareLastPoll, cancellationToken).ConfigureAwait(false);
                SetSourceStatus("FA", status =>
                {
                    status.Status = "ERR";
                    status.LastPoll = _flightAwareLastPoll;
                    status.FailCount = _flightAwareFailCount;
                    status.NextPollSeconds = cooldown;
                    status.CooldownRemainingSeconds = cooldown;
                    status.ErrorText = ex.Message;
                    status.Message = "FlightAware " + ex.Message;
                });
            }
        }
    }

    private async Task MonitorMlitRunwayCameraLoopAsync(CancellationToken cancellationToken)
    {
        var lastObservedGroup = MlitLandingRunwayCameraGroup.Unknown;
        var pendingGroup = MlitLandingRunwayCameraGroup.Unknown;
        var pendingAt = DateTime.MinValue;

        while (!cancellationToken.IsCancellationRequested)
        {
            if (!Settings.EnableMlitRunwayCameraSwitch)
            {
                lastObservedGroup = MlitLandingRunwayCameraGroup.Unknown;
                pendingGroup = MlitLandingRunwayCameraGroup.Unknown;
                SetMlitRunwayCameraStatus("off");
                await DelayResponsiveAsync(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
                continue;
            }

            var now = DateTime.Now;
            try
            {
                SetMlitRunwayCameraStatus($"checking MLIT {now:HH:mm}");
                var operation = await _mlitRunwayClient.FetchCurrentOperationAsync(cancellationToken).ConfigureAwait(false);
                var group = MlitRunwayOperationClient.ClassifyLandingRunways(operation.LandingRunways);
                var groupName = MlitRunwayOperationClient.GetGroupDisplayName(group);

                if (group == MlitLandingRunwayCameraGroup.Unknown)
                {
                    SetMlitRunwayCameraStatus($"unsupported {string.Join("/", operation.LandingRunways)} {now:HH:mm}");
                }
                else if (lastObservedGroup == MlitLandingRunwayCameraGroup.Unknown)
                {
                    lastObservedGroup = group;
                    QueueYouTubeChatRelayRunwayOperation(group, groupName, operation, now);
                    SetMlitRunwayCameraStatus($"{groupName} observed {operation.TimeText}");
                }
                else if (group != lastObservedGroup)
                {
                    lastObservedGroup = group;
                    pendingGroup = group;
                    pendingAt = now.AddMinutes(Settings.MlitRunwaySwitchDelayMinutes);
                    QueueYouTubeChatRelayRunwayOperation(group, groupName, operation, now);
                    SetMlitRunwayCameraStatus($"{groupName} changed; camera at {pendingAt:HH:mm}");
                }
                else if (pendingGroup == group && now >= pendingAt)
                {
                    ApplyMlitRunwayCameraGroup(group, operation);
                    pendingGroup = MlitLandingRunwayCameraGroup.Unknown;
                }
                else if (pendingGroup == group)
                {
                    SetMlitRunwayCameraStatus($"{groupName} pending camera {pendingAt:HH:mm}");
                }
                else
                {
                    SetMlitRunwayCameraStatus($"{groupName} checked {now:HH:mm}");
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                SetMlitRunwayCameraStatus("ERR " + ex.Message);
            }

            await DelayResponsiveAsync(TimeSpan.FromMinutes(Settings.MlitRunwayCheckMinutes), cancellationToken).ConfigureAwait(false);
        }
    }

    private void ApplyMlitRunwayCameraGroup(MlitLandingRunwayCameraGroup group, MlitRunwayOperation operation)
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => ApplyMlitRunwayCameraGroup(group, operation));
            return;
        }

        var label = GetMlitRunwayCameraLabel(group);
        var index = ViewpointGrid.ParseLabel(label);
        var groupName = MlitRunwayOperationClient.GetGroupDisplayName(group);
        if (!ViewpointGrid.IsValidIndex(index))
        {
            MlitRunwayCameraStatus = $"{groupName} no camera slot";
            return;
        }

        var hasWide = ViewpointGrid.Get(Settings.WideViewpoints, index) is not null;
        var hasAirport = ViewpointGrid.Get(Settings.AirportViewpoints, index) is not null;
        if (!hasWide && !hasAirport)
        {
            MlitRunwayCameraStatus = $"{groupName} {label} has no viewpoint";
            return;
        }

        IsViewpointPlaying = false;
        SetSelectedViewpointByIndex(index);
        ViewpointActionRequested?.Invoke(this, new ViewpointActionRequest(ViewpointActionKind.Select, ViewpointIndex: index));
        MlitRunwayCameraStatus = $"{groupName} -> {label} {DateTime.Now:HH:mm} ({operation.TimeText})";
    }

    private void QueueYouTubeChatRelayRunwayOperation(
        MlitLandingRunwayCameraGroup group,
        string groupName,
        MlitRunwayOperation operation,
        DateTime now)
    {
        if (!Settings.EnableYouTubeChatRelayEvents || group == MlitLandingRunwayCameraGroup.Unknown)
        {
            return;
        }

        var runwayKey = $"{group}|{operation.TimeText}";
        if (string.Equals(_lastYouTubeRelayRunwayKey, runwayKey, StringComparison.Ordinal))
        {
            return;
        }

        _lastYouTubeRelayRunwayKey = runwayKey;
        var landingRunways = string.Join("/", operation.LandingRunways);
        var departureRunways = string.Join("/", operation.DepartureRunways);
        var message = string.IsNullOrWhiteSpace(departureRunways)
            ? $"[JapanMap] Haneda operation {groupName}"
            : $"[JapanMap] Haneda operation {groupName} DEP RWY {departureRunways}";

        QueueYouTubeChatRelayEvent(
            new YouTubeChatRelayEvent(
                YouTubeChatRelayEventWriter.BuildEventId("runway_operation", landingRunways, now),
                "runway_operation",
                now,
                message,
                RunwayText: groupName,
                Source: "MLIT"));
    }

    private string GetMlitRunwayCameraLabel(MlitLandingRunwayCameraGroup group)
        => group switch
        {
            MlitLandingRunwayCameraGroup.Ldg22_23 => Settings.MlitRunwayCameraLdg22_23,
            MlitLandingRunwayCameraGroup.Ldg16L_16R => Settings.MlitRunwayCameraLdg16L_16R,
            MlitLandingRunwayCameraGroup.Ldg34L_34R => Settings.MlitRunwayCameraLdg34L_34R,
            MlitLandingRunwayCameraGroup.Ldg34R => Settings.MlitRunwayCameraLdg34R,
            _ => "Manual"
        };

    private void SetMlitRunwayCameraStatus(string status)
    {
        var text = string.IsNullOrWhiteSpace(status) ? "off" : status.Trim();
        if (_dispatcher.CheckAccess())
        {
            MlitRunwayCameraStatus = text;
        }
        else
        {
            _dispatcher.BeginInvoke(() => MlitRunwayCameraStatus = text);
        }
    }

    private static async Task DelayResponsiveAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        var end = DateTime.UtcNow + delay;
        while (DateTime.UtcNow < end)
        {
            var remaining = end - DateTime.UtcNow;
            var slice = remaining < TimeSpan.FromSeconds(30) ? remaining : TimeSpan.FromSeconds(30);
            if (slice <= TimeSpan.Zero)
            {
                break;
            }

            await Task.Delay(slice, cancellationToken).ConfigureAwait(false);
        }
    }

    private IEnumerable<EndpointDefinition> BuildEndpointDefinitions()
    {
        yield return new EndpointDefinition(
            "FI",
            EndpointKind.AdsbxLike,
            Settings.EnableAdsbFi,
            Settings.PollAdsbFiSeconds,
            _ => [ApiClient.BuildAdsbFiUrl(Settings)],
            "disabled");

        yield return new EndpointDefinition(
            "LOL",
            EndpointKind.AdsbxLike,
            Settings.EnableAdsbLol,
            Settings.PollAdsbLolSeconds,
            _ => [ApiClient.BuildAdsbLolPrimaryUrl(Settings), ApiClient.BuildAdsbLolFallbackUrl(Settings)],
            "disabled");

        yield return new EndpointDefinition(
            "OS",
            EndpointKind.OpenSky,
            Settings.EnableOpenSky,
            Settings.PollOpenSkySeconds,
            _ => [ApiClient.BuildOpenSkyUrl(Settings)],
            "disabled");

        yield return new EndpointDefinition(
            "ONE",
            EndpointKind.AdsbxLike,
            Settings.EnableAdsbOne,
            Settings.PollAdsbOneSeconds,
            _ => [ApiClient.BuildAdsbOneUrl(Settings)],
            "disabled; enable ADSB One to use");

        yield return new EndpointDefinition(
            "FR24",
            EndpointKind.Fr24Relay,
            Settings.EnableFr24Relay,
            Settings.PollFr24RelaySeconds,
            _ => [Settings.Fr24RelayUrl],
            "backup disabled");
    }

    private void UpdateRenderedFrame()
    {
        var now = DateTime.Now;
        var snapshot = _repository.BuildRenderedSnapshot(Settings, now, _scheduleSnapshot, out var filterStats);
        _lastScheduleStats = filterStats;
        RenderedAircraftUpdated?.Invoke(this, snapshot);
        AircraftCount = snapshot.Count;
        QueueYouTubeChatRelayAircraftEvents(snapshot, now);
        QueueDerivedSnapshotRecording(snapshot, filterStats, now);
        UpdateStatusCountdowns(now);
        UpdateFlightAwareStatusCountdown(now, filterStats);

        if ((now - _lastListUpdate).TotalMilliseconds < 500)
        {
            return;
        }

        _lastListUpdate = now;
        AircraftRows.Clear();
        foreach (var aircraft in snapshot.Take(200))
        {
            AircraftRows.Add(aircraft);
        }
    }

    internal static bool CanRelayAircraftState(RenderedAircraft aircraft) =>
        !aircraft.IsPositionEstimated && !string.IsNullOrWhiteSpace(aircraft.Key);

    private void QueueYouTubeChatRelayAircraftEvents(IReadOnlyList<RenderedAircraft> snapshot, DateTime now)
    {
        if (!Settings.EnableYouTubeChatRelayEvents)
        {
            _youTubeRelayAircraftStates.Clear();
            _youTubeRelayLastEventTimes.Clear();
            _youTubeRelayHasAircraftBaseline = false;
            _lastYouTubeRelayRunwayKey = "";
            return;
        }

        var activeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var aircraft in snapshot)
        {
            if (string.IsNullOrWhiteSpace(aircraft.Key))
            {
                continue;
            }

            activeKeys.Add(aircraft.Key);
        }

        foreach (var key in _youTubeRelayAircraftStates.Keys.Except(activeKeys, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            _youTubeRelayAircraftStates.Remove(key);
        }

        if (!_youTubeRelayHasAircraftBaseline)
        {
            foreach (var aircraft in snapshot)
            {
                if (CanRelayAircraftState(aircraft))
                {
                    _youTubeRelayAircraftStates[aircraft.Key] = aircraft.DisplayState;
                }
            }

            _youTubeRelayHasAircraftBaseline = true;
            return;
        }

        foreach (var aircraft in snapshot)
        {
            // Keep the last observed phase while an estimate is visible. Only
            // confirmed fixes may advance the relay or emit an arrival event.
            if (!CanRelayAircraftState(aircraft)) continue;

            _youTubeRelayAircraftStates.TryGetValue(aircraft.Key, out var previousState);
            _youTubeRelayAircraftStates[aircraft.Key] = aircraft.DisplayState;
            if (previousState == aircraft.DisplayState)
            {
                continue;
            }

            var eventType = YouTubeAircraftEventType(aircraft.DisplayState);
            if (eventType is null)
            {
                continue;
            }

            var dedupeKey = $"{aircraft.Key}|{eventType}";
            if (_youTubeRelayLastEventTimes.TryGetValue(dedupeKey, out var lastEvent)
                && (now - lastEvent).TotalSeconds < Settings.YouTubeChatRelayMinAircraftEventSeconds)
            {
                continue;
            }

            _youTubeRelayLastEventTimes[dedupeKey] = now;
            QueueYouTubeChatRelayEvent(BuildYouTubeAircraftEvent(aircraft, eventType, now));
        }
    }

    private void QueueYouTubeChatRelayEvent(YouTubeChatRelayEvent relayEvent)
    {
        if (!Settings.EnableYouTubeChatRelayEvents)
        {
            return;
        }

        _ = Task.Run(() => _youTubeChatRelayWriter.Write(Settings, relayEvent));
    }

    private static string? YouTubeAircraftEventType(AircraftDisplayState state)
        => state switch
        {
            AircraftDisplayState.FinalApproach => "final_approach",
            AircraftDisplayState.LandingRoll => "landing_roll",
            _ => null
        };

    private static YouTubeChatRelayEvent BuildYouTubeAircraftEvent(RenderedAircraft aircraft, string eventType, DateTime now)
    {
        var title = string.IsNullOrWhiteSpace(aircraft.Flight) ? aircraft.ICAO : aircraft.Flight;
        if (string.IsNullOrWhiteSpace(title))
        {
            title = aircraft.Key;
        }

        var message = eventType switch
        {
            "final_approach" => $"[JapanMap] {title} final {FormatNm(aircraft.DistanceNm)} {FormatKt(aircraft.GroundSpeedKt)} {FormatFt(aircraft.AltitudeFt)}".Trim(),
            "landing_roll" => $"[JapanMap] {title} landing roll {FormatKt(aircraft.GroundSpeedKt)}".Trim(),
            _ => $"[JapanMap] {title} {aircraft.DisplayStateText}".Trim()
        };

        var route = string.IsNullOrWhiteSpace(aircraft.ScheduleRouteText) ? "" : aircraft.ScheduleRouteText;
        if (!string.IsNullOrWhiteSpace(route))
        {
            message = $"{message} {route}";
        }

        return new YouTubeChatRelayEvent(
            YouTubeChatRelayEventWriter.BuildEventId(eventType, aircraft.Key, now),
            eventType,
            now,
            message,
            aircraft.Key,
            aircraft.Flight,
            aircraft.ICAO,
            aircraft.Reg,
            aircraft.TypeCode,
            aircraft.DisplayState.ToString(),
            aircraft.DistanceNm,
            aircraft.AltitudeFt,
            aircraft.GroundSpeedKt,
            aircraft.VRateFtMin,
            aircraft.ScheduleRouteText,
            aircraft.ScheduleTimeText);
    }

    private static string FormatNm(double? value)
        => value is { } number ? $"{number.ToString("0.0", CultureInfo.InvariantCulture)}NM" : "";

    private static string FormatKt(double? value)
        => value is { } number ? $"{number.ToString("0", CultureInfo.InvariantCulture)}kt" : "";

    private static string FormatFt(double? value)
        => value is { } number ? $"{number.ToString("0", CultureInfo.InvariantCulture)}ft" : "";

    private Task RecordPollingResultAsync(
        string source,
        string url,
        ApiFetchResult result,
        DateTime pollTime,
        CancellationToken cancellationToken)
    {
        if (!ShouldRecordFr24Raw(source))
        {
            return Task.CompletedTask;
        }

        try
        {
            if (!_dataRecorder.TryQueuePolling(Settings, source, url, result, pollTime))
            {
                SetDataRecordingStatus("ERR recording queue full");
            }
            else
            {
                SetDataRecordingStatus($"queued poll {source} {result.Count} rows; queue {_dataRecorder.PendingWriteCount}");
            }
        }
        catch (Exception ex)
        {
            SetDataRecordingStatus("ERR " + ex.Message);
        }

        return Task.CompletedTask;
    }

    private Task RecordPollingErrorAsync(
        string source,
        IReadOnlyList<string> urls,
        string message,
        int cooldownSeconds,
        DateTime pollTime,
        CancellationToken cancellationToken)
    {
        if (!ShouldRecordFr24Raw(source))
        {
            return Task.CompletedTask;
        }

        try
        {
            if (!_dataRecorder.TryQueuePollingError(Settings, source, urls, message, cooldownSeconds, pollTime))
            {
                SetDataRecordingStatus("ERR recording queue full");
            }
            else
            {
                SetDataRecordingStatus($"queued poll {source} error; queue {_dataRecorder.PendingWriteCount}");
            }
        }
        catch (Exception ex)
        {
            SetDataRecordingStatus("ERR " + ex.Message);
        }

        return Task.CompletedTask;
    }

    private Task RecordFlightAwareSnapshotAsync(AirportScheduleSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (!Settings.DerivedDataRecordingEnableBit)
        {
            return Task.CompletedTask;
        }

        try
        {
            if (!_dataRecorder.TryQueueFlightAware(Settings, snapshot))
            {
                SetDataRecordingStatus("ERR recording queue full");
            }
            else
            {
                SetDataRecordingStatus($"queued FA {snapshot.Entries.Count} rows; queue {_dataRecorder.PendingWriteCount}");
            }
        }
        catch (Exception ex)
        {
            SetDataRecordingStatus("ERR " + ex.Message);
        }

        return Task.CompletedTask;
    }

    private Task RecordFlightAwareErrorAsync(
        string message,
        int cooldownSeconds,
        DateTime pollTime,
        CancellationToken cancellationToken)
    {
        if (!Settings.DerivedDataRecordingEnableBit)
        {
            return Task.CompletedTask;
        }

        try
        {
            if (!_dataRecorder.TryQueueFlightAwareError(Settings, message, cooldownSeconds, pollTime))
            {
                SetDataRecordingStatus("ERR recording queue full");
            }
            else
            {
                SetDataRecordingStatus($"queued FA error; queue {_dataRecorder.PendingWriteCount}");
            }
        }
        catch (Exception ex)
        {
            SetDataRecordingStatus("ERR " + ex.Message);
        }

        return Task.CompletedTask;
    }

    private void QueueDerivedSnapshotRecording(
        IReadOnlyList<RenderedAircraft> snapshot,
        ScheduleFilterStats filterStats,
        DateTime now)
    {
        if (!Settings.DerivedDataRecordingEnableBit)
        {
            return;
        }

        var intervalSeconds = Math.Max(1, Settings.DataRecordingSnapshotSeconds);
        if ((now - _lastDataRecordingSnapshot).TotalSeconds < intervalSeconds)
        {
            return;
        }

        _lastDataRecordingSnapshot = now;
        var rows = snapshot.ToArray();
        try
        {
            if (!_dataRecorder.TryQueueDerivedSnapshot(Settings, now, rows, filterStats))
            {
                SetDataRecordingStatus("ERR recording queue full");
            }
            else
            {
                SetDataRecordingStatus($"queued derived {rows.Length} rows; queue {_dataRecorder.PendingWriteCount}");
            }
        }
        catch (Exception ex)
        {
            SetDataRecordingStatus("ERR " + ex.Message);
        }
    }

    private async Task FlushDataRecordingAsync()
    {
        try
        {
            await _dataRecorder.FlushAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            SetDataRecordingStatus("ERR flush: " + ex.Message);
        }
    }

    private void DataRecorderOnWriteCompleted(object? sender, DataRecordingWriteCompletedEventArgs e)
    {
        if (e.Error is not null)
        {
            SetDataRecordingStatus("ERR " + e.Error.Message);
            return;
        }

        if (IsAnyDataRecordingEnabled())
        {
            SetDataRecordingStatus($"written {e.StreamName}; queue {e.PendingWrites}");
        }
    }

    private bool ShouldRecordFr24Raw(string source)
        => Settings.Fr24RawDataRecordingEnableBit
            && string.Equals(source?.Trim(), "FR24", StringComparison.OrdinalIgnoreCase);

    private bool IsAnyDataRecordingEnabled()
        => Settings.Fr24RawDataRecordingEnableBit || Settings.DerivedDataRecordingEnableBit;

    private string BuildDataRecordingModeStatus(bool running)
    {
        var mode = (Settings.Fr24RawDataRecordingEnableBit, Settings.DerivedDataRecordingEnableBit) switch
        {
            (true, true) => "FR24 raw + derived",
            (true, false) => "FR24 raw",
            (false, true) => "derived",
            _ => ""
        };
        return mode.Length == 0 ? "off" : $"{(running ? "recording" : "enabled")} {mode}";
    }

    private void SetDataRecordingStatus(string message)
    {
        if (_dispatcher.CheckAccess())
        {
            DataRecordingStatus = message;
        }
        else
        {
            _dispatcher.BeginInvoke(() => DataRecordingStatus = message);
        }
    }

    private void UpdateStatusCountdowns(DateTime now)
    {
        foreach (var definition in BuildEndpointDefinitions())
        {
            var runtime = _endpoints[definition.Name];
            var status = SourceStatuses.First(s => s.Name == definition.Name);

            if (!definition.Enabled)
            {
                status.NextPollSeconds = 0;
                status.CooldownRemainingSeconds = 0;
                continue;
            }

            if (now < runtime.NextAllowed)
            {
                var wait = Math.Max(0, (int)Math.Ceiling((runtime.NextAllowed - now).TotalSeconds));
                status.CooldownRemainingSeconds = wait;
                status.NextPollSeconds = wait;
            }
            else
            {
                status.CooldownRemainingSeconds = 0;
                var next = definition.IntervalSeconds - (now - runtime.LastPoll).TotalSeconds;
                status.NextPollSeconds = Math.Max(0, (int)Math.Ceiling(next));
            }
        }
    }

    private void UpdateFlightAwareStatusCountdown(DateTime now, ScheduleFilterStats stats)
    {
        var status = SourceStatuses.FirstOrDefault(s => s.Name == "FA");
        if (status is null)
        {
            return;
        }

        if (!Settings.EnableFlightAwareScheduleFilter)
        {
            status.NextPollSeconds = 0;
            status.CooldownRemainingSeconds = 0;
            return;
        }

        var wait = Math.Max(0, (int)Math.Ceiling((_flightAwareNextPoll - now).TotalSeconds));
        status.NextPollSeconds = wait;
        if (_flightAwareFailCount > 0)
        {
            status.CooldownRemainingSeconds = wait;
        }

        if (status.Status is "OK" or "WAIT")
        {
            status.Message = BuildFlightAwareStatusMessage(_scheduleSnapshot, stats);
        }
    }

    private static string BuildFlightAwareStatusMessage(AirportScheduleSnapshot snapshot, ScheduleFilterStats stats)
    {
        if (!snapshot.HasEntries)
        {
            return "no cached schedule";
        }

        var cache = snapshot.IsFromCache ? " cached" : "";
        var coverage = snapshot.Message.StartsWith("FlightAware OK: ", StringComparison.Ordinal)
            ? snapshot.Message["FlightAware OK: ".Length..]
            : $"ARR {snapshot.Arrivals.Count} DEP {snapshot.Departures.Count}";
        return $"{coverage}{cache}; match {stats.FlightAwareMatchedCount}, ground {stats.GroundBypassCount}, arr {stats.ArrivalCount}, dep {stats.DepartureCount}, unk {stats.UnknownAirborneCount}, out {stats.FilteredOutCount}";
    }

    private void ConfigureDisabledStatuses()
    {
        foreach (var definition in BuildEndpointDefinitions())
        {
            if (definition.Enabled)
            {
                continue;
            }

            SetSourceStatus(definition.Name, status =>
            {
                status.Status = "OFF";
                status.Message = definition.OffMessage;
                status.ErrorText = "";
                status.NextPollSeconds = 0;
                status.CooldownRemainingSeconds = 0;
            });
        }

        if (!Settings.EnableFlightAwareScheduleFilter)
        {
            SetSourceStatus("FA", status =>
            {
                status.Status = "OFF";
                status.Message = "FlightAware filter disabled";
                status.ErrorText = "";
                status.NextPollSeconds = 0;
                status.CooldownRemainingSeconds = 0;
            });
        }
    }

    private void SetSourceStatus(string name, Action<SourceStatus> update)
    {
        void Apply()
        {
            var status = SourceStatuses.FirstOrDefault(s => s.Name == name);
            if (status is not null)
            {
                update(status);
            }
        }

        if (_dispatcher.CheckAccess())
        {
            Apply();
        }
        else
        {
            _dispatcher.BeginInvoke(Apply);
        }
    }

    private void SettingsOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSettings.CenterLat)
            or nameof(AppSettings.CenterLon)
            or nameof(AppSettings.RadiusNm)
            or nameof(AppSettings.FetchRadiusMultiplier)
            or nameof(AppSettings.AltitudeScale)
            or nameof(AppSettings.AircraftSize)
            or nameof(AppSettings.AircraftFarSizePixels)
            or nameof(AppSettings.WideAircraftSize)
            or nameof(AppSettings.AirportAircraftSize)
            or nameof(AppSettings.WideGroundAircraftSize)
            or nameof(AppSettings.AirportGroundAircraftSize)
            or nameof(AppSettings.WideAircraftFarSizePixels)
            or nameof(AppSettings.AirportAircraftFarSizePixels)
            or nameof(AppSettings.EnableAircraftFarLabelHiding)
            or nameof(AppSettings.AircraftLabelMaxDistanceNm)
            or nameof(AppSettings.AircraftModelOffsetXDeg)
            or nameof(AppSettings.AircraftModelOffsetYDeg)
            or nameof(AppSettings.AircraftModelOffsetZDeg)
            or nameof(AppSettings.LockSlowGroundHeading)
            or nameof(AppSettings.GroundHeadingLockSpeedKt)
            or nameof(AppSettings.GroundHeadingDeg)
            or nameof(AppSettings.ShowAltitudeReference)
            or nameof(AppSettings.ShowLabels)
            or nameof(AppSettings.EnableGeographicLabels)
            or nameof(AppSettings.GroundMapLabelsEnableBit)
            or nameof(AppSettings.GeographicLabelFontSize)
            or nameof(AppSettings.FineMapLabelsEnableBit)
            or nameof(AppSettings.FineMapLabelCount)
            or nameof(AppSettings.FineMapLabelsUpdateIntervalSeconds)
            or nameof(AppSettings.ShowAircraft3DModels)
            or nameof(AppSettings.ShowCompanyTextLabels)
            or nameof(AppSettings.EnableAirlineStyleMarks)
            or nameof(AppSettings.EnableWideAirlineStyleMarks)
            or nameof(AppSettings.EnableAirportAirlineStyleMarks)
            or nameof(AppSettings.AirlineStyleMarkMode)
            or nameof(AppSettings.AirlineStyleMarkScale)
            or nameof(AppSettings.UseAirlineColorFallback)
            or nameof(AppSettings.ShowCompanyTextWhenNoStyleMark)
            or nameof(AppSettings.ShowTrails)
            or nameof(AppSettings.UseAmdCompatibleTrails)
            or nameof(AppSettings.UseAmdSmoothMotion)
            or nameof(AppSettings.EnableAmdTrailDistanceStyle)
            or nameof(AppSettings.EnableAirportPerformanceFilter)
            or nameof(AppSettings.EnableAircraftModelLibraryCache)
            or nameof(AppSettings.EnableAirportLabelPlacementThrottle)
            or nameof(AppSettings.EnableAirportArrivalShortLabels)
            or nameof(AppSettings.EnableAircraftLabelOverlapAvoidance)
            or nameof(AppSettings.LandingTrailColorBlend)
            or nameof(AppSettings.DepartureTrailColorBlend)
            or nameof(AppSettings.GroundTrailColorBlend)
            or nameof(AppSettings.TrailBrightness)
            or nameof(AppSettings.TrailWidthScale)
            or nameof(AppSettings.WideTrailWidthScale)
            or nameof(AppSettings.AirportTrailWidthScale)
            or nameof(AppSettings.UseWideTrajectoryPatterns)
            or nameof(AppSettings.UseAirportTrajectoryPatterns)
            or nameof(AppSettings.ShowGround)
            or nameof(AppSettings.HideGroundTest)
            or nameof(AppSettings.EnableFlightAwareScheduleFilter)
            or nameof(AppSettings.ShowUnmatchedAirborne)
            or nameof(AppSettings.UnmatchedAirborneMode)
            or nameof(AppSettings.ArrivalWindowBeforeMinutes)
            or nameof(AppSettings.ArrivalWindowAfterMinutes)
            or nameof(AppSettings.DepartureWindowBeforeMinutes)
            or nameof(AppSettings.DepartureWindowAfterMinutes)
            or nameof(AppSettings.DepartureClimbThresholdFt)
            or nameof(AppSettings.FinalApproachDistanceNm)
            or nameof(AppSettings.FinalApproachAltitudeFt)
            or nameof(AppSettings.GroundAltitudeThresholdFt)
            or nameof(AppSettings.EnableBroadHelicopterBlock)
            or nameof(AppSettings.GovernmentMilitaryAircraftBlockEnableBit)
            or nameof(AppSettings.EnableHelicopterRegistrationWildcardBlock)
            or nameof(AppSettings.SpecialAircraftRegex)
            or nameof(AppSettings.HelicopterTypeCodeRegex)
            or nameof(AppSettings.HelicopterBlockRegexStrict)
            or nameof(AppSettings.HelicopterBlockRegexBroad)
            or nameof(AppSettings.HelicopterRegistrationWildcardPatterns)
            or nameof(AppSettings.EnableJapan3DMapMode)
            or nameof(AppSettings.EnableJapan3DMapModes)
            or nameof(AppSettings.CesiumIonToken)
            or nameof(AppSettings.MapMode)
            or nameof(AppSettings.PlateauTilesetUrls)
            or nameof(AppSettings.PlateauTilesetUrlsText)
            or nameof(AppSettings.InitialCameraPreset)
            or nameof(AppSettings.BuildingsVisible)
            or nameof(AppSettings.TerrainVisible)
            or nameof(AppSettings.ImageryVisible)
            or nameof(AppSettings.MaxScreenSpaceError)
            or nameof(AppSettings.EnableDynamicScreenSpaceError)
            or nameof(AppSettings.EnableBackgroundCaptureMode)
            or nameof(AppSettings.EnableCesiumWorldSkyControl)
            or nameof(AppSettings.EnableCesiumWorldGlobeLighting)
            or nameof(AppSettings.EnablePlateauBuildings)
            or nameof(AppSettings.EnableGsiTerrain)
            or nameof(AppSettings.EnableWideGsiTerrain)
            or nameof(AppSettings.EnableAirportGsiTerrain)
            or nameof(AppSettings.EnableWideForegroundImageOverlay)
            or nameof(AppSettings.WideForegroundImageRadiusNm)
            or nameof(AppSettings.WideForegroundImageOffsetXNm)
            or nameof(AppSettings.WideForegroundImageOffsetYNm)
            or nameof(AppSettings.WideForegroundImageGain)
            or nameof(AppSettings.WideForegroundImageGainMin)
            or nameof(AppSettings.WideForegroundImageContrast)
            or nameof(AppSettings.WideForegroundImageSaturation)
            or nameof(AppSettings.WideForegroundImageHueDeg)
            or nameof(AppSettings.WideForegroundImageGamma)
            or nameof(AppSettings.WideForegroundImageZoomLevel)
            or nameof(AppSettings.UseSatelliteImagery)
            or nameof(AppSettings.SyncCesiumCamera)
            or nameof(AppSettings.EnableIdleCameraBmpSnapshot)
            or nameof(AppSettings.ReleaseDemCacheDuringIdleSnapshot)
            or nameof(AppSettings.IdleCameraBmpSnapshotSeconds)
            or nameof(AppSettings.TerrainExaggeration)
            or nameof(AppSettings.DemCacheLimit)
            or nameof(AppSettings.WideViewRadiusNm)
            or nameof(AppSettings.AirportViewRadiusNm)
            or nameof(AppSettings.MapGain)
            or nameof(AppSettings.MapGainMin)
            or nameof(AppSettings.MapContrast)
            or nameof(AppSettings.MapSaturation)
            or nameof(AppSettings.MapGamma)
            or nameof(AppSettings.WideMapGain)
            or nameof(AppSettings.WideMapGainMin)
            or nameof(AppSettings.WideMapContrast)
            or nameof(AppSettings.WideMapSaturation)
            or nameof(AppSettings.WideMapGamma)
            or nameof(AppSettings.AirportMapGain)
            or nameof(AppSettings.AirportMapGainMin)
            or nameof(AppSettings.AirportMapContrast)
            or nameof(AppSettings.AirportMapSaturation)
            or nameof(AppSettings.AirportMapGamma)
            or nameof(AppSettings.SkyColor)
            or nameof(AppSettings.SkyBrightness)
            or nameof(AppSettings.SkyBrightnessAuto)
            or nameof(AppSettings.SkyBrightnessDay)
            or nameof(AppSettings.SkyBrightnessNight)
            or nameof(AppSettings.WideInfoFontSize)
            or nameof(AppSettings.AirportInfoFontSize)
            or nameof(AppSettings.ViewpointPlaybackSeconds)
            or nameof(AppSettings.ViewpointPlaybackHoldSeconds)
            or nameof(AppSettings.PlateauTilesetUrl)
            or nameof(AppSettings.GsiStandardImageryUrl)
            or nameof(AppSettings.GsiSatelliteImageryUrl)
            or nameof(AppSettings.GsiDemUrl))
        {
            StaticSceneChanged?.Invoke(this, EventArgs.Empty);
        }

        if (e.PropertyName is nameof(AppSettings.Fr24RawDataRecordingEnableBit)
            or nameof(AppSettings.DerivedDataRecordingEnableBit))
        {
            DataRecordingStatus = BuildDataRecordingModeStatus(IsRunning);
        }

        if (e.PropertyName == nameof(AppSettings.ViewpointOrbitCell))
        {
            _orbitTimerViewpointsCommand.RaiseCanExecuteChanged();
        }

        ConfigureDisabledStatuses();
        QueueSettingsSave();
    }

    private void QueueSettingsSave()
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(QueueSettingsSave);
            return;
        }

        _settingsSaveTimer.Stop();
        _settingsSaveTimer.Start();
    }

    private sealed class EndpointRuntime(string name)
    {
        public string Name { get; } = name;
        public int IntervalSeconds { get; set; } = 1;
        public DateTime LastPoll { get; set; } = DateTime.MinValue;
        public DateTime NextAllowed { get; set; } = DateTime.MinValue;
        public int FailCount { get; set; }
        public string LastError { get; set; } = "";
    }

    private sealed record EndpointDefinition(
        string Name,
        EndpointKind Kind,
        bool Enabled,
        int IntervalSeconds,
        Func<AppSettings, IReadOnlyList<string>> BuildUrls,
        string OffMessage);

    private enum EndpointKind
    {
        AdsbxLike,
        OpenSky,
        Fr24Relay
    }
}
