// dotnet run --file tools/BuildSeaAtlas.cs -- <Win_Hima_Air root> CommonGeoRenderer.Evergine/SeaAtlas.gz
// Input: NASA GIBS Blue Marble bathymetry and MODIS/SRTM land mask processed by
// Win_Hima_Air (ObservationEngine/Surface.Colour.cs). No satellite frames are used.
using System.IO.Compression;
using System.Text.Json;

if (args.Length != 2) throw new ArgumentException("Expected observation root and output path");
using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(args[0],"latest.json")));
var m = doc.RootElement;
if (m.GetProperty("mapWidth").GetInt32() != 8192 || m.GetProperty("mapHeight").GetInt32() != 6640 ||
    !m.GetProperty("region").EnumerateArray().Select(n => n.GetDouble()).SequenceEqual(new double[] {118,20,155,50}) ||
    !m.GetProperty("mapSource").GetString()!.Contains("MODIS-SRTM"))
    throw new InvalidDataException("Expected the 8192 x 6640 MODIS-SRTM map of Japan");
string file = Path.GetFileName(m.GetProperty("mapFile").GetString()!);
using var input = new GZipStream(File.OpenRead(Path.Combine(args[0],"frames",file)), CompressionMode.Decompress);
var land = new byte[4096*3320];
var depth = new byte[2048*1660];
var rows = new byte[8192*4*4];
for (int y=0; y<1660; y++)
{
    input.ReadExactly(rows);
    for (int x=0; x<2048; x++)
    {
        int sum=0, sea=0;
        for (int j=0; j<2; j++)
        for (int i=0; i<2; i++)
        {
            int coverage=0;
            for (int dy=0;dy<2;dy++)
            for (int dx=0;dx<2;dx++)
            {
                int p = ((j*2+dy)*8192+x*4+i*2+dx)*4;
                coverage += rows[p+3];
                if (rows[p+3] == 0) { sum += rows[p+2]; sea++; }
            }
            land[(2*y+j)*4096+2*x+i]=(byte)((coverage+2)/4);
        }
        // Invert the blue channel of the original palette. Exclude land from the average.
        depth[y*2048+x] = sea == 0 ? (byte)0 :
            (byte)Math.Clamp(Math.Round((sum/(double)sea-62)/.61),1,255);
    }
}
if (input.ReadByte()!=-1) throw new InvalidDataException("Unexpected map size");
using var output = new GZipStream(File.Create(args[1]), CompressionLevel.SmallestSize);
output.Write(land);
output.Write(depth);
Console.WriteLine($"{file}: {land.Length} coverage samples, {depth.Length} bathymetry samples");
