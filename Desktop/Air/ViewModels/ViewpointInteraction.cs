namespace Win_AirMap.ViewModels;

public enum ViewpointTarget
{
    Wide,
    Airport
}

public enum ViewpointActionKind
{
    Record,
    Delete,
    DeleteSelected,
    Play,
    PlayColumn,
    Orbit360,
    Orbit360Timer,
    Stop,
    Select
}

public sealed record ViewpointActionRequest(ViewpointActionKind Kind, ViewpointTarget? Target = null, int? ViewpointIndex = null);
