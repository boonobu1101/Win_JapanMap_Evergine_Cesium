using System.Windows.Interop;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Win_AirMap.Models;
using Win_JapanMap.Aircraft;

internal static partial class Program
{
    private sealed class CloudTestTrail : ITrail
    {
        public long PositionVersion { get; init; }
        public System.Numerics.Vector4 Colour { get; init; } = new(1,0,0,.85f);
        public double Latitude { get; set; } = 35.55;
        public int Count => 2;
        public TrailPoint this[int index] => new(139.73 + index*.1,Latitude,7500,false,Colour);
    }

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

    private static void TestAircraftPolygons(GeoAircraftAdapter adapter)
    {
        var models=new HashSet<AircraftGeometry>(ReferenceEqualityComparer.Instance);
        foreach(string code in "B738 B38M A320 A20N A321 A21N E190 B763 A333 A359 A35K B772 B773 B77L B77W B788 B789 B78X GLEX".Split())
        foreach(bool high in new[]{false,true})
        {
            var aircraft=new RenderedAircraft { Key=code, Flight="ANA793", TypeCode=code, Lat=35.55,
                Lon=139.78, AltitudeFt=1200, DisplayState=AircraftDisplayState.FinalApproach };
            var style=new FlightStyle { HighPrecisionModels=high };
            AircraftGeometry Mesh(FlightStyle options)=>adapter.ConvertFrame([aircraft],true,options).Single().Model;
            var model=Mesh(style);
            Check(models.Add(model) && model.WingLampRatio.HasValue && model.LandingLampRatio.HasValue &&
                model.PaintTexels?.Length==model.Triangles.Length && model.Triangles.Length%3==0,"Typed airframe "+code);
            Check(ReferenceEquals(model,Mesh(style with { AirlineLivery=true, AircraftCabinLights=true, AircraftHeadlights=true })),
                "Light and paint switches must share the airframe "+code);
            var gear=Mesh(style with { AircraftGear=true });
            Check(gear.TaxiLampRatio.HasValue && gear.Triangles.Length>model.Triangles.Length &&
                gear.Triangles.AsSpan(0,model.Triangles.Length).SequenceEqual(model.Triangles),"Gear must retain the airframe "+code);
        }
        var government=AircraftType3DModelResolver.ResolvePresentation("B77W","JF001","80-1111","",false,true,true);
        Check(government.AircraftShapeKey=="b777-300er","Government 777");
        Check(AircraftType3DModelResolver.ResolvePresentation("EC35","","","",false,true,false).IsHelicopterLabelOnly,
            "Helicopter label-only presentation");
        Check(AircraftType3DModelResolver.ResolvePresentation("","ANA793","","",false,true,false,true).UsesGenericAirliner3DModel,
            "Generic airliner for missing FR24 type");
        Console.WriteLine("PASS polygon sharing, gear and lights for 19 types at two precision levels, government 777 and FR24");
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
        TestAircraftPolygons(adapter);
        AircraftPose GroundModel(string flight, AirlineType airline, bool paint) =>
            adapter.ConvertFrame([new RenderedAircraft { Key="reused", IsGround=true, Flight=flight,
                AirlineType=airline, Lat=35.55, Lon=139.78 }], false, new FlightStyle { AirlineLivery=paint }).Single();
        var ana = GroundModel("ANA793", AirlineType.Generic, true);
        var jal = GroundModel("JAL123", AirlineType.Generic, true);
        Check(ana.Livery != null && jal.Livery != null && ana.Livery != jal.Livery &&
            GroundModel("ANA793", AirlineType.Generic, false).Livery == null &&
            GroundModel("", AirlineType.ANA, true).Livery == ana.Livery &&
            GroundModel("", AirlineType.JAL, true).Livery == jal.Livery,
            "Ground presentation cache retained stale paint or airline overrides");
        var sample = new RenderedAircraft { Key="air", Lat=35.55, Lon=139.78, AltitudeFt=1200 };
        var compact = adapter.ConvertFrame([new() { Key="missing" }, sample,
            new() { Key="ground", IsGround=true }], true, new FlightStyle { Ground=false });
        Check(compact.Length==1 && compact[0].Key=="air" && adapter.ConvertFrame([],true).Length==0,
            "Filtered aircraft snapshot retained empty slots");
        var previous = new AircraftMotion().Retarget(compact,0,.1);
        var updated = previous.Retarget([compact[0] with { HeightMetres=400 }],.1,.1);
        Check(previous.Sample("air",1)?.HeightMetres==compact[0].HeightMetres &&
            updated.Sample("air",1)?.HeightMetres==400 && updated.Retarget([],.2,.1).Segments.Count==0,
            "Retarget changed a published snapshot or retained an absent aircraft");
        TestLargeOrbitFrames(renderer,adapter);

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
            // Compare identical scenes so even a thin bright rim on a dark runway is detected.
            foreach (bool ground in new[] { false, true })
            {
                var style = new FlightStyle { Night=night, ForceNight=night, GroundShadows=false,
                    Labels=false, Lights=false, AircraftGear=true };
                var aircraft = Pose(style,ground:ground) with { Decoration=null };
                Draw(style,aircraft,.65f,220);
                var clear = renderer.VerifiedPixels.ToArray();
                Draw(style with { GroundShadows=true },aircraft,.65f,220);
                var shaded = renderer.VerifiedPixels;
                int darker=0, brighter=0;
                for (int i=0; i<clear.Length; i++)
                {
                    if (clear[i]==shaded[i]) continue;
                    for (int shift=0; shift<24; shift+=8)
                    {
                        int delta=(byte)(shaded[i]>>shift)-(byte)(clear[i]>>shift);
                        if (delta>1) brighter++;
                        if (delta< -1) darker++;
                    }
                }
                Check(brighter==0 && darker>0,
                    $"Ground shadow night={night} ground={ground} brighter={brighter} darker={darker}");
            }
            Console.WriteLine($"PASS aircraft shadows only darken terrain, airborne and taxiing, night={night}");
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

        // Synthetic opaque deck from 4 to 8 km. Compare the aircraft mask, not
        // the scene colour, so the change in backdrop cannot pass this test.
        var clouds = new HimawariClouds(138,34,142,38,1,1,[102,85,255,255],DateTimeOffset.UnixEpoch);
        var airborne = new FlightStyle { CacheBackground=true, GroundShadows=false, FarPixels=64 };
        var jet = Pose(airborne,ground:false) with { Decoration=null };
        int CountPixels(double metres, float gain, bool enabled)
        {
            renderer.SetHimawariClouds(enabled ? clouds : null,.65f);
            Draw(airborne with { AltitudeScale=gain },jet with { HeightMetres=metres },1.55f,30000);
            return renderer.AircraftPixels;
        }
        foreach (float gain in new[] { 1f, 3f })
        {
            int clear=CountPixels(9000,gain,false), above=CountPixels(9000,gain,true);
            Check(above>30 && above==clear,"Above-cloud aircraft obscured");
            int inside=CountPixels(6000,gain,true), insideClear=CountPixels(6000,gain,false);
            int below=CountPixels(3000,gain,true), belowClear=CountPixels(3000,gain,false);
            Check(belowClear>30 && insideClear>30 && below*4<belowClear &&
                (double)inside/insideClear>(double)below/belowClear && inside<insideClear,
                "Cloud depth must follow physical aircraft altitude");
            Console.WriteLine($"PASS cloud transmission x{gain}: below={below}/{belowClear}, inside={inside}/{insideClear}, above={above}/{clear}");
        }
        renderer.SetHimawariClouds(clouds,.65f);
        renderer.Draw(.11f,1.55f,30000,1,true,seconds:.45);
        int attenuated=renderer.AircraftPixels;
        renderer.SetHimawariClouds(null,0);
        renderer.Draw(.11f,1.55f,30000,1,true,seconds:.45);
        Check(renderer.AircraftPixels>attenuated*4,"Cloud toggle did not refresh a stationary aircraft");
        renderer.Style = airborne;
        // Look up from below. A low aircraft stays visible, a high one is behind the deck.
        int FromBelow(double metres,bool enabled)
        {
            renderer.SetHimawariClouds(enabled ? clouds : null,.65f);
            renderer.LookUp=.01f+MathF.Atan((float)metres/16000);
            Draw(airborne,jet with { HeightMetres=metres },.01f,16000);
            return renderer.AircraftPixels;
        }
        int low=FromBelow(2500,false),high=FromBelow(9000,false);
        Check(low>30 && high>30 && FromBelow(2500,true)==low && FromBelow(9000,true)*4<high,
            "Cloud visibility from below");
        renderer.LookUp=0;
        // A climbing model must emerge progressively between position reports.
        var thin = clouds with { Rgba=[102,8,255,255] };
        renderer.SetHimawariClouds(thin,.65f);
        renderer.UpdateAircraft([jet with { HeightMetres=7550 }]);
        renderer.TransitionAircraft([jet with { HeightMetres=8050 }],.5,.25);
        int Climbing(double t)
        {
            renderer.Draw(.11f,1.55f,30000,1,true,seconds:t);
            return renderer.AircraftPixels;
        }
        int first=Climbing(.5),mid=Climbing(.625),last=Climbing(.75);
        Check(first<mid && mid<last && first*4<last,"Climbing through cloud top");
        uint Cached(double seconds) => renderer.CaptureResolved(.11f,1.55f,30000,1,seconds);
        Cached(.5);
        uint cachedFirst=Cached(.5);
        long hits=renderer.BackgroundHits, builds=renderer.AircraftBatchBuilds;
        uint cachedLast=Cached(.75);
        Check(cachedFirst!=cachedLast && renderer.BackgroundHits>hits && renderer.AircraftBatchBuilds==builds,
            "Aircraft emergence should reuse cloud backdrop and pose buffers");
        renderer.SetHimawariClouds(clouds,.65f);
        Cached(.75);
        Check(renderer.AircraftBatchBuilds>builds,"New cloud observation should refresh aircraft transmission");
        Console.WriteLine($"PASS clouds from below, static refresh and GPU climb interpolation {first}/{mid}/{last}");

        var clearView=new TerrainPass.AircraftVisibility(1,1);
        var hazy=new TerrainPass.AircraftVisibility(.5f,.3f);
        var dense=new TerrainPass.AircraftVisibility(0,.3f);
        Check(clearView.Markings==1 && clearView.Beacon==1 && clearView.Shadow==1 &&
            dense.Markings==.25f && dense.Markings<hazy.Markings && hazy.Markings<1 &&
            dense.Shadow<hazy.Shadow && hazy.Shadow<.3f &&
            dense.Beacon>0 && dense.Beacon<hazy.Beacon && hazy.Beacon>hazy.Body && hazy.Beacon<1,
            "Cloud fades for flight markings, shadow and red beacons");

        // Only a stationary pattern segment is visible. No moving model or
        // connector can change the frame signature during the cloud crossing.
        renderer.Style=airborne with { Models=false, Trails=true, TrailWidth=3 };
        renderer.SetHimawariClouds(thin,.65f);
        var marked=jet with { Decoration=new("TEST",System.Numerics.Vector4.One,null,new CloudTestTrail(),default,0,1,false) };
        renderer.UpdateAircraft([marked with { HeightMetres=7550 }]);
        renderer.TransitionAircraft([marked with { HeightMetres=8050 }],1,.25);
        Cached(1);
        uint faint=Cached(1);
        builds=renderer.AircraftBatchBuilds;
        uint partialFade=Cached(1.125), normal=Cached(1.25);
        Check(renderer.Segments==1 && faint!=partialFade && partialFade!=normal && faint!=normal &&
            renderer.AircraftBatchBuilds==builds, "GPU trail fade during cloud crossing");
        // Move the camera without changing the snapshot, then publish a new
        // one using the same history object. Compare against cold projections.
        var path = new CloudTestTrail();
        var subject = marked with { Decoration=marked.Decoration! with { Pattern=path } };
        renderer.UpdateAircraft([subject]);
        uint Orbit(float yaw) => renderer.CaptureResolved(yaw,1.55f,30000,1,2);
        uint originalPath=Orbit(.11f);
        Orbit(.5f);
        Check(Orbit(.11f)==originalPath && renderer.Segments==1,"Stale trail during camera orbit");
        path.Latitude+=.025;
        renderer.UpdateAircraft([subject]);
        uint movedPath=Orbit(.11f);
        Check(movedPath!=originalPath && renderer.Segments==1,"Trail reused after snapshot replacement");
        Orbit(.5f);
        renderer.Style=renderer.Style with { AltitudeScale=.6f };
        uint rescaled=Orbit(.11f);
        renderer.UpdateAircraft([subject]);
        Check(rescaled==Orbit(.11f) && rescaled!=movedPath,"Trail height scale invalidation");
        uint Versioned(long version, double latitude, System.Numerics.Vector4 colour)
        {
            var trail = new CloudTestTrail { PositionVersion=version, Latitude=latitude, Colour=colour };
            renderer.UpdateAircraft([marked with { Decoration=marked.Decoration! with { Pattern=trail } }]);
            return Orbit(.11f);
        }
        Check(Versioned(1,path.Latitude,path.Colour)==rescaled &&
            Versioned(1,path.Latitude,new(0,1,0,.85f))!=rescaled &&
            Versioned(1,path.Latitude,path.Colour)==rescaled &&
            Versioned(2,path.Latitude-.025,path.Colour)!=rescaled,"Versioned trail position or colour");
        Console.WriteLine("PASS DX11 trail projection across camera, snapshot and altitude changes");
        renderer.Rasterize=_=>new(Enumerable.Repeat((byte)255,1024).ToArray(),22);
        renderer.Style=airborne with { Labels=true, Lights=true, GroundShadows=true };
        renderer.UpdateAircraft([marked with { HeightMetres=7550 }]);
        Cached(2);
        Check(renderer.Labels==1 && renderer.Lights==5,"Cloud must retain aircraft labels and lamps");
        Console.WriteLine("PASS cloud markings, shadows, red beacons and GPU trail fade");
    }
}
