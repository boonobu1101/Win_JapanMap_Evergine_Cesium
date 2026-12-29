using System.Windows.Interop;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Win_AirMap.Models;
using Win_JapanMap.Aircraft;

internal static partial class Program
{
    private static void TestAircraftLabels()
    {
        foreach (bool readable in new[] { false, true })
        foreach (bool byType in new[] { false, true })
        {
            var adapter = new GeoAircraftAdapter();
            var style = new FlightStyle { Labels = true, Readable = readable, Ground = true };
            AircraftDecoration Label(string details, bool ground = false, bool fallback = false) =>
                adapter.ConvertFrame([new RenderedAircraft
                {
                    Key = "test", Flight = "JAL123", Lat = 35.55, Lon = 139.78, IsGround = ground,
                    AltitudeFt = ground ? 0 : 2210, DetailsText = fallback ? "" : details, Label = details
                }], byType, style).Single().Decoration!;

            var flight = Label("JAL123\nPUS->羽田\nAlt: 2210 ft\nSpd: 179 kt");
            Check(flight.Label == "JAL123\nPUS->羽田\n2210ft 179kt", "Compact aircraft label");
            Check(!readable || flight.PrimaryRows == 1, "Label header styling");
            Check(Label("JAL123\nAlt: 2210 ft\nSpd: --").Label == "JAL123\n2210ft", "Unknown speed");
            Check(Label("JAL123\nSpd: 0 kt", ground:true).Label == "JAL123\n0kt", "Ground speed only");
            Check(Label("JAL123\nAlt: --\nSpd: --").Label == "JAL123", "No empty measurement row");
            Check(Label("FR24: JAL123\r\nSpd: 179 kt\r\nAlt: 2210 ft", fallback:true).Label ==
                "JAL123\n2210ft 179kt", "Recorded label fallback");
        }
        Console.WriteLine("PASS one-line altitude and speed, readable and standard labels, ground and playback");
    }

    private static void TestAircraft()
    {
        TestAircraftLabels();
        const int width = TerrainExtent.Width;
        var mesh = TerrainMesh.Build(new(139.78,35.55,14),new float[width*width],width,default);
        using var surface = new HwndSource(new HwndSourceParameters("AircraftChecks",768,512) { WindowStyle=0 });
        using var renderer = new TileRenderer();
        renderer.Initialize(surface.Handle,768,512);
        renderer.SolarTime = new DateTimeOffset(2026,6,1,3,0,0,TimeSpan.Zero);
        renderer.Upload(mesh,Enumerable.Repeat((byte)105,width*width*4).ToArray());
        var adapter = new GeoAircraftAdapter();

        AircraftPose Pose(FlightStyle style, double speed=52, string airline="ANA", bool ground=true) =>
            adapter.ConvertFrame([new RenderedAircraft
            {
                Key="test", Flight=airline+"123", TypeCode="B789", Lat=35.55, Lon=139.78,
                IsGround=ground, GroundSpeedKt=speed, TrackDeg=88, AltitudeFt=ground ? 0 : 98
            }],true,style).Single();

        uint Draw(FlightStyle style, AircraftPose pose, float tilt=.28f, float distance=120, bool verify=true)
        {
            renderer.Style=style;
            renderer.UpdateAircraft([pose]);
            renderer.Draw(.11f,tilt,distance,1,verify,seconds:.45);
            Check(renderer.AircraftInstances==1,"Aircraft instance count");
            return renderer.ColorSignature;
        }

        foreach (bool night in new[]{ false,true })
        {
            var legacy = new FlightStyle { Night=night,ForceNight=night,Lights=true };
            uint original = Draw(legacy,Pose(legacy));
            Check(renderer.Lights==5,"Legacy navigation lights");
            for (int flags=1; flags<16; flags++)
            {
                var style = legacy with
                {
                    AircraftHeadlights=(flags&1)!=0, AircraftCabinLights=(flags&2)!=0,
                    AircraftGear=(flags&4)!=0, AirlineLivery=(flags&8)!=0
                };
                var pose = Pose(style);
                Check((pose.Livery!=null)==style.AirlineLivery,"Aircraft paint selection");
                Check(pose.Model.TaxiLampRatio.HasValue==style.AircraftGear,"Nose gear");
                Draw(style,pose);
                Check((renderer.Lights>5)==style.AircraftHeadlights,"Headlight selection");
            }

            // Compare the same geometry and palette to isolate the shader switches.
            var full = legacy with { Lights=false, AircraftHeadlights=true, AircraftCabinLights=true,
                AircraftGear=true, AirlineLivery=true };
            var plane = Pose(full);
            uint all = Draw(full,plane);
            Check(renderer.Lights==3,"Two landing lenses and a taxi lens");
            Check((all!=Draw(full with { AircraftCabinLights=false },plane))==night,"Cabin and fin illumination");
            Check(all!=Draw(full with { AirlineLivery=false },plane),"Livery texture");
            Check(all!=Draw(full,Pose(full,airline:"JAL")),"Airline markings");
            uint taxi = Draw(full,Pose(full,12),.96f,220);
            Check(renderer.Lights==1,"Taxi lens");
            uint parked = Draw(full,Pose(full,0),.96f,220);
            Check(renderer.Lights==0 && (!night || parked!=taxi),"Parked aircraft and taxi beam");
            Draw(full,Pose(full,138,ground:false),1.15f,320);
            Check(renderer.Lights==2,"Approach lights");
            foreach (int percent in new[]{ 0,100,125,150,200,0 })
            {
                var quality = full with { MapQualityPercent=percent,CacheBackground=true,Atmosphere=true };
                Draw(quality,plane,verify:false);
                Draw(quality,plane,verify:false);
                Draw(quality,Pose(quality,12),verify:false);
            }
            renderer.Style=full with { MapQualityPercent=200, Atmosphere=true, CacheBackground=true };
            renderer.UpdateAircraft([]);
            uint empty=renderer.CaptureResolved(.11f,.96f,220,1,.45);
            renderer.UpdateAircraft([plane]);
            uint visible=renderer.CaptureResolved(.11f,.96f,220,1,.45);
            Check(visible!=empty && renderer.CaptureResolved(.11f,.96f,220,1,.45)==visible,
                "Aircraft visibility or cached depth at SSAA 2x");
            Check(Draw(legacy,Pose(legacy))==original,"Restored legacy aircraft");
        }
        Console.WriteLine("PASS DX11 aircraft lights, gear, liveries, daytime, nighttime and SSAA");
    }
}
