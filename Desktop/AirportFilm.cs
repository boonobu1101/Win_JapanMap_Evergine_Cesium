using CommonGeoRenderer;
using Win_AirMap.Models;
using Win_AirMap.Services;
using Win_JapanMap.Services;
using Win_JapanMap.Settings;
using System.Windows;
using static Win_JapanMap.Settings.AirportFilmMode;

namespace Win_JapanMap;

internal sealed partial class GeoPreview
{
    private sealed class AirportArrival(AirportEntry entry, AirportTourVisitCamera? camera, AirportFilmMode? test)
    {
        internal readonly AirportEntry Entry = entry;
        internal readonly AirportTourVisitCamera? Camera = camera;
        internal readonly AirportFilmMode? Test = test;
        internal double? WaitingSince, Started;
    }

    private sealed class AirportStay(AirportTourShot shot, AirportFilmPath path,
        string? target, double seconds, AirportFilmOption option)
    {
        internal readonly AirportTourShot Shot = shot;
        internal readonly AirportFilmOption Option = option;
        internal readonly AirportFilmPath Path = path;
        internal readonly string? Target = target;
        internal readonly double Seconds = seconds;
        internal double? Started;
        internal double? WaitingSince;
        internal bool Finished;
        internal AirportFilmPose Last = path.Sample(0);
        internal double? Returning;
    }

    private AirportArrival? arrival;
    private AirportStay? airportStay;
    private double? airportTestUntil;
    private Action? restoreAirportTest;

    private AirportFilmEnvironment Conditions(TourAirport airport) =>
        wide.FilmEnvironment(airport, latest, vm.IsDataPlaying && vm.DataPlaybackTime is {} time
            ? new DateTimeOffset(time) : DateTimeOffset.UtcNow, vm.Settings.MaxAgeSeconds);

    private AirportEntry ChooseEntry(AirportTourShot shot, AirportFilmMode? test = null)
    {
        var sky = Conditions(shot.Airport);
        var entry = test.HasValue ? (test <= Bank ? test.Value : Direct) :
            fixedTour.EnableBit ? Direct : AirportFilmSelection.Approach(tour, sky, Random.Shared, tour.EnableBit ? tourHistory : null);
        return new(shot, entry, sky, tour, Random.Shared);
    }

    private void ShowShot(AirportTourShot shot)
    {
        tourTransition?.Cancel();
        ShowAirportStop(new(shot));
    }

    private void ShowAirportStop(TourStop stop, AirportFilmMode? test = null)
    {
        var shot = stop.Shot!;
        LeaveFixedTour();
        StopPlaneOrbit();
        lastAirport=shot.Airport; planned=null; playingViews=false;
        UpdateFlightAwareAirportSelection(latestInput, force:true);
        selecting=true; airports.SelectedItem=lastAirport; selecting=false;
        airportName.Text=lastAirport.Name; english.Text=lastAirport.EnglishName;
        bool waitingForAircraft = !test.HasValue && tour.EnableBit && !tour.AirportGroup.EnableBit && stop.Camera == null;
        var entry = stop.Entry ?? ChooseEntry(shot,waitingForAircraft ? Direct : test);
        if (test.HasValue) airportTestUntil = double.PositiveInfinity;
        wide.StartAirportEntry(entry);
        detail!.FollowTour(shot);
        airport!.FollowTour(shot);
        if (waitingForAircraft) nextTour=DateTime.Now;
        else if (entry.Mode != Direct || test.HasValue)
            arrival = new(entry, stop.Camera, test);
        else BeginAirportStay(shot,stop.Camera,null,entry.Mode);
        TickLabels();
    }

    private void CancelAirportApproach()
    {
        if (nextTour == DateTime.MaxValue) nextTour=DateTime.Now.AddSeconds(tour.StaySeconds);
        arrival=null;
        airportStay=null;
        airportTestUntil=null;
        restoreAirportTest=null;
        wide.EndAirportFilm();
    }

    private void AdvanceAirportApproach(double now)
    {
        if (arrival is not {} active) return;
        var entry = active.Entry;
        bool enabled = active.Test.HasValue || tour.AirportApproachEnableBit &&
            (entry.Mode == Overhead || tour.AirportCinematicApproachEnableBit);
        if (active.Started == null)
        {
            active.WaitingSince ??= now;
            if (enabled && !wide.AirportMapReady && now-active.WaitingSince.Value<30) return;
            active.Started=now;
        }
        double progress = enabled && entry.Seconds>0 ? Math.Clamp((now-active.Started.Value)/entry.Seconds,0,1) : 1;
        wide.MoveAirportCamera(entry.Shot.Airport,entry.Sample(progress),end:progress>=1);
        if (progress<1) return;
        arrival=null;
        wide.EndAirportFilm();
        BeginAirportStay(entry.Shot,active.Camera,active.Test,entry.Mode);
    }

    private (RenderedAircraft? Arrival, RenderedAircraft? Departure) AirportTraffic(TourAirport airport, IReadOnlyList<RenderedAircraft>? traffic = null) =>
        AirportTourVisitCamera.AtAirport(airport.Code, traffic ?? latest, options.Wide.ShowGroundEnableBit,
            vm.Settings.MaxAgeSeconds, options.ShowFlightsUnrelatedToJapanEnableBit, tour.AircraftLandLimitKm);

    private void BeginAirportStay(AirportTourShot shot, AirportTourVisitCamera? selected, AirportFilmMode? test, AirportFilmMode entry)
    {
        wide.Orbit=false;
        if (test is <= Bank)
        {
            airportTestUntil=GeoPane.Now+4;
            return;
        }
        nextTour=DateTime.Now.AddSeconds(Math.Max(1,AirportTourPlanner.StayDurationSeconds(tour.StaySeconds,shot)));
        if (!test.HasValue && !tour.EnableBit) return;

        var (landing,departure)=AirportTraffic(shot.Airport,TourTraffic(selected?.ExcludeSpecial == true));
        var tower=landing ?? departure;
        if (selected?.Mode == AirportTourCameraMode.AircraftOrbit)
        {
            var aircraft=(planeTourCount+1)%10==0 ? departure ?? landing : tower;
            if (aircraft == null)
            {
                nextTour=DateTime.Now;
                return;
            }
            planeTourCount++;
            tourHistory.Record(tour,new(selected.Mode));
            StartPlaneOrbit(aircraft,2500,18,tour.AircraftOrbitSpeedDegPerSecond,"通常旋回",true);
            return;
        }
        var sky=Conditions(shot.Airport);
        bool models=options.Wide.ShowModelsEnableBit;
        var chosen=test;
        if (!test.HasValue)
        {
            var stay=AirportFilmSelection.Stay(tour,sky,Random.Shared,models && tower!=null,models && departure!=null,
                selected == null ? null : tourHistory);
            if (selected != null) tourHistory.Record(tour,new(selected.Mode),entry,stay);
            wide.Orbit=stay.Orbit;
            chosen=stay.Film;
        }
        if (chosen is not {} mode) return;
        var target=mode switch { Tower=>tower, Departure=>departure, _=>null };
        if (mode is Tower or Departure && target==null)
        {
            if (test.HasValue) airportTestUntil=GeoPane.Now+2;
            return;
        }
        var duration=tour.StaySeconds / tour.AirportFilmSpeed;
        airportStay=new(shot,new(shot,mode,sky,Random.Shared),target?.Key,duration,tour.Film(mode));
        nextTour=DateTime.MaxValue; // Starts on the first visible frame after the fade.
    }

    private bool AdvanceAirportStay(double now)
    {
        if (airportStay is not {} stay || stay.Finished) return false;
        if (stay.Started == null)
        {
            stay.WaitingSince ??= now;
            if (!wide.AirportMapReady && now-stay.WaitingSince.Value<30) return false;
            stay.Started=now;
            nextTour=DateTime.Now.AddSeconds(stay.Seconds);
            if (airportTestUntil.HasValue) airportTestUntil=now+stay.Seconds+2;
        }
        AirportFilmTarget? target=null;
        if (stay.Returning==null && stay.Target is {} key && CurrentFlight(key) is {} plane && options.Wide.ShowModelsEnableBit &&
            (!plane.IsGround || options.Wide.ShowGroundEnableBit))
            target=wide.AirportTarget(stay.Shot.Airport,plane,now);
        if (stay.Returning!=null || (stay.Target!=null && target==null) ||
            (!airportTestUntil.HasValue && (!tour.AirportCinematicStayEnableBit || !stay.Option.EnableBit)))
        {
            // Ease out of a lost fix or a disabled camera without jumping to another subject.
            stay.Returning ??= now;
            double t=Math.Clamp((now-stay.Returning.Value)/6,0,1);
            wide.MoveAirportCamera(stay.Shot.Airport,stay.Path.ReturnToAirport(stay.Last,t),end:t>=1);
            if (t>=1)
            {
                airportStay=null;
                wide.EndAirportFilm();
                if (airportTestUntil.HasValue) airportTestUntil=now+2;
            }
            return true;
        }
        double progress=Math.Clamp((now-stay.Started.Value)/stay.Seconds,0,1);
        stay.Last=stay.Path.Sample(progress,target);
        wide.MoveAirportCamera(stay.Shot.Airport,stay.Last,end:progress>=1);
        stay.Finished=progress>=1;
        return true;
    }

    private void StartAirportTest(string code, AirportFilmMode mode)
    {
        if (!wide.IsVisible) { MessageBox.Show(this,"Wide を表示してからテストしてください。"); return; }
        var airport = code.Length==0 ? lastAirport : AirportTourPlanner.NextSpecifiedAirport(code,null);
        if (airport==null) { MessageBox.Show(this,"テストする空港のコードを確認してください。"); return; }
        if (mode is Tower or Departure && !options.Wide.ShowModelsEnableBit)
        {
            MessageBox.Show(this,"航空機表示で Wide の機体をオンにしてください。");
            return;
        }
        var sky=Conditions(airport);
        var (landing,departure)=AirportTraffic(airport);
        if (!AirportFilmSelection.Available(mode,sky,landing!=null || departure!=null,departure!=null) && mode!=Cloud)
        {
            MessageBox.Show(this,mode switch
            {
                Sea => "海上から接近できる空港を指定してください（例 RJBB）。",
                City => "近くに都市のある空港を指定してください（例 RJTT）。",
                Terminal => "駐機中の機体がある空港か主要空港を指定してください。",
                Departure => "この空港に追尾可能な離陸機がいません。ライブ受信中または過去データ再生中にお試しください。",
                _ => "この空港に追尾可能な離着陸機がいません。ライブ受信中または過去データ再生中にお試しください。"
            });
            return;
        }
        tourTransition?.Cancel();
        CancelFixedTour();
        wide.CancelPreload();
        wide.SetFade(0);
        preloadCycle=-1;
        var restore = restoreAirportTest ?? CaptureAirportTestState();
        ShowAirportStop(new(planner.PlanManualShot(airport,tour)),mode);
        restoreAirportTest = restore;
    }

    private Action CaptureAirportTestState()
    {
        var previous=lastAirport;
        bool playing=playingViews;
        var restoreWide=wide.CaptureTestView();
        var restoreDetail=detail!.CaptureTestView();
        var restoreLocal=airport!.CaptureTestView();
        return () =>
        {
            lastAirport=previous;
            selecting=true; airports.SelectedItem=previous; selecting=false;
            airportName.Text=previous?.Name ?? "";
            english.Text=previous?.EnglishName ?? "";
            UpdateFlightAwareAirportSelection(latestInput,force:true);
            if (tour.EnableBit || fixedTour.EnableBit) return;
            restoreWide();
            restoreDetail();
            restoreLocal();
            playingViews=playing;
            legStart=GeoPane.Now;
        };
    }

    private void FinishAirportTest()
    {
        var restore=restoreAirportTest;
        CancelAirportApproach();
        restore?.Invoke();
        if (fixedTour.EnableBit) StartFixedTour();
        else if (tour.EnableBit) nextTour=DateTime.Now;
        TickLabels();
    }
}

internal sealed partial class GeoPane
{
    private float? airportFilmDistance;
    private const int MiddlePoint = TerrainExtent.Width/2*(TerrainExtent.Width+1);

    internal Action CaptureTestView()
    {
        var savedView=new Bookmark("",view,yaw,tilt,scale,renderer.LookUp,Ground:ground);
        var savedShot=latest;
        bool wasOrbiting=Orbit;
        return () =>
        {
            if (closed) return;
            latest=savedShot;
            ground=savedView.Ground;
            yaw=savedView.Yaw;
            tilt=savedView.Tilt;
            renderer.LookUp=savedView.LookUp;
            Orbit=wasOrbiting;
            SetCenter(savedView.View);
        };
    }

    internal void StartAirportEntry(AirportEntry entry)
    {
        Orbit=false;
        ground=default;
        EndAirportFilm();
        var pose=entry.Sample(0);
        yaw=(float)pose.Yaw;
        tilt=(float)pose.Tilt;
        renderer.LookUp=(float)pose.LookUp;
        if (entry.Mode != Direct)
        {
            airportFilmDistance=(float)pose.Distance;
            renderer.CameraOffset=new((float)pose.East,(float)pose.North,(float)pose.Height);
        }
        SetCenter(entry.StartView);
    }

    internal void EndAirportFilm()
    {
        airportFilmDistance=null;
        renderer.CameraOffset=default;
        renderer.CameraRoll=0;
    }

    internal void MoveAirportCamera(TourAirport airport, AirportFilmPose pose, bool end)
    {
        yaw=(float)pose.Yaw;
        tilt=(float)pose.Tilt;
        renderer.LookUp=(float)pose.LookUp;
        renderer.CameraRoll=(float)pose.Roll;
        renderer.CameraOffset=new((float)pose.East,(float)pose.North,(float)pose.Height);
        airportFilmDistance=(float)pose.Distance;
        view=AirportEntry.MapFor(airport,pose);
        // Movement stays in metres on the resident grid and cannot invalidate
        // terrain or consume the prepared next airport on every frame.
        if ((end || pending==null) && displayed?.Camera!=view.Camera)
            Navigate(view,trackingFlight:true);
        drawPending=true;
        Subscribe();
    }

    internal AirportFilmTarget? AirportTarget(TourAirport airport,RenderedAircraft plane,double now)
    {
        var sample=renderer.SampleAircraft(plane.Key,now);
        double lat=sample?.Latitude ?? plane.Lat, lon=sample?.Longitude ?? plane.Lon;
        var local=GeoMath.ToLocalMeters(lat,lon,null,false,airport.Latitude,airport.Longitude,1);
        if (!float.IsFinite(local.X+local.Z) || local.LengthSquared()>32000d*32000) return null;
        double alt=sample?.HeightMetres ?? (plane.AltitudeFt ?? 0)*GeoMath.FeetToMeters;
        double height=Math.Clamp(alt*renderer.Style.AltitudeScale,20,400000);
        double center=airport.ElevationMeters*scale;
        bool onGround=sample?.Ground ?? plane.IsGround;
        if (renderer.Ground is {} points)
        {
            center=points.Elevation(MiddlePoint)*scale;
            double? runway=sample?.RunwayMetres ?? plane.RunwaySurfaceAltitudeFt*GeoMath.FeetToMeters;
            if (onGround || alt-runway<45)
            {
                float groundHeight=GroundCamera.SurfaceHeight(points,0,0,0,0,scale,local.X,local.Z)+3;
                double clearance=Math.Max(0,alt-(runway??alt));
                double t=Math.Clamp(clearance/45,0,1);
                height=onGround ? groundHeight : clearance*renderer.Style.AltitudeScale+
                    double.Lerp(groundHeight,(runway??alt)*renderer.Style.AltitudeScale,t*t*(3-2*t));
            }
        }
        return new(local.X,local.Z,height-center,sample?.TrackDegrees ?? plane.TrackDeg ?? 0);
    }
}
