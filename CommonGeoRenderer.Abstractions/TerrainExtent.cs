namespace CommonGeoRenderer;

public static class TerrainExtent
{
    public const int Margin = 128;
    public const int Width = TerrainView.Size + 2 * Margin;
    public static int MiddleLevel(int level)=>Math.Max(2,level-(level>=10?1:3));
    public static int MiddleSize(int level)=>level>=10?3072:TerrainView.Size;
    public static int ParentLevel(int level) => Math.Max(2,level-(level>=11?3:3));
    public static int ParentSize(int level)=>level>=11?3072:TerrainView.Size;

    // Pixel centres stay at native resolution across the central 768 samples.
    public static int Sample(int index, int level)
    {
        int inner = index - Margin;
        if (inner >= 0 && inner < TerrainView.Size) return inner;
        int k = inner < 0 ? -inner : inner - TerrainView.Size + 1;
        int radius = 360 << (level - ParentLevel(level)+(level>=11?2:0));
        // Preserve a fine transition next to the central map and spend only the
        // outermost rings on the horizon. Use long for the quartic term.
        long squared=k*k,den=Margin*Margin;
        int excess=radius-TerrainView.Size/2-Margin;
        int offset=k+(int)(level>=11
            ? (excess/5*squared/den + (excess-excess/5)*squared*squared/(den*den))
            : excess*squared/den);
        return inner < 0 ? -offset : TerrainView.Size - 1 + offset;
    }

    public static (int East, int North) Offset(TerrainView origin, TerrainView target)
    {
        var a = origin.Origin();
        var b = (target with { Zoom = origin.Level }).Origin();
        return (b.Left - a.Left, a.Top - b.Top);
    }
}
