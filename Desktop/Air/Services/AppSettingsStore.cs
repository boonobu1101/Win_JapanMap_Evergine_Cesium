using System.IO;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Win_AirMap.Models;

namespace Win_AirMap.Services;

public static class AppSettingsStore
{
    private const string AppDataRoot = @"D:\_codex";
    private static readonly string[] RequiredBlockedNonAirplaneTypeCodes =
    [
        "B430", "R22", "R44", "R66", "B06", "B06T", "B407", "B212", "B412", "BK17",
        "EC20", "EC25", "EC30", "EC35", "EC45", "AS50", "AS55", "A109", "A119", "A139",
        "A169", "A189", "AW109", "AW119", "AW139", "AW169", "AW189", "H60", "H160", "S76", "S92",
        "BALL", "GLID", "GYRO", "SHIP", "PARA", "PPAR", "ULAC", "UAV", "UHEL",
        "B505", "B429", "AS32", "AS65",
        .. AircraftVisibilityPreFilter.FixedWingBlockTypeCodes
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    public static string DefaultSettingsPath { get; } = BuildDefaultSettingsPath();
    private const string WideTarget = "Wide";
    private const string AirportTarget = "Airport";

    public static AppSettings Load(string? path = null)
    {
        var settingsPath = path ?? DefaultSettingsPath;
        var settings = new AppSettings();
        if (string.IsNullOrWhiteSpace(settingsPath))
        {
            return settings;
        }

        if (File.Exists(settingsPath))
        {
            try
            {
                var json = File.ReadAllText(settingsPath);
                settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
                ApplyLegacyDataRecordingSettings(settings, json);
                ApplyLegacyMapStyleSettings(settings, json);
            }
            catch (JsonException)
            {
                // Keep defaults and continue.
            }
            catch (IOException)
            {
                // Keep defaults and continue.
            }
            catch (UnauthorizedAccessException)
            {
                // Keep defaults and continue.
            }
        }

        EnsureBlockedNonAirplaneTypeCodes(settings);
        settings.WideViewpoints = ViewpointGrid.Normalize(settings.WideViewpoints);
        settings.AirportViewpoints = ViewpointGrid.Normalize(settings.AirportViewpoints);
        LoadViewpointCsv(settings, settingsPath);

        return settings;
    }

    private static void ApplyLegacyDataRecordingSettings(AppSettings settings, string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryReadBool(root, nameof(AppSettings.EnableDataRecording), out var legacyValue))
            {
                return;
            }

            if (!root.TryGetProperty(nameof(AppSettings.Fr24RawDataRecordingEnableBit), out _))
            {
                settings.Fr24RawDataRecordingEnableBit = legacyValue;
            }
            if (!root.TryGetProperty(nameof(AppSettings.DerivedDataRecordingEnableBit), out _))
            {
                settings.DerivedDataRecordingEnableBit = legacyValue;
            }
        }
        catch (JsonException)
        {
            // Main deserialization already succeeded; legacy migration is best effort.
        }
    }

    private static void EnsureBlockedNonAirplaneTypeCodes(AppSettings settings)
    {
        var pattern = settings.HelicopterTypeCodeRegex;
        const string prefix = "^(?:";
        const string suffix = ")$";
        if (!pattern.StartsWith(prefix, StringComparison.Ordinal)
            || !pattern.EndsWith(suffix, StringComparison.Ordinal)
            || pattern.Length <= prefix.Length + suffix.Length)
        {
            return;
        }

        var codes = pattern[prefix.Length..^suffix.Length].Split('|');
        if (codes.Any(code => code.Length == 0 || !code.All(char.IsAsciiLetterOrDigit))) return;
        var existingCodes = codes.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var oldCivil = AircraftVisibilityPreFilter.LegacyCivilBlockTypeCodes;
        if (oldCivil.All(existingCodes.Contains))
        {
            // The order differs between saved profiles. Migrate only the exact
            // old default set, including the AirMap variant with EC55 and S61.
            // Leave custom combinations untouched across repeated saves/loads.
            int oldCount = RequiredBlockedNonAirplaneTypeCodes.Length + oldCivil.Count;
            bool airMap = existingCodes.Contains("EC55") && existingCodes.Contains("S61");
            if (codes.Length == existingCodes.Count && codes.Length == oldCount + (airMap ? 2 : 0)
                && RequiredBlockedNonAirplaneTypeCodes.All(existingCodes.Contains))
            {
                var retained = codes.Where(code => !oldCivil.Contains(code, StringComparer.OrdinalIgnoreCase));
                settings.HelicopterTypeCodeRegex = prefix + string.Join("|", retained) + suffix;
            }
            return;
        }
        var missingCodes = RequiredBlockedNonAirplaneTypeCodes
            .Where(code => !existingCodes.Contains(code))
            .ToArray();
        if (missingCodes.Length == 0) return;
        settings.HelicopterTypeCodeRegex = pattern[..^suffix.Length] + "|" + string.Join("|", missingCodes) + suffix;
    }

    public static void Save(AppSettings settings, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var settingsPath = path ?? DefaultSettingsPath;
        if (string.IsNullOrWhiteSpace(settingsPath))
        {
            return;
        }

        var directory = Path.GetDirectoryName(settingsPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = settingsPath + ".tmp";
        using (var stream = File.Create(tempPath))
        {
            JsonSerializer.Serialize(stream, settings, JsonOptions);
        }

        File.Move(tempPath, settingsPath, true);

        var csvPath = BuildViewpointCsvPath(settingsPath);
        var csvDirectory = Path.GetDirectoryName(csvPath);
        if (!string.IsNullOrWhiteSpace(csvDirectory))
        {
            Directory.CreateDirectory(csvDirectory);
        }

        var csvTempPath = csvPath + ".tmp";
        using (var writer = new StreamWriter(csvTempPath, false))
        {
            writer.WriteLine("Target,Slot,Label,Latitude,Longitude,HeightMeters,HeadingDeg,PitchDeg,RollDeg");
            SaveViewpointRecords(writer, settings.WideViewpoints, WideTarget);
            SaveViewpointRecords(writer, settings.AirportViewpoints, AirportTarget);
        }

        File.Move(csvTempPath, csvPath, true);
    }

    private static void ApplyLegacyMapStyleSettings(AppSettings settings, string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            // Earlier profiles used one switch for all camera angles.
            if (!root.TryGetProperty(nameof(AppSettings.GroundMapLabelsEnableBit),out _))
                settings.GroundMapLabelsEnableBit = settings.EnableGeographicLabels;

            ApplyLegacyMapStyleValue(root, "MapGain", "WideMapGain", "AirportMapGain", value =>
            {
                settings.WideMapGain = value;
            }, value =>
            {
                settings.AirportMapGain = value;
            });
            ApplyLegacyMapStyleValue(root, "MapGainMin", "WideMapGainMin", "AirportMapGainMin", value =>
            {
                settings.WideMapGainMin = value;
            }, value =>
            {
                settings.AirportMapGainMin = value;
            });
            ApplyLegacyMapStyleValue(root, "MapContrast", "WideMapContrast", "AirportMapContrast", value =>
            {
                settings.WideMapContrast = value;
            }, value =>
            {
                settings.AirportMapContrast = value;
            });
            ApplyLegacyMapStyleValue(root, "MapSaturation", "WideMapSaturation", "AirportMapSaturation", value =>
            {
                settings.WideMapSaturation = value;
            }, value =>
            {
                settings.AirportMapSaturation = value;
            });
            ApplyLegacyMapStyleValue(root, "MapGamma", "WideMapGamma", "AirportMapGamma", value =>
            {
                settings.WideMapGamma = value;
            }, value =>
            {
                settings.AirportMapGamma = value;
            });
            ApplyLegacyMapStyleValue(root, "AircraftSize", "WideAircraftSize", "AirportAircraftSize", value =>
            {
                settings.WideAircraftSize = value;
            }, value =>
            {
                settings.AirportAircraftSize = value;
            });
            // Ground aircraft used the same per-view size before dedicated
            // settings existed. Copy those values once for existing profiles.
            if (!root.TryGetProperty(nameof(AppSettings.WideGroundAircraftSize), out _))
            {
                settings.WideGroundAircraftSize = settings.WideAircraftSize;
            }
            if (!root.TryGetProperty(nameof(AppSettings.AirportGroundAircraftSize), out _))
            {
                settings.AirportGroundAircraftSize = settings.AirportAircraftSize;
            }
            ApplyLegacyMapStyleValue(root, "AircraftFarSizePixels", "WideAircraftFarSizePixels", "AirportAircraftFarSizePixels", value =>
            {
                settings.WideAircraftFarSizePixels = value;
            }, value =>
            {
                settings.AirportAircraftFarSizePixels = value;
            });
            ApplyLegacyMapStyleValue(root, "TrailWidthScale", "WideTrailWidthScale", "AirportTrailWidthScale", value =>
            {
                settings.WideTrailWidthScale = value;
            }, value =>
            {
                settings.AirportTrailWidthScale = value;
            });
            ApplyLegacyBoolValue(root, "EnableAirlineStyleMarks", "EnableWideAirlineStyleMarks", "EnableAirportAirlineStyleMarks", value =>
            {
                settings.EnableWideAirlineStyleMarks = value;
            }, value =>
            {
                settings.EnableAirportAirlineStyleMarks = value;
            });

            if (!root.TryGetProperty("ViewpointPlaybackSeconds", out _)
                && TryReadDouble(root, "ViewpointPlaybackMinutes", out var playbackMinutes))
            {
                settings.ViewpointPlaybackSeconds = playbackMinutes * 60;
            }
        }
        catch (JsonException)
        {
            // Legacy migration is best effort; main deserialization already succeeded.
        }
    }

    private static void ApplyLegacyMapStyleValue(
        JsonElement root,
        string legacyPropertyName,
        string widePropertyName,
        string airportPropertyName,
        Action<double> setWide,
        Action<double> setAirport)
    {
        if (!TryReadDouble(root, legacyPropertyName, out var value))
        {
            return;
        }

        if (!root.TryGetProperty(widePropertyName, out _))
        {
            setWide(value);
        }

        if (!root.TryGetProperty(airportPropertyName, out _))
        {
            setAirport(value);
        }
    }

    private static void ApplyLegacyBoolValue(
        JsonElement root,
        string legacyPropertyName,
        string widePropertyName,
        string airportPropertyName,
        Action<bool> setWide,
        Action<bool> setAirport)
    {
        if (!TryReadBool(root, legacyPropertyName, out var value))
        {
            return;
        }

        if (!root.TryGetProperty(widePropertyName, out _))
        {
            setWide(value);
        }

        if (!root.TryGetProperty(airportPropertyName, out _))
        {
            setAirport(value);
        }
    }

    private static bool TryReadDouble(JsonElement root, string propertyName, out double value)
    {
        value = 0;
        if (!root.TryGetProperty(propertyName, out var property))
        {
            return false;
        }

        if (property.ValueKind == JsonValueKind.Number)
        {
            return property.TryGetDouble(out value);
        }

        return property.ValueKind == JsonValueKind.String
            && double.TryParse(property.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryReadBool(JsonElement root, string propertyName, out bool value)
    {
        value = false;
        if (!root.TryGetProperty(propertyName, out var property))
        {
            return false;
        }

        if (property.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            value = property.GetBoolean();
            return true;
        }

        if (property.ValueKind == JsonValueKind.String
            && bool.TryParse(property.GetString(), out var parsed))
        {
            value = parsed;
            return true;
        }

        return false;
    }

    private static string BuildDefaultSettingsPath()
    {
        var root = Directory.Exists(AppDataRoot)
            ? AppDataRoot
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        return Path.Combine(root, "Win_AirMap", "settings.json");
    }

    private static string BuildViewpointCsvPath(string? settingsPath)
    {
        var root = Directory.Exists(AppDataRoot)
            ? AppDataRoot
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        var settingsDirectory = Path.GetDirectoryName(settingsPath);
        var directory = string.IsNullOrWhiteSpace(settingsDirectory)
            ? Path.Combine(root, "Win_AirMap")
            : settingsDirectory;

        var stem = Path.GetFileNameWithoutExtension(settingsPath);
        var baseName = string.IsNullOrWhiteSpace(stem) ? "settings" : stem;
        return Path.Combine(directory, $"{baseName}_viewpoints.csv");
    }

    private static void LoadViewpointCsv(AppSettings settings, string settingsPath)
    {
        var csvPath = BuildViewpointCsvPath(settingsPath);
        if (!File.Exists(csvPath))
        {
            return;
        }

        var wide = ViewpointGrid.CreateEmpty();
        var airport = ViewpointGrid.CreateEmpty();

        try
        {
            foreach (var line in File.ReadLines(csvPath).Skip(1))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                var columns = line.Split(',');
                if (columns.Length < 9)
                {
                    continue;
                }

                if (!TryParseViewpointRow(columns, out var isWide, out var slot, out var viewpoint))
                {
                    continue;
                }

                if (isWide)
                {
                    wide[slot] = viewpoint;
                    continue;
                }

                airport[slot] = viewpoint;
            }
        }
        catch (IOException)
        {
            return;
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }

        settings.WideViewpoints = wide;
        settings.AirportViewpoints = airport;
    }

    private static void SaveViewpointRecords(TextWriter writer, IReadOnlyList<ViewpointRecord?> viewpoints, string target)
    {
        for (var slot = 0; slot < ViewpointGrid.SlotCount; slot++)
        {
            var viewpoint = ViewpointGrid.Get(viewpoints, slot);
            if (viewpoint is null)
            {
                continue;
            }

            writer.WriteLine(string.Join(
                ',',
                target,
                slot.ToString(CultureInfo.InvariantCulture),
                ViewpointGrid.GetLabel(slot),
                Format(viewpoint.Latitude),
                Format(viewpoint.Longitude),
                Format(viewpoint.HeightMeters),
                Format(viewpoint.HeadingDeg),
                Format(viewpoint.PitchDeg),
                Format(viewpoint.RollDeg)));
        }
    }

    private static bool TryParseViewpointRow(
        string[] columns,
        out bool isWide,
        out int slot,
        out ViewpointRecord viewpoint)
    {
        var target = columns[0].Trim();
        isWide = string.Equals(target, WideTarget, StringComparison.OrdinalIgnoreCase);
        if (!isWide && !string.Equals(target, AirportTarget, StringComparison.OrdinalIgnoreCase))
        {
            slot = -1;
            viewpoint = new ViewpointRecord();
            return false;
        }

        if (!int.TryParse(columns[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out slot))
        {
            slot = ViewpointGrid.ParseLabel(columns[2]);
        }

        if (!ViewpointGrid.IsValidIndex(slot))
        {
            viewpoint = new ViewpointRecord();
            return false;
        }

        if (!double.TryParse(columns[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
            || !double.TryParse(columns[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon)
            || !double.TryParse(columns[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var height)
            || !double.TryParse(columns[6], NumberStyles.Float, CultureInfo.InvariantCulture, out var heading)
            || !double.TryParse(columns[7], NumberStyles.Float, CultureInfo.InvariantCulture, out var pitch)
            || !double.TryParse(columns[8], NumberStyles.Float, CultureInfo.InvariantCulture, out var roll))
        {
            viewpoint = new ViewpointRecord();
            return false;
        }

        viewpoint = new ViewpointRecord
        {
            Latitude = lat,
            Longitude = lon,
            HeightMeters = height,
            HeadingDeg = heading,
            PitchDeg = pitch,
            RollDeg = roll
        };
        return true;
    }

    private static string Format(double value)
        => value.ToString("0.########", CultureInfo.InvariantCulture);
}
