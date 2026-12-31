using System.Numerics;

namespace CommonGeoRenderer.Native;

internal sealed partial class TerrainPass
{
    private (int Index,float Advance) Glyph(char c)
    {
        if (glyphs.TryGetValue(c,out var cached)) return cached;
        if (glyphs.Count==1024) return glyphs.Values.First();
        var glyph = Rasterize!(c);
        int slot = glyphs.Count;
        fontData ??= new byte[1024*1024];
        for (int row=0;row<32;row++)
            Buffer.BlockCopy(glyph.Alpha,row*32,fontData,((slot/32)*32+row)*1024+(slot%32)*32,32);
        fontDirty = true;
        return glyphs[c] = (slot,glyph.Advance);
    }

    private void AddLabel(string key, AircraftDecoration info, Vector4 start, Vector4 end, float rate, Vector4 clip,
        float fromAlpha, float toAlpha, bool geographic = false, float gap = 14)
    {
        if (Rasterize == null || clip.W <= 0 || string.IsNullOrWhiteSpace(info.Label)) return;
        float x = (clip.X/clip.W+1)*size/2, y = (1-clip.Y/clip.W)*height/2;
        float font = geographic ? Math.Clamp(Style.GeographicFont,4,40) : Math.Clamp(Style.Font,8,40);
        var rows = info.Label.Split('\n',StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (rows.Length == 0) return;
        float Font(int i) => !geographic && Style.Readable && i>=info.PrimaryRows ? Math.Max(8,font*.75f) : font;
        float w=0,h=0;
        for (int i=0;i<rows.Length;i++)
        {
            float widthPx=0;
            foreach (var ch in rows[i]) widthPx+=Glyph(ch).Advance*Font(i)/22;
            w=Math.Max(w,widthPx);
            h+=Font(i)*1.26f;
        }
        float dx=0,dy=0;
        int preferred = Style.StableLabels ? previousSlots.GetValueOrDefault(key) : 0;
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
            bool collision=false;
            foreach (var other in occupied)
                if (box.X<other.Z && box.Z>other.X && box.Y<other.W && box.W>other.Y) { collision=true; break; }
            if (collision) continue;
            occupied.Add(box);
            previousSlots[key]=slot;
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
        for (int i=0;i<rows.Length;i++)
        {
            float unit=Font(i)/22, cursor=dx;
            var color=Style.Readable && i>=info.PrimaryRows ? Vector4.One : info.Colour;
            foreach (char ch in rows[i])
            {
                var (slot,advance)=Glyph(ch);
                if (!char.IsWhiteSpace(ch))
                    text.Add(start with { W=1 },b,color with { W=alpha },
                        new(cursor-unit*3,rowY-unit*2,32*unit,32*unit),
                        new((slot%32)/32f,(slot/32)/32f,1/32f,1/32f));
                cursor+=advance*unit;
            }
            rowY+=Font(i)*1.26f;
        }
    }
}
