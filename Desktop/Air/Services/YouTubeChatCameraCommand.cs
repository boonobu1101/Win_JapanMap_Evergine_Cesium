using Win_AirMap.Models;

namespace Win_AirMap.Services;

public enum YouTubeChatCameraCommandKind
{
    MoveCamera,
    StopViewpoints
}

public sealed record YouTubeChatCameraMessage(
    string MessageId,
    string Text,
    string Author,
    bool IsOwner,
    bool IsModerator,
    DateTime? TimestampLocal);

public sealed record YouTubeChatCameraCommand(
    YouTubeChatCameraCommandKind Kind,
    RemoteViewTarget Target,
    int ViewpointIndex,
    string ViewpointLabel,
    YouTubeChatCameraMessage SourceMessage)
{
    public static YouTubeChatCameraCommand Move(
        RemoteViewTarget target,
        int viewpointIndex,
        YouTubeChatCameraMessage sourceMessage)
        => new(
            YouTubeChatCameraCommandKind.MoveCamera,
            target,
            viewpointIndex,
            ViewpointGrid.GetLabel(viewpointIndex),
            sourceMessage);

    public static YouTubeChatCameraCommand Stop(YouTubeChatCameraMessage sourceMessage)
        => new(
            YouTubeChatCameraCommandKind.StopViewpoints,
            RemoteViewTarget.Both,
            -1,
            "",
            sourceMessage);
}
