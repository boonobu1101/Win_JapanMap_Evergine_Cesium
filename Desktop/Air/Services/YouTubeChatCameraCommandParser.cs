using System.Text.Json;
using System.Text.RegularExpressions;
using Win_AirMap.Models;

namespace Win_AirMap.Services;

public static class YouTubeChatCameraCommandParser
{
    private static readonly Regex CameraCommandRegex = new(
        @"^\s*(?:(?<target>wide|airport|both)\s+)?!?\s*camera(?:\s+is)?\s+(?<label>[A-Fa-f][1-5])\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ShortTargetCommandRegex = new(
        @"^\s*!(?<target>wide|airport|both)\s+(?<label>[A-Fa-f][1-5])\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex StopCommandRegex = new(
        @"^\s*!?(?:viewstop|view\s+stop|camera\s+stop|stop\s+viewpoints?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static bool TryParseLine(string line, out YouTubeChatCameraMessage message)
    {
        message = new YouTubeChatCameraMessage("", "", "", false, false, null);
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        var text = line.Trim();
        if (text.StartsWith('{'))
        {
            try
            {
                using var document = JsonDocument.Parse(text, new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip
                });

                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }

                message = ParseJsonMessage(document.RootElement);
                return !string.IsNullOrWhiteSpace(message.Text);
            }
            catch (JsonException)
            {
                return false;
            }
        }

        message = new YouTubeChatCameraMessage("", text, "", false, false, null);
        return true;
    }

    public static bool TryParseCommand(
        YouTubeChatCameraMessage message,
        AppSettings settings,
        out YouTubeChatCameraCommand command,
        out string reason)
    {
        command = YouTubeChatCameraCommand.Stop(message);
        reason = "";

        if (!IsAuthorAllowed(message, settings, out reason))
        {
            return false;
        }

        var text = message.Text ?? "";
        if (StopCommandRegex.IsMatch(text))
        {
            command = YouTubeChatCameraCommand.Stop(message);
            return true;
        }

        var match = CameraCommandRegex.Match(text);
        if (!match.Success)
        {
            match = ShortTargetCommandRegex.Match(text);
        }

        if (!match.Success)
        {
            reason = "not a camera command";
            return false;
        }

        var label = match.Groups["label"].Value;
        var index = ViewpointGrid.ParseLabel(label);
        if (!ViewpointGrid.IsValidIndex(index))
        {
            reason = "viewpoint label is invalid";
            return false;
        }

        var targetText = match.Groups["target"].Success
            ? match.Groups["target"].Value
            : settings.YouTubeChatCameraTarget;
        var target = ParseTarget(targetText, RemoteViewTarget.Both);
        command = YouTubeChatCameraCommand.Move(target, index, message);
        return true;
    }

    public static RemoteViewTarget ParseTarget(string? value, RemoteViewTarget fallback)
    {
        return (value ?? "").Trim().ToLowerInvariant() switch
        {
            "wide" or "widearea" or "wide_area" => RemoteViewTarget.Wide,
            "airport" or "air" or "haneda" => RemoteViewTarget.Airport,
            "both" or "all" => RemoteViewTarget.Both,
            _ => fallback
        };
    }

    private static YouTubeChatCameraMessage ParseJsonMessage(JsonElement root)
    {
        var snippet = TryGetObject(root, "snippet");
        var authorDetails = TryGetObject(root, "authorDetails");
        var messageId = GetString(root, "id")
            ?? GetString(root, "messageId")
            ?? GetString(root, "chatId")
            ?? "";
        var text = GetString(root, "text")
            ?? GetString(root, "message")
            ?? GetString(root, "messageText")
            ?? GetString(root, "displayMessage")
            ?? GetString(snippet, "displayMessage")
            ?? GetString(snippet, "textMessageDetails", "messageText")
            ?? "";
        var author = GetString(root, "author")
            ?? GetString(root, "authorName")
            ?? GetString(root, "userName")
            ?? GetString(authorDetails, "displayName")
            ?? "";
        var isOwner = GetBool(root, "isOwner")
            ?? GetBool(authorDetails, "isChatOwner")
            ?? false;
        var isModerator = GetBool(root, "isModerator")
            ?? GetBool(authorDetails, "isChatModerator")
            ?? false;
        var timestamp = GetDateTime(root, "timestamp")
            ?? GetDateTime(root, "publishedAt")
            ?? GetDateTime(snippet, "publishedAt");

        return new YouTubeChatCameraMessage(
            messageId.Trim(),
            text.Trim(),
            author.Trim(),
            isOwner,
            isModerator,
            timestamp);
    }

    private static bool IsAuthorAllowed(
        YouTubeChatCameraMessage message,
        AppSettings settings,
        out string reason)
    {
        reason = "";
        var allowedUsers = SplitList(settings.YouTubeChatCameraAllowedUsers);
        if (allowedUsers.Count == 0)
        {
            return true;
        }

        if (message.IsOwner)
        {
            return true;
        }

        if (settings.YouTubeChatCameraAllowModerators && message.IsModerator)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(message.Author)
            && allowedUsers.Contains(message.Author.Trim()))
        {
            return true;
        }

        reason = "author is not allowed";
        return false;
    }

    private static HashSet<string> SplitList(string? value)
    {
        return (value ?? "")
            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static JsonElement? TryGetObject(JsonElement? element, string propertyName)
    {
        if (element is not { ValueKind: JsonValueKind.Object } root)
        {
            return null;
        }

        return root.TryGetProperty(propertyName, out var child) && child.ValueKind == JsonValueKind.Object
            ? child
            : null;
    }

    private static string? GetString(JsonElement? element, string propertyName)
    {
        if (element is not { ValueKind: JsonValueKind.Object } root ||
            !root.TryGetProperty(propertyName, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null
        };
    }

    private static string? GetString(JsonElement? element, string objectPropertyName, string childPropertyName)
        => TryGetObject(element, objectPropertyName) is { } child
            ? GetString(child, childPropertyName)
            : null;

    private static bool? GetBool(JsonElement? element, string propertyName)
    {
        if (element is not { ValueKind: JsonValueKind.Object } root ||
            !root.TryGetProperty(propertyName, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(value.GetString(), out var parsed) => parsed,
            _ => null
        };
    }

    private static DateTime? GetDateTime(JsonElement? element, string propertyName)
    {
        var text = GetString(element, propertyName);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return DateTimeOffset.TryParse(text, out var parsed)
            ? parsed.LocalDateTime
            : null;
    }
}
