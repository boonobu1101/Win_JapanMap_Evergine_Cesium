using System.Text.Json;
using Win_AirMap.Models;
using Win_AirMap.ViewModels;

namespace Win_AirMap.Services;

public enum RemoteViewTarget
{
    Wide,
    Airport,
    Both
}

public enum RemoteRenderResetMode
{
    Render,
    WebViewHard
}

public sealed record RemoteViewpointSummary(
    int Index,
    string Label,
    ViewpointRecord? Wide,
    ViewpointRecord? Airport);

public sealed record RemoteControlSnapshot(
    DateTimeOffset GeneratedAt,
    bool Enabled,
    string Status,
    int Port,
    string Url,
    double ViewpointOrbitSeconds,
    double ViewpointOrbitTimerMinutes,
    string ViewpointOrbitCell,
    IReadOnlyList<RemoteViewpointSummary> Viewpoints);

public sealed record RemoteViewpointSelectRequest(string? Target = null, int Index = 0, double? Seconds = null);

public sealed record RemoteManualCameraRequest(string? Target = null, string? Action = null, double Amount = 1);

public sealed record RemoteOrbit360Request(int? Index = null, double? Seconds = null);

public sealed record RemoteOrbit360TimerRequest(int? Index = null, double? IntervalMinutes = null, double? Seconds = null);

public sealed record RemoteScreenshotRequest(string? Target = null);

public sealed record RemoteRenderResetRequest(string? Target = null);

public sealed record RemoteScreenshotResponse(
    string CaptureId,
    string Target,
    long ByteLength,
    string FilePath,
    string DownloadUrl,
    DateTimeOffset CapturedAt);

public sealed record RemoteUploadResponse(
    string FileName,
    long ByteLength,
    string FilePath,
    DateTimeOffset SavedAt);

public sealed record RemoteSettingDescriptor(
    string Name,
    string Label,
    string Kind,
    object? Value,
    double? Minimum = null,
    double? Maximum = null,
    double? Step = null,
    IReadOnlyList<string>? Options = null);

public sealed record RemoteAirportTourSnapshot(
    bool Available,
    bool Running,
    bool Switching,
    string CurrentAirport,
    string NextAirport,
    IReadOnlyList<RemoteSettingDescriptor> Settings)
{
    public static RemoteAirportTourSnapshot Unavailable { get; } =
        new(false, false, false, "", "", []);
}

public sealed record RemoteAirportTourSettingsRequest(
    IReadOnlyDictionary<string, JsonElement>? Settings = null);

public sealed record RemoteAirportTourControlRequest(string? Action = null);

public interface IRemoteControlHost
{
    Task<RemoteControlSnapshot> GetRemoteSnapshotAsync(string status, string url, CancellationToken cancellationToken);

    Task SelectRemoteViewpointAsync(
        RemoteViewTarget target,
        int index,
        double? seconds,
        CancellationToken cancellationToken);

    Task MoveRemoteCameraAsync(
        RemoteViewTarget target,
        string action,
        double amount,
        CancellationToken cancellationToken);

    Task PlayRemoteOrbit360Async(
        int? index,
        double? seconds,
        CancellationToken cancellationToken);

    Task StartRemoteOrbit360TimerAsync(
        int? index,
        double? intervalMinutes,
        double? seconds,
        CancellationToken cancellationToken);

    Task StopRemoteViewpointsAsync(CancellationToken cancellationToken);

    Task ResetRemoteRenderAsync(
        RemoteViewTarget target,
        RemoteRenderResetMode mode,
        CancellationToken cancellationToken);

    Task RestartRemoteAppAsync(CancellationToken cancellationToken);

    Task<byte[]?> CaptureRemoteScreenshotAsync(
        RemoteViewTarget target,
        CancellationToken cancellationToken);

    Task<RemoteAirportTourSnapshot> GetRemoteAirportTourAsync(CancellationToken cancellationToken)
        => Task.FromResult(RemoteAirportTourSnapshot.Unavailable);

    Task<RemoteAirportTourSnapshot> UpdateRemoteAirportTourAsync(
        RemoteAirportTourSettingsRequest request,
        CancellationToken cancellationToken)
        => Task.FromResult(RemoteAirportTourSnapshot.Unavailable);

    Task<RemoteAirportTourSnapshot> ControlRemoteAirportTourAsync(
        string action,
        CancellationToken cancellationToken)
        => Task.FromException<RemoteAirportTourSnapshot>(
            new NotSupportedException("airport tour remote control is unavailable"));

    Task RestartRemoteFr24Async(CancellationToken cancellationToken)
        => Task.FromException(new NotSupportedException("FR24 restart is unavailable"));
}
