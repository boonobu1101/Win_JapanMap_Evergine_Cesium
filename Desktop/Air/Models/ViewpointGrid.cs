namespace Win_AirMap.Models;

public static class ViewpointGrid
{
    public const int BasePositionCount = 6;
    public const int AngleVariantCount = 5;
    public const int SlotCount = BasePositionCount * AngleVariantCount;

    public static List<ViewpointRecord?> CreateEmpty()
        => Enumerable.Repeat<ViewpointRecord?>(null, SlotCount).ToList();

    public static List<ViewpointRecord?> Normalize(IReadOnlyList<ViewpointRecord?>? source)
    {
        var output = CreateEmpty();
        if (source is null || source.Count == 0)
        {
            return output;
        }

        if (source.Count == SlotCount)
        {
            for (var i = 0; i < SlotCount; i++)
            {
                output[i] = source[i];
            }

            return output;
        }

        var count = Math.Min(BasePositionCount, source.Count);
        for (var row = 0; row < count; row++)
        {
            output[ToIndex(row, 0)] = source[row];
        }

        return output;
    }

    public static int ToIndex(int basePositionIndex, int angleVariantIndex)
    {
        if (basePositionIndex < 0 || basePositionIndex >= BasePositionCount ||
            angleVariantIndex < 0 || angleVariantIndex >= AngleVariantCount)
        {
            return -1;
        }

        return basePositionIndex * AngleVariantCount + angleVariantIndex;
    }

    public static string GetLabel(int index)
    {
        if (!IsValidIndex(index))
        {
            return "";
        }

        var row = index / AngleVariantCount;
        var column = index % AngleVariantCount;
        return $"{(char)('A' + row)}{column + 1}";
    }

    public static int ParseLabel(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return -1;
        }

        var text = value.Trim();
        if (string.Equals(text, "Manual", StringComparison.OrdinalIgnoreCase))
        {
            return -1;
        }

        var row = char.ToUpperInvariant(text[0]) - 'A';
        if (text.Length == 1)
        {
            return ToIndex(row, 0);
        }

        return int.TryParse(text[1..], out var column)
            ? ToIndex(row, column - 1)
            : -1;
    }

    public static bool IsValidIndex(int index)
        => index >= 0 && index < SlotCount;

    public static bool IsValidBasePosition(int basePosition)
        => basePosition >= 0 && basePosition < BasePositionCount;

    public static ViewpointRecord? Get(IReadOnlyList<ViewpointRecord?>? viewpoints, int index)
        => IsValidIndex(index) && viewpoints is not null && index < viewpoints.Count
            ? viewpoints[index]
            : null;

    public static int CountRecorded(IReadOnlyList<ViewpointRecord?>? viewpoints)
        => viewpoints?.Count(point => point is not null) ?? 0;

    public static bool HasAny(IReadOnlyList<ViewpointRecord?>? viewpoints)
        => viewpoints?.Any(point => point is not null) == true;

    public static IReadOnlyList<ViewpointRecord> Recorded(IReadOnlyList<ViewpointRecord?>? viewpoints)
        => viewpoints?.Where(point => point is not null).Cast<ViewpointRecord>().ToArray() ?? [];
}
