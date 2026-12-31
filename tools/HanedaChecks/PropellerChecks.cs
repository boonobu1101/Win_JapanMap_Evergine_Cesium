using System.Numerics;
using System.Windows.Interop;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Win_AirMap.Models;
using Win_JapanMap.Aircraft;

internal static partial class Program
{
    private static void TestPropellers()
    {
        const int width = 768, height = 512, n = TerrainExtent.Width;
        const float yaw = MathF.PI;
        const double sample = .047;
        using var window = new HwndSource(new HwndSourceParameters("PropellerChecks",width,height) { WindowStyle=0 });
        using var renderer = new TileRenderer();
        renderer.Initialize(window.Handle,width,height);
        renderer.Aspect = (float)width/height;
        renderer.SolarTime = new DateTimeOffset(2026,6,1,3,0,0,TimeSpan.Zero);
        renderer.Upload(TerrainMesh.Build(new(139.78,35.55,14),new float[n*n],n,default),
            Enumerable.Repeat((byte)105,n*n*4).ToArray());
        var adapter = new GeoAircraftAdapter();
        var style = new FlightStyle { AircraftSize=1, GroundSize=1, GroundShadows=false,
            CacheBackground=true, AircraftGear=true, AircraftCabinLights=true, AirlineLivery=true };
        AircraftPose Flight(string code, bool ground=false, double? knots=160, double east=0) =>
            adapter.ConvertFrame([new RenderedAircraft { Key=code+east, TypeCode=code, Flight="ANA793",
                Lat=35.55, Lon=139.78 + east/90700, AltitudeFt=ground ? 0 : 12000,
                IsGround=ground, GroundSpeedKt=knots, TrackDeg=0 }],true,renderer.Style).Single();
        uint Frame(float distance, double time, float pitch=0) =>
            renderer.CaptureResolved(yaw,pitch,distance,1,time);

        int rotors = 0;
        foreach (bool high in new[] { false, true })
        foreach (string code in "C172 C208 DA40 D228 BE20 B350 B190 DH8C DH8D AT46 AT76".Split())
        {
            renderer.Style = style with { HighPrecisionModels=high };
            var plane = Flight(code);
            var model = plane.Model;
            var props = model.Propellers;
            bool single = code is "C172" or "C208" or "DA40";
            Check(props.Length == (single ? 1 : 2) && (single ? props[0].Hub.X == 0 :
                props[0].Hub.X < 0 && props[1].Hub == props[0].Hub * new Vector2(-1,1)), "Shafts " + code);
            foreach (var rotor in props)
            {
                Check(rotor.Start % 3 == 0 && rotor.End > rotor.Start && rotor.End <= model.Triangles.Length &&
                    rotor.BladeCount is >= 2 and <= 6 && rotor.Radius > 0, "Blade ranges " + code);
                for (int i = rotor.Start; i < rotor.End; i++)
                    Check(model.Triangles[i].W is 1 or 5 && model.PaintTexels![i] == Vector2.Zero,
                        "Blade materials " + code);
            }

            // Look along the shafts. The pixels must change on each rotor and
            // nowhere else, including the fuselage, gear, paint and cockpit.
            float metres = model.LengthMetres/model.Length;
            float distance = 1.55f * model.LengthMetres;
            renderer.FocusHeight = (float)plane.HeightMetres + props[0].Hub.Y*metres;
            renderer.UpdateAircraft([plane]);
            Frame(distance,0); // warm the background cache
            uint phase0 = Frame(distance,0);
            var before = renderer.VerifiedPixels.ToArray();
            long batches = renderer.AircraftBatchBuilds;
            long uploaded = renderer.AircraftUploadBytes + renderer.AircraftPaletteBytes;
            Check(Frame(distance,sample) != phase0, "Stationary blades " + code);
            var after = renderer.VerifiedPixels;
            float focal = width / 1.15470054f;
            float depth = distance - model.Triangles[props[0].Start].Z * metres;
            float offset = Math.Abs(props[0].Hub.X) * metres * focal / depth;
            float radius = props[0].Radius * metres * focal / depth + 4;
            int left = 0, right = 0, outside = 0;
            for (int i=0; i<before.Length; i++)
            {
                if (before[i] == after[i]) continue;
                float x = i%width + .5f - width*.5f, y = i/width + .5f - height*.5f;
                float dx = Math.Abs(x) - offset;
                if (dx*dx + y*y > radius*radius) outside++;
                if (x < 0) left++; else right++;
            }
            Check(left > 12 && right > 12 && outside == 0, $"{code}/{high} blade pixels {left}+{right}, outside={outside}");
            Check(Frame(distance,2) == phase0 && renderer.AircraftBatchBuilds == batches &&
                renderer.AircraftUploadBytes + renderer.AircraftPaletteBytes == uploaded &&
                renderer.AircraftDrawCalls == 1, "Loop or per-frame uploads " + code);
            rotors += props.Length;
        }

        // Same geometry and draw call, different engine state per instance.
        renderer.Style = style with { MapQualityPercent=200 };
        renderer.FocusHeight = 1.75f;
        var parked = Flight("C208",true,0,-11);
        var taxi = Flight("C208",true,8,11);
        Check(!parked.Taxiing && taxi.Taxiing && !Flight("C208",true,null).Taxiing &&
            !Flight("C208",true,.5).Taxiing && Flight("C208",true,1).Taxiing &&
            ReferenceEquals(taxi.Model, parked.Model), "Ground state and mesh reuse");
        renderer.UpdateAircraft([parked, taxi]);
        Frame(53,0,.06f);
        var start = renderer.VerifiedPixels.ToArray();
        Frame(53,sample,.06f);
        int changed=0, parkedChanges=0;
        for(int i=0; i<start.Length; i++)
            if(start[i]!=renderer.VerifiedPixels[i])
            {
                if (i%width < width/2) changed++;
                else parkedChanges++;
            }
        Check(changed>20 && parkedChanges==0 && renderer.AircraftInstances==2 && renderer.AircraftDrawCalls==1,
            $"Shared propeller mesh at 2x SSAA, taxi={changed}, parked={parkedChanges}");
        renderer.UpdateAircraft([parked]);
        Frame(53,0);
        Check(Frame(53,0)==Frame(53,sample), "Parked rotor");
        // Separate the aircraft and its shadow vertically. With shadows off
        // there must be no changed pixels in the lower half of the frame.
        var prop = Flight("D228");
        renderer.FocusHeight = 10;
        renderer.UpdateAircraft([prop with { HeightMetres=20 }]);
        foreach (bool shadows in new[] { false, true })
        {
            renderer.Style = style with { GroundShadows=shadows };
            renderer.CaptureResolved(yaw+.29f,.91f,48,1,0);
            renderer.CaptureResolved(yaw+.29f,.91f,48,1,0);
            var image = renderer.VerifiedPixels.ToArray();
            renderer.CaptureResolved(yaw+.29f,.91f,48,1,sample);
            int shadowChanges = 0;
            for (int i=width*height/2; i<image.Length; i++)
                if (image[i]!=renderer.VerifiedPixels[i]) shadowChanges++;
            Check((shadows ? shadowChanges > 0 : shadowChanges == 0) && renderer.AircraftDrawCalls==(shadows ? 2 : 1),
                $"Propeller shadows={shadows} changed={shadowChanges} draws={renderer.AircraftDrawCalls}");
        }
        renderer.Style = style;
        renderer.FocusHeight = (float)prop.HeightMetres;
        renderer.UpdateAircraft([prop]);
        Frame(10000,0);
        Check(Frame(10000,0)==Frame(10000,sample), "Stable distant propeller");
        // A near and a distant flight of the same type share a single draw.
        // Crossing the size threshold must only change the selected shader.
        renderer.Style = style with { FarPixels=1 };
        var near = Flight("C208",east:34);
        var far = Flight("C208",east:-125) with { Latitude=35.55-390d/111320 };
        renderer.UpdateAircraft([near,far]);
        Frame(135,0);
        Frame(135,0);
        var mixed = renderer.VerifiedPixels.ToArray();
        long bytes = renderer.AircraftUploadBytes + renderer.AircraftPaletteBytes;
        Frame(135,sample);
        int nearPixels=0, farPixels=0;
        for (int i=0; i<mixed.Length; i++)
            if (mixed[i] != renderer.VerifiedPixels[i])
            {
                if (i%width < width/2) nearPixels++;
                else farPixels++;
            }
        Check(nearPixels>0 && farPixels==0 && renderer.AircraftInstances==2 && renderer.AircraftDrawCalls==1,
            $"Shared propeller draw, near={nearPixels}, far={farPixels}");
        Frame(500,0);
        Check(Frame(500,0)==Frame(500,sample), "Zoomed out propellers");
        Frame(135,0);
        Check(Frame(135,0)!=Frame(135,sample) && renderer.AircraftUploadBytes+renderer.AircraftPaletteBytes==bytes,
            "Zoom across rotor threshold without uploads");
        renderer.Style = style;
        var jet = Flight("B738");
        renderer.UpdateAircraft([jet]);
        Frame(100,0);
        Check(jet.Model.Propellers.Length==0 && Frame(100,0)==Frame(100,sample), "Unchanged jet");
        renderer.UpdateAircraft([prop with { Latitude=35.75 }]);
        Frame(55,sample);
        Check(renderer.AircraftInstances==0 && renderer.AircraftDrawCalls==0, "Offscreen propeller");
        renderer.UpdateAircraft([prop]);
        Check(Frame(55,0)!=Frame(55,sample), "Return to near propeller after camera switch");
        renderer.LargeOrbitTargetKey = prop.Key;
        renderer.LargeOrbitBaseDistance = 55;
        Frame(35,0);
        Check(Frame(35,0)!=Frame(35,sample), "Tracked propeller");
        Console.WriteLine($"PASS DX11 {rotors} rotating propellers on 11 types at two detail levels, no extra uploads, parking, taxi, shadow, distance and view changes");
    }
}
