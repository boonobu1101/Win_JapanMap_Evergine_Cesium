namespace CommonGeoRenderer;

public static class TerrainExtent
{
    public const int Margin = 128;
    public const int Width = TerrainView.Size + 2 * Margin;
    public static int ParentLevel(int level) => Math.Max(2, level - 3);

    // Pixel centres stay at native resolution across the central 768 samples.
    public static int Sample(int index, int level)
    {
        int inner = index - Margin;
        if (inner >= 0 && inner < TerrainView.Size) return inner;
        int k = inner < 0 ? -inner : inner - TerrainView.Size + 1;
        int radius = 360 << (level - ParentLevel(level));
        int offset = k + (radius - TerrainView.Size / 2 - Margin) * k * k / (Margin * Margin);
        return inner < 0 ? -offset : TerrainView.Size - 1 + offset;
    }

    public static (int East, int North) Offset(TerrainView origin, TerrainView target)
    {
        var a = origin.Origin();
        var b = (target with { Zoom = origin.Level }).Origin();
        return (b.Left - a.Left, a.Top - b.Top);
    }
}
