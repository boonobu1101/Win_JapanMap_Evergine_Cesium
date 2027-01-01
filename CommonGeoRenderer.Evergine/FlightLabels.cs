using System.Numerics;

namespace CommonGeoRenderer.Native;

internal sealed partial class TerrainPass
{
    private readonly record struct LabelText(string Key,string Label,Vector4 Colour,int PrimaryRows=1);
    private (int Index,float Advance) fallbackGlyph;

    private (int Index,float Advance) Glyph(char c)
    {
        if (glyphs.TryGetValue(c,out var cached)) return cached;
        if (glyphs.Count==1024) return fallbackGlyph;
        var glyph = Rasterize!(c);
        int slot = glyphs.Count;
        if (slot%32==0) FlushGlyphs();
        glyphRow ??= new byte[32*1024];
        if (firstNewGlyph<0) firstNewGlyph=slot;
        for (int row=0;row<32;row++)
            Buffer.BlockCopy(glyph.Alpha,row*32,glyphRow,row*1024+(slot%32)*32,32);
        if (slot==0) fallbackGlyph=(slot,glyph.Advance);
        return glyphs[c] = (slot,glyph.Advance);
    }

    // Compare only rectangles sharing a screen band. A label spanning several
    // bands reserves each one, preserving exact edge tests and placement order.
    private bool ReserveLabel(float left,float top,float right,float bottom)
    {
        const int bandHeight = 96;
        int first = (int)top / bandHeight, last = (int)bottom / bandHeight;
        while (occupiedBands.Count <= last) occupiedBands.Add([]);
        var test = new Vector4(left,top,-right,-bottom);
        for (int i=first;i<=last;i++)
            foreach (var box in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(occupiedBands[i]))
                if (Vector4.LessThanAll(test,box)) return false;
        for (int i=first;i<=last;i++)
            occupiedBands[i].Add(new(right,bottom,-left,-top));
        return true;
    }

    private void AddLabel(LabelText info, Vector4 start, Vector4 end, float rate, Vector4 clip,
        float fromAlpha, float toAlpha, bool geographic = false, float gap = 14)
    {
        if (Rasterize == null || clip.W <= 0 || string.IsNullOrWhiteSpace(info.Label)) return;
        float x = (clip.X/clip.W+1)*size/2, y = (1-clip.Y/clip.W)*height/2;
        float font = geographic ? Math.Clamp(Style.GeographicFont,4,40) : Math.Clamp(Style.Font,8,40);
        // Measure and paint from spans. Reuse the common short label's glyphs;
        // longer text falls back to atlas lookups without a length or row limit.
        var label = info.Label.AsSpan();
        Span<(int Index,float Advance)> measured = stackalloc (int,float)[Math.Min(label.Length,128)];
        float Font(int i) => !geographic && Style.Readable && i>=info.PrimaryRows ? Math.Max(8,font*.75f) : font;
        float w=0,h=0;
        int line=0, glyphIndex=0;
        foreach (var range in label.Split('\n'))
        {
            var row = label[range].Trim();
            if (row.IsEmpty) continue;
            float widthPx=0, rowFont=Font(line++);
            foreach (char ch in row)
            {
                var glyph=Glyph(ch);
                if (glyphIndex<measured.Length) measured[glyphIndex++]=glyph;
                widthPx+=glyph.Advance*rowFont/22;
            }
            w=Math.Max(w,widthPx);
            h+=rowFont*1.26f;
        }
        if (line==0) return;
        float dx=0,dy=0;
        var slots = geographic ? previousPlaceSlots : previousSlots;
        int preferred = Style.StableLabels ? slots.GetValueOrDefault(info.Key) : 0;
        bool placed = false;
        for (int attempt=0;attempt<8;attempt++)
        {
            int slot=(preferred+attempt)%8;
            (dx,dy) = slot switch
            {
                0 => (-w/2,-h-gap), 1 => (-w/2,gap), 2 => (gap,-h/2), 3 => (-w-gap,-h/2),
                4 => (gap+3,-h-gap-3), 5 => (-w-gap-3,-h-gap-3), 6 => (gap+3,gap+3), _ => (-w-gap-3,gap+3)
            };
            var box=new Vector4(x+dx-2,y+dy-2,x+dx+w+2,y+dy+h+2);
            if (box.X<0 || box.Y<0 || box.Z>size || box.W>height) continue;
            if (!ReserveLabel(box.X,box.Y,box.Z,box.W)) continue;
            slots[info.Key]=slot;
            placed=true;
            break;
        }
        if (!placed) return;
        LabelCount++;
        var b = end with { W=rate };
        if (!geographic)
            text.Add(start with { W=3 },b,info.Colour with { W=PoseOpacity(.68f*fromAlpha,.68f*toAlpha) },
                new(Math.Clamp(0,dx,dx+w),Math.Clamp(0,dy,dy+h),1,0),default);
        float rowY=dy, alpha=PoseOpacity(fromAlpha,toAlpha);
        line=glyphIndex=0;
        foreach (var range in label.Split('\n'))
        {
            var row=label[range].Trim();
            if (row.IsEmpty) continue;
            float rowFont=Font(line), unit=rowFont/22, cursor=dx;
            var color=Style.Readable && line>=info.PrimaryRows ? Vector4.One : info.Colour;
            line++;
            foreach (char ch in row)
            {
                var (slot,advance)=glyphIndex<measured.Length ? measured[glyphIndex++] : Glyph(ch);
                if (!char.IsWhiteSpace(ch))
                    text.Add(start with { W=1 },b,color with { W=alpha },
                        new(cursor-unit*3,rowY-unit*2,32*unit,32*unit),
                        new((slot%32)/32f,(slot/32)/32f,1/32f,1/32f));
                cursor+=advance*unit;
            }
            rowY+=rowFont*1.26f;
        }
    }
}
