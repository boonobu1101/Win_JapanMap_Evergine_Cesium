using System.IO;
using System.Text;
using Win_AirMap.Models;

namespace Win_AirMap.Services;

public sealed class YouTubeChatCameraCommandReader
{
    private readonly HashSet<string> _seenMessageIds = new(StringComparer.OrdinalIgnoreCase);
    private string _path = "";
    private long _position;
    private string _pendingLine = "";
    private bool _initialized;

    public IReadOnlyList<YouTubeChatCameraMessage> ReadNewMessages(AppSettings settings, out string status)
    {
        status = "";
        var path = settings.YouTubeChatCameraCommandFile;
        if (string.IsNullOrWhiteSpace(path))
        {
            Reset();
            status = "command file is not set";
            return [];
        }

        path = path.Trim();
        if (!File.Exists(path))
        {
            ResetForPath(path);
            status = "waiting command file";
            return [];
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (!_initialized || !string.Equals(_path, path, StringComparison.OrdinalIgnoreCase))
            {
                ResetForPath(path);
                _position = stream.Length;
                _initialized = true;
                status = "watching command file";
                return [];
            }

            if (stream.Length < _position)
            {
                _position = 0;
                _pendingLine = "";
            }

            if (stream.Length == _position)
            {
                return [];
            }

            var unreadBytes = stream.Length - _position;
            if (unreadBytes > int.MaxValue)
            {
                _position = stream.Length;
                status = "command file skipped oversized backlog";
                return [];
            }

            stream.Position = _position;
            var buffer = new byte[(int)unreadBytes];
            var read = stream.Read(buffer, 0, buffer.Length);
            _position = stream.Position;
            if (read <= 0)
            {
                return [];
            }

            var text = _pendingLine + Encoding.UTF8.GetString(buffer, 0, read);
            var hasCompleteLastLine = text.EndsWith('\n') || text.EndsWith('\r');
            var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            if (!hasCompleteLastLine && lines.Length > 0)
            {
                _pendingLine = lines[^1];
                lines = lines[..^1];
            }
            else
            {
                _pendingLine = "";
            }

            return lines
                .Select(ParseMessage)
                .Where(message => message is not null)
                .Cast<YouTubeChatCameraMessage>()
                .Where(IsNewMessage)
                .ToArray();
        }
        catch (ArgumentException ex)
        {
            status = "command file error: " + ex.Message;
            return [];
        }
        catch (IOException ex)
        {
            status = "command file error: " + ex.Message;
            return [];
        }
        catch (UnauthorizedAccessException ex)
        {
            status = "command file error: " + ex.Message;
            return [];
        }
    }

    public void Reset()
    {
        _path = "";
        _position = 0;
        _pendingLine = "";
        _initialized = false;
        _seenMessageIds.Clear();
    }

    private void ResetForPath(string path)
    {
        _path = path;
        _position = 0;
        _pendingLine = "";
        _initialized = false;
        _seenMessageIds.Clear();
    }

    private static YouTubeChatCameraMessage? ParseMessage(string line)
        => YouTubeChatCameraCommandParser.TryParseLine(line, out var message) ? message : null;

    private bool IsNewMessage(YouTubeChatCameraMessage message)
    {
        if (string.IsNullOrWhiteSpace(message.MessageId))
        {
            return true;
        }

        if (!_seenMessageIds.Add(message.MessageId.Trim()))
        {
            return false;
        }

        if (_seenMessageIds.Count > 2000)
        {
            _seenMessageIds.Clear();
            _seenMessageIds.Add(message.MessageId.Trim());
        }

        return true;
    }
}
