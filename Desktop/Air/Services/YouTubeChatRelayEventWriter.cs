using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Win_AirMap.Models;

namespace Win_AirMap.Services;

public sealed record YouTubeChatRelayEvent(
    string EventId,
    string EventType,
    DateTime TimestampLocal,
    string Message,
    string AircraftKey = "",
    string Flight = "",
    string Icao = "",
    string Reg = "",
    string TypeCode = "",
    string DisplayState = "",
    double? DistanceNm = null,
    double? AltitudeFt = null,
    double? GroundSpeedKt = null,
    double? VRateFtMin = null,
    string RouteText = "",
    string ScheduleTimeText = "",
    string RunwayText = "",
    string Source = "Win_JapanMap");

public sealed class YouTubeChatRelayEventWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly object _sync = new();

    public void Write(AppSettings settings, YouTubeChatRelayEvent relayEvent)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(relayEvent);

        if (!settings.EnableYouTubeChatRelayEvents)
        {
            return;
        }

        var path = settings.YouTubeChatRelayEventFile;
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var line = JsonSerializer.Serialize(relayEvent, JsonOptions);
            lock (_sync)
            {
                File.AppendAllText(path, line + Environment.NewLine);
            }
        }
        catch (ArgumentException)
        {
        }
        catch (IOException)
        {
        }
        catch (NotSupportedException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public static string BuildEventId(string eventType, string key, DateTime timestamp)
    {
        var safeType = string.IsNullOrWhiteSpace(eventType) ? "event" : eventType.Trim();
        var safeKey = string.IsNullOrWhiteSpace(key) ? "unknown" : key.Trim();
        return string.Join(
            '-',
            safeType,
            safeKey,
            timestamp.ToUniversalTime().ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture));
    }
}
