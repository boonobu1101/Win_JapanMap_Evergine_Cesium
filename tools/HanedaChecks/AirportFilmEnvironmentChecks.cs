using CommonGeoRenderer;
using Himawari.Link;
using System.IO;
using System.IO.Compression;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Win_AirMap.Models;
using Win_JapanMap;
using Win_JapanMap.Services;

internal static partial class Program
{
    private static void TestAirportFilmEnvironment()
    {
        var noon = new DateTimeOffset(2026,12,31,3,0,0,TimeSpan.Zero);
        var style = new FlightStyle { Atmosphere = true, Night = true };
        var haneda = AirportTourPlanner.Airports.Single(a => a.Code == "RJTT");
        var sunrise = SolarFollow.Preview(noon,haneda.Latitude,haneda.Longitude,haneda.ElevationMeters,true).Reference;
        var dawn = AirportFilmConditions.At(haneda, [], sunrise, style);
        Check(dawn.Twilight && !dawn.Night && dawn.SunBearing is > 0 and < 180, "Airport dawn and bearing");
        var dusk = AirportFilmConditions.At(haneda, [], SolarFollow.Preview(noon,haneda.Latitude,
            haneda.Longitude,haneda.ElevationMeters,false).Reference, style);
        Check(dusk.Twilight && !dusk.Night && dusk.SunBearing is > 180 and < 360, "Airport sunset bearing");
        var forced = AirportFilmConditions.At(haneda, [], sunrise, style with { ForceNight = true });
        Check(forced.Night && !forced.Twilight && AirportFilmConditions.At(haneda, [], noon.AddHours(12), style).Night,
            "Airport forced and natural night");
        using var atlas = typeof(CommonGeoRenderer.Native.TileRenderer).Assembly.GetManifestResourceStream("JapanMap.SeaAtlas.gz")!;
        using var source = new GZipStream(atlas, CompressionMode.Decompress);
        var land = new byte[4096*3320];
        source.ReadExactly(land);
        int sea = 0, city = 0;
        foreach (var airport in AirportTourPlanner.Airports)
        {
            var env = AirportFilmConditions.At(airport, [], noon, style);
            if (AirportTourPlanner.MajorAirportCodes.Contains(airport.Code))
                Check(env.Terminal.HasValue, "Missing terminal at " + airport.Code);
            if (airport.Code is "RJTT" or "RJBB" or "RJGG" or "RJBE" or "RJFR" or "ROAH")
                Check(env.SeaBearing.HasValue, "Missing sea route at " + airport.Code);
            if (airport.Code == "RJAA") Check(!env.SeaBearing.HasValue, "Inland sea route");
            if (env.SeaBearing is double bearing)
            {
                sea++;
                for (int offset=-12; offset<=12; offset+=6)
                {
                    double rad=(bearing+offset)*Math.PI/180;
                    for (int d=3500; d<=12000; d+=500)
                    {
                        double lon=airport.Longitude+d*Math.Sin(rad)/(111320*Math.Cos(airport.Latitude*Math.PI/180));
                        double lat=airport.Latitude+d*Math.Cos(rad)/111320;
                        int x=(int)((lon-118)*4096/37), y=(int)((50-lat)*3320/30);
                        Check(land[y*4096+x]<128, "Airport sea camera corridor crosses land at "+airport.Code);
                    }
                }
            }
            if (env.CityBearing is >= 0 and < 360) city++;
        }
        Check(city > 10 && dawn.CityBearing.HasValue, "Airport city routes");
        RenderedAircraft Ground(double speed, double age) => new() {
            Lat=haneda.Latitude, Lon=haneda.Longitude, IsGround=true, GroundSpeedKt=speed, PositionAgeSeconds=age };
        Check(AirportFilmConditions.At(haneda,[Ground(0,0)],noon,style).Terminal == (0d,0d) &&
            AirportFilmConditions.At(haneda,[Ground(0,0)],noon,style with { Ground=false }).Terminal == dawn.Terminal &&
            AirportFilmConditions.At(haneda,[Ground(14,0),Ground(0,45)],noon,style,maxAgeSeconds:30).Terminal == dawn.Terminal,
            "Airport parked aircraft vs stale or taxiing");
        var sample = new HimawariClouds(139,35,141,37,2,2,new byte[16],noon,new byte[16]);
        sample.Rgba[8] = 65;
        sample.Weather![9] = 255;
        Check(HimawariLayer.SampleAirport(sample,haneda)==(false,false), "Clear cloud cell with snow only");
        sample.Weather[8] = 100;
        Check(HimawariLayer.SampleAirport(sample with {Rgba=[]},haneda)==(false,true), "Weather-only airport raster");
        TestAirportFilmPreload(haneda,noon,style).GetAwaiter().GetResult();
        Console.WriteLine($"PASS airport film day/night, sea={sea}, city={city}, parked aircraft, cloud and rain preload");
    }

    private static async Task TestAirportFilmPreload(TourAirport target, DateTimeOffset time, FlightStyle style)
    {
        string name = "AirportFilm-" + Guid.NewGuid().ToString("N");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var client = new HimawariCloudClient(name);
        int uploads = 0;
        var layer = new HimawariLayer(client, (image, _) => { if (image != null) uploads++; });
        var view = new TerrainView(target.Longitude,target.Latitude,12);
        var ready = layer.Preload(view,65,0,ct,true);
        Check(!AirportFilmConditions.At(target,[],time,style,layer).Cloudy, "Preload must not wait for cloud pipe");
        await server.WaitForConnectionAsync(ct);
        using var reader = new StreamReader(server,leaveOpen:true);
        var region = JsonSerializer.Deserialize<CloudRegion>((await reader.ReadLineAsync(ct))!,JsonSerializerOptions.Web);
        var pixels = new byte[region.Width*region.Height*4];
        var weather = new byte[pixels.Length];
        for (int y=region.Height/2-1; y<=region.Height/2; y++)
            for (int x=region.Width/2-1; x<=region.Width/2; x++)
            {
                int i=(y*region.Width+x)*4;
                pixels[i]=70; pixels[i+1]=50; pixels[i+2]=245; pixels[i+3]=230;
                weather[i]=150;
            }
        var header = JsonSerializer.Serialize(new {version=1,status="ok",frame="airport",observedAt=time,
            region.West,region.South,region.East,region.North,region.Width,region.Height,
            byteLength=pixels.Length,weatherAvailable=true,weatherByteLength=weather.Length});
        await server.WriteAsync(Encoding.UTF8.GetBytes(header+"\n"),ct);
        await server.WriteAsync(pixels,ct);
        await server.WriteAsync(weather,ct);
        await ready;
        var next = AirportFilmConditions.At(target,[],time,style,layer);
        Check(next.Cloudy && next.Rain && uploads == 0, "Film selection before publishing prepared clouds");
        await layer.UpdateAsync(view,65,100,ct,true);
        Check(uploads == 1 && AirportFilmConditions.At(target,[],time,style,layer) == next,
            "Cloud handoff without re-request");
        var off = AirportFilmConditions.At(target,[],time,style,layer,false,false);
        var other = AirportFilmConditions.At(AirportTourPlanner.Airports.Single(a=>a.Code=="RJFF"),[],time,style,layer);
        Check(!off.Cloudy && !off.Rain && !other.Cloudy && !other.Rain, "No hidden or out-of-coverage film weather");
        layer.Reset();
    }
}
