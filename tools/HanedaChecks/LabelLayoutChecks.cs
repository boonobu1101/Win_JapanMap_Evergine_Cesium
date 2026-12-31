using System.Numerics;
using System.Windows.Interop;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;

internal static partial class Program
{
    private static void TestLabelLayout()
    {
        using var window=new HwndSource(new HwndSourceParameters("LabelLayout",640,360){WindowStyle=0});
        using var renderer=new TileRenderer();
        SetupWeather(renderer,window,new TerrainView(139.78,35.55,14));
        renderer.Aspect=640f/360;
        renderer.Style=new() { Labels=true, Models=false, Readable=true, StableLabels=false };
        // Leave a guard band for the bilinear sampler and four outline taps.
        var ink=new byte[1024];
        for(int y=4;y<28;y++) Array.Fill(ink,(byte)255,y*32+4,24);
        var blank=new byte[1024];
        renderer.Rasterize=ch=>new(ch=='Z' ? blank : ink,22);
        var pose=new AircraftPose("jet",139.78,35.55,200,0,false,new([],60,0),[]);
        int WhitePixels(string label)
        {
            var text=new AircraftDecoration(label,new Vector4(1,0,0,1),null,null,default,0,1,true);
            renderer.UpdateAircraft([pose with { Decoration=text }]);
            renderer.CaptureResolved(0,1.55f,3000,1);
            Check(renderer.Labels==1,"Multiline label placed");
            int count=0;
            foreach (uint pixel in renderer.VerifiedPixels)
                if ((pixel & 0x00f0f0f0)==0x00f0f0f0) count++;
            return count;
        }

        // Five rows cross the 128-glyph stack cache. Whitespace must not
        // consume a primary row, and the final glyph must still be drawn.
        string row=new('A',26);
        string clean=string.Join("\n",Enumerable.Repeat(row,5));
        string padded="\n\u3000"+clean.Replace("\n"," \r\n \t\n\u3000")+"\t\r\n";
        int count=WhitePixels(clean);
        Check(count>0 && WhitePixels(padded)==count && WhitePixels(clean[..^1]+"Z")<count,
            "Empty rows, trim and glyphs beyond the short label buffer");
        // Cross atlas rows with different glyphs, reuse the same data, then
        // force a generation reset. Stale cells must not change visible text.
        string Batch(int i) => string.Join("\n",Enumerable.Range(0,5)
            .Select(j=>new string(Enumerable.Range(0,26).Select(k=>(char)(0x4e00+i*130+j*26+k)).ToArray())));
        for(int i=0;i<9;i++)
        {
            int visible=WhitePixels(Batch(i));
            Check(visible==count,$"Glyph row upload or reset {i}: {visible} vs {count}");
        }
        Check(WhitePixels(clean)==count && WhitePixels(clean[..^1]+"Z")<count,"Glyph row partial update");
        Console.WriteLine("PASS DX11 multiline aircraft label spacing, long text and glyph atlas reuse");
    }
}
