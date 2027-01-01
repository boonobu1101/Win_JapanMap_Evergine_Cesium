using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Win_AirMap.Models;
using Win_JapanMap.Aircraft;
using Win_JapanMap.Services;
using System.Windows.Interop;

internal static partial class Program
{
    private static void TestPositionOpacity()
    {
        static RenderedAircraft Plane(double opacity, bool avoid) => new()
        {
            Key="position-test", Flight="ANA803", TypeCode="B788", Lat=35.55, Lon=139.79,
            GroundSpeedKt=150, TrackDeg=90, AltitudeFt=1000, DisplayState=AircraftDisplayState.ClimbOut,
            PositionOpacity=opacity, IsPositionEstimated=opacity<1, AvoidNewTracking=avoid
        };
        var normal=Plane(1,false);
        var fading=Plane(.5,true);
        var hidden=Plane(0,true);
        var random=new Random(900);
        Check(LargeAircraftSelector.IsEligible(fading,120) && !LargeAircraftSelector.IsEligible(hidden,120),
            "Current tracking survives until the fade ends");
        var haneda=AirportTourPlanner.Airports.Single(x=>x.Code=="RJTT");
        foreach(var (plane,expected) in new[]{(normal,true),(fading,false),(Plane(.5,false),true),(hidden,false)})
        {
            Check((LargeAircraftSelector.Select([plane],120,null,random)!=null)==expected &&
                AirportTourVisitCamera.FindOrbitTargets([plane],true,120,true).ContainsKey("RJTT")==expected &&
                (AirportTourVisitCamera.AtAirport("RJTT",[plane],true,120,true).Departure!=null)==expected &&
                (AirportTourPlanner.NearbyAircraftCount(haneda,[plane])>0)==expected,
                "Position prediction gate for new tour shots");
        }

        const int w=768,h=432,n=TerrainExtent.Width;
        using var window=new HwndSource(new HwndSourceParameters("PositionOpacity",w,h){WindowStyle=0});
        using var renderer=new TileRenderer();
        renderer.Initialize(window.Handle,w,h);
        var site=new TerrainView(normal.Lon,normal.Lat,14);
        renderer.Upload(TerrainMesh.Build(site,new float[n*n],n,default),Enumerable.Repeat((byte)45,n*n*4).ToArray());
        renderer.Aspect=(float)w/h;
        renderer.Style=new() { GroundShadows=false };
        var adapter=new GeoAircraftAdapter();
        AircraftPose[] ConvertPlane(RenderedAircraft plane)=>adapter.ConvertFrame([plane],true,renderer.Style);
        foreach (bool readable in new[]{true,false})
        {
            var style=renderer.Style with { Labels=true, Readable=readable };
            string Caption(RenderedAircraft a)=>adapter.ConvertFrame([a],true,style).Single().Decoration!.Label;
            string measured=Caption(normal);
            Check(Caption(fading).Contains("推定") && Caption(normal)==measured && !measured.Contains("推定"),
                "Estimated flag invalidates the label cache in both directions");
        }
        var landing=new RenderedAircraft { Key="position-test", Flight="ANA803", TypeCode="B788", IsGround=true,
            DisplayState=AircraftDisplayState.LandingRoll, DisplayStateText="ARR / Landing",
            IsPositionEstimated=true, Lat=normal.Lat, Lon=normal.Lon, GroundSpeedKt=120, AltitudeFt=1000,
            RunwaySurfaceAltitudeFt=25, DetailsText="ANA803\nARR / Landing" };
        var ground=adapter.ConvertFrame([landing],true,renderer.Style with { Labels=true }).Single();
        Check(ground.Ground && Math.Abs(ground.HeightMetres-25*.3048)<.001 &&
            ground.Decoration!.Label.Contains("推定") &&
            Win_JapanMap.GeoPreview.LargeFlightCaption(fading,"羽田").Contains("推定") &&
            !Win_AirMap.ViewModels.MainViewModel.CanRelayAircraftState(landing) &&
            !Win_AirMap.ViewModels.MainViewModel.CanRelayAircraftState(fading) &&
            Win_AirMap.ViewModels.MainViewModel.CanRelayAircraftState(normal),
            "Estimated landing label, ground height, confirmed-only chat relay");
        var full=ConvertPlane(normal);
        var half=ConvertPlane(fading);
        Check(full.Single().PositionOpacity==1 && half.Single().PositionOpacity==.5f && ConvertPlane(hidden).Length==0,
            "Position fade survives aircraft conversion");
        var motion=new AircraftMotion();
        motion.Replace(full,0,0);
        motion.Replace(half,.1,.2);
        Check(Math.Abs(motion.Sample(normal.Key,.2)!.Value.PositionOpacity-.75f)<.001,
            "Stationary fade interpolates between display samples");
        renderer.FocusHeight=(float)full[0].HeightMetres;
        renderer.LargeOrbitBaseDistance=12000;
        int Pixels(AircraftPose[] poses)
        {
            renderer.UpdateAircraft(poses);
            renderer.Draw(0,.1f,600,1,true);
            return renderer.AircraftPixels;
        }
        foreach(bool tracked in new[]{false,true})
        {
            renderer.LargeOrbitTargetKey=tracked?normal.Key:null;
            int before=Pixels(full), during=Pixels(half);
            Check(before>50 && during>before*.35 && during<before*.65,
                $"Position fade tracked={tracked}: {before} -> {during} pixels");
        }
        Console.WriteLine("PASS position fade in orbit and ordinary views, interpolation, selection and tracking continuity");
    }
}
