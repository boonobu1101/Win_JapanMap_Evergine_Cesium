using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// Standalone .NET client. No WPF, renderer, satellite decoder or JapanMap dependency.
namespace Himawari.Link;

public readonly record struct CloudRegion(double West, double South, double East, double North, int Width, int Height)
{
    public static CloudRegion Point(double longitude, double latitude) =>
        new(longitude - .00001, latitude - .00001, longitude + .00001, latitude + .00001, 1, 1);
}

public readonly record struct CloudSample(double TopMetres, double ThicknessMetres, double Brightness, double Density);
public readonly record struct WeatherSample(double Rain, double Snow, double EastMetresPerSecond, double NorthMetresPerSecond);

public sealed record CloudReply(string Status, string? Frame, DateTimeOffset ObservedAt,
    string? HeightMode, string? Source, CloudRegion Region, byte[] Rgba,
    byte[]? Weather = null, bool WeatherAvailable = false, bool WindAvailable = false)
{
    // For a point or grid cell. Null means no observation. A dry grid can omit
    // its entire weather raster. Its winds are then unavailable at cell level.
    public WeatherSample? SampleWeather(int column = 0, int row = 0)
    {
        if (Status != "ok" || !WeatherAvailable) return null;
        if ((uint)column >= Region.Width || (uint)row >= Region.Height) throw new ArgumentOutOfRangeException();
        if (Weather == null) return new WeatherSample();
        int i = 4 * (row * Region.Width + column);
        return new(Weather[i] / 255d, Weather[i+1] / 255d,
            (Weather[i+2] - 128) * .25, (Weather[i+3] - 128) * .25);
    }

    public CloudSample Sample(int column = 0, int row = 0)
    {
        if (Status != "ok" || Rgba.Length == 0) throw new InvalidOperationException("雲の画素が返されていません。");
        if ((uint)column >= Region.Width || (uint)row >= Region.Height) throw new ArgumentOutOfRangeException();
        int i = 4 * (row * Region.Width + column);
        // Clear cells may carry non-zero height defaults in the satellite raster.
        if (Rgba[i+3] == 0) return default;
        return new(Rgba[i] * (20000d / 255), Rgba[i+1] * (12000d / 255),
            Rgba[i+2] / 255d, Rgba[i+3] / 255d);
    }
}

public sealed class HimawariCloudClient(string pipeName = "Win_Hima_Air.Clouds.v1")
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private sealed record Header(int Version, string Status, string? Frame, DateTimeOffset? ObservedAt,
        double West, double South, double East, double North, int Width, int Height, int ByteLength,
        string? Source, string? HeightMode, int WeatherByteLength, bool WeatherAvailable, bool WindAvailable);

    // Supply ifFrame only if the caller still holds pixels for this exact rectangle and size.
    public async Task<CloudReply> RequestAsync(CloudRegion region, string? ifFrame, CancellationToken token,
        bool includeWeather = false, bool weatherOnly = false, bool enhanceVisible = false)
    {
        includeWeather |= weatherOnly;
        var r = region;
        if (r.Width is < 1 or > 1024 || r.Height is < 1 or > 1024 ||
            !(r.West >= -180 && r.West < r.East && r.East <= 180 &&
              r.South >= -90 && r.South < r.North && r.North <= 90))
            throw new ArgumentOutOfRangeException(nameof(region));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        var ct = deadline.Token;
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
        await pipe.ConnectAsync(2000, ct).ConfigureAwait(false);
        var request = JsonSerializer.SerializeToUtf8Bytes(new { version = 1, r.West, r.South,
            r.East, r.North, r.Width, r.Height, ifFrame, includeWeather, weatherOnly, enhanceVisible }, Json);
        await pipe.WriteAsync(request, ct).ConfigureAwait(false);
        await pipe.WriteAsync(new byte[] { 10 }, ct).ConfigureAwait(false);

        // The first read can already contain binary pixels. A StreamReader would lose them.
        var buffer = new byte[16 * 1024];
        int used = 0, end;
        do
        {
            if (used == buffer.Length) throw new InvalidDataException("雲の応答ヘッダーが長すぎます。");
            int n = await pipe.ReadAsync(buffer.AsMemory(used), ct).ConfigureAwait(false);
            if (n == 0) throw new EndOfStreamException();
            end = Array.IndexOf(buffer, (byte)10, used, n);
            used += n;
        } while (end < 0);

        var h = JsonSerializer.Deserialize<Header>(buffer.AsSpan(0, end), Json);
        if (h == null || h.Version != 1 || h.Status is not ("ok" or "unchanged" or "outside" or "unavailable" or "invalid" or "error"))
            throw new InvalidDataException("未対応の雲データです。");
        int length = h.Status == "ok" ? r.Width * r.Height * 4 : 0;
        int first = used - end - 1;
        // Older peers may still send the cloud field in weather-only mode.
        if ((h.ByteLength != length && !(weatherOnly && h.ByteLength == 0)) ||
            (h.WeatherByteLength != 0 && (!includeWeather || !h.WeatherAvailable || h.WeatherByteLength != length)) ||
            first > h.ByteLength + h.WeatherByteLength || (h.Status == "unchanged" && h.Frame != ifFrame))
            throw new InvalidDataException("雲のデータ長または識別子が一致しません。");
        if (h.Status is "ok" or "unchanged" &&
            (string.IsNullOrEmpty(h.Frame) || h.ObservedAt == null || h.ObservedAt.Value.Offset != TimeSpan.Zero ||
             r != new CloudRegion(h.West, h.South, h.East, h.North, h.Width, h.Height)))
            throw new InvalidDataException("雲の応答範囲または観測時刻が不正です。");

        // Both rasters can be packed into the first read for small regions.
        async Task<byte[]> Receive(int count)
        {
            if (count == 0) return Array.Empty<byte>();
            var target = GC.AllocateUninitializedArray<byte>(count);
            int copied = Math.Min(count, first);
            buffer.AsSpan(used - first, copied).CopyTo(target);
            first -= copied;
            await pipe.ReadExactlyAsync(target.AsMemory(copied), ct).ConfigureAwait(false);
            return target;
        }
        var pixels = await Receive(h.ByteLength).ConfigureAwait(false);
        var weather = h.WeatherByteLength == 0 ? null : await Receive(h.WeatherByteLength).ConfigureAwait(false);
        return new(h.Status, h.Frame, h.ObservedAt ?? default, h.HeightMode, h.Source, r, pixels,
            weather, h.WeatherAvailable, h.WindAvailable);
    }
}
