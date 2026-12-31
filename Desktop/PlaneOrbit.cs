using CommonGeoRenderer;
using Win_AirMap.Models;
using Win_JapanMap.Services;
using Win_JapanMap.Settings;
using CommonGeoRenderer.Native;
using System.Windows;

namespace Win_JapanMap;

internal sealed partial class GeoPreview
{
    private string? orbitKey;
    private double orbitDistance,orbitPitch,orbitRate,orbitStarted;
    private string orbitMode="通常旋回";
    private bool automaticOrbit;
    private int planeTourCount;
    private string? previousLargeKey;
    private bool largeOrbitActive;
    private double approachDuration;
    private LargeAircraftFollowPath? largeFollow;
    private static string FlightName(RenderedAircraft plane) =>
        string.IsNullOrWhiteSpace(plane.Flight) ? plane.Key : plane.Flight;

    // Reuse only the index, never the aircraft from an older frame. The
    // display order can change, so verify the key before using the fast path.
    private int orbitIndex;
    private RenderedAircraft? CurrentFlight(string key)
    {
        if(orbitIndex>=latest.Count || latest[orbitIndex].Key!=key)
        {
            orbitIndex=0;
            while(orbitIndex<latest.Count && latest[orbitIndex].Key!=key)orbitIndex++;
            if(orbitIndex==latest.Count)return null;
        }
        var plane=latest[orbitIndex];
        return plane.IsFresh(vm.Settings.MaxAgeSeconds) ? plane : null;
    }

    private RenderedAircraft? CurrentLarge(string key) =>
        (solarTesting || (tour.EnableBit && tour.LargeAircraftOrbitEnableBit)) &&
        CurrentFlight(key) is {} plane && LargeAircraftSelector.IsEligible(plane,vm.Settings.MaxAgeSeconds)
            ? plane : null;

    private async Task ShowLargeOrbit(RenderedAircraft plannedPlane, LargeAircraftFollowPath? follow, CancellationToken ct)
    {
        // Keep the airport itinerary and its five-visit cycle intact during this cut.
        preloadCycle=-1;
        if(tour.PreloadEnableBit)
        {
            wide.PreloadLargeOrbit(plannedPlane,tour.LargeAircraftOrbitDistanceMeters,follow);
            await wide.WaitPreload(ct);
        }
        ct.ThrowIfCancellationRequested();
        if(CurrentLarge(plannedPlane.Key)==null){ nextTour=DateTime.Now; return; }
        tourCameraLocked=true;
        if(tour.FadeOutBeforeCameraChangeEnableBit) await wide.FadeTo(1,tour.FadeSeconds,ct);
        ct.ThrowIfCancellationRequested();
        if(CurrentLarge(plannedPlane.Key) is not {} plane){ nextTour=DateTime.Now; return; }
        StopPlaneOrbit();
        previousLargeKey=plane.Key;
        BeginLargeView(plannedPlane,plane,follow);
        await wide.WaitDestination(ct);
        ct.ThrowIfCancellationRequested();
        if(!largeOrbitActive)return;
        if(CurrentLarge(plane.Key) is not {} live)
        {
            StopPlaneOrbit();
            nextTour=DateTime.Now;
            return;
        }
        // Recenter on the live pose after loading the map around the earlier preload position.
        wide.TrackFlight(live,orbitDistance,orbitPitch,orbitRate,0,0,orbitMode,true,GeoPane.Now,approachDuration,follow);
        if(tour.FadeOutBeforeCameraChangeEnableBit) await wide.FadeTo(0,tour.FadeSeconds,ct);
        orbitStarted=GeoPane.Now;
        nextTour=DateTime.Now.AddSeconds(follow?.TotalSeconds ??
            LargeAircraftOrbitPath.Duration(approachDuration,tour.StaySeconds));
    }

    private void BeginLargeView(RenderedAircraft plannedPlane, RenderedAircraft plane, LargeAircraftFollowPath? follow)
    {
        largeFollow=follow;
        approachDuration=follow.HasValue ? LargeAircraftFollowPath.ApproachSeconds : tour.LargeAircraftApproachSeconds;
        StartPlaneOrbit(plane,tour.LargeAircraftOrbitDistanceMeters,5,
            tour.LargeAircraftOrbitSpeedDegPerSecond,"通常旋回",true);
        largeOrbitActive=true;
        TickLabels();
        wide.StartLargeOrbitView(plannedPlane,plane,orbitDistance,follow,tour);
    }

    internal static string LargeFlightCaption(RenderedAircraft plane, string destination)
    {
        static string Value(double? value, string unit) =>
            value is double n && double.IsFinite(n) ? $"{n:#,0} {unit}" : "—";
        string arrival=string.IsNullOrWhiteSpace(destination) ? "—" : destination;
        string route=$"{plane.TypeCode}   行先 {arrival}".TrimStart();
        return $"{route}\n高度 {Value(plane.AltitudeFt,"ft")}   速度 {Value(plane.GroundSpeedKt,"kt")}";
    }

    private bool solarTesting;
    private static string NormalizeTarget(string value) =>
        string.Concat(value.Where(c=>!char.IsWhiteSpace(c)&&c!='-')).ToUpperInvariant();

    private IEnumerable<RenderedAircraft> MatchingFlights(string target) =>
        latest.Where(a=>!a.IsGround && a.IsFresh(vm.Settings.MaxAgeSeconds) && target.Length>0
            && new[]{a.Key,a.Flight,a.ScheduleFlightNumber,a.Reg,a.ICAO}.Any(s=>NormalizeTarget(s)==target));

    private void StartSolarTest(string target, bool rising)
    {
        Window owner=settingsWindow??this;
        if(!wide.IsVisible){MessageBox.Show(owner,"Wide を表示してからテストしてください。");return;}
        var key=NormalizeTarget(target);
        var matches=key.Length==0 ? null : MatchingFlights(key)
            .Where(a=>LargeAircraftSelector.IsEligible(a,vm.Settings.MaxAgeSeconds)).Take(2).ToArray();
        if(matches?.Length>1){MessageBox.Show(owner,"複数機が一致しました。登録番号またはICAOを入力してください。");return;}
        var plane=matches==null ? LargeAircraftSelector.Select(latest,vm.Settings.MaxAgeSeconds,null,Random.Shared)
            : matches.FirstOrDefault();
        if(plane==null)
        {
            MessageBox.Show(owner,matches==null ? "飛行中の大型機がありません。ライブ受信またはデータ再生中にお試しください。"
                : "指定した飛行中の大型機が見つかりません。機体名を空欄にすると自動選択できます。");
            return;
        }
        var now=vm.IsDataPlaying && vm.DataPlaybackTime is {} playback ? new DateTimeOffset(playback) : DateTimeOffset.UtcNow;
        var sun=SolarFollow.Preview(now,plane.Lat,plane.Lon,(plane.AltitudeFt??0)*.3048,rising);
        tourTransition?.Cancel();
        CancelFixedTour();
        wide.CancelPreload();
        wide.SetFade(0);
        planned=null;
        preloadCycle=-1;
        StopPlaneOrbit();
        solarTesting=true;
        wide.BeginSolarTest();
        BeginLargeView(plane,plane,new LargeAircraftFollowPath(0,0,500+Random.Shared.NextDouble()*200,sun));
    }

    private void FinishSolarTest()
    {
        StopPlaneOrbit();
        if(fixedTour.EnableBit)StartFixedTour();
        else if(tour.EnableBit)nextTour=DateTime.Now;
        else if(playingViews)legStart=GeoPane.Now;
        else if(resumeAirportTour)StopManualPlaneOrbit();
    }

    private bool resumeAirportTour;
    private IReadOnlyDictionary<string,RenderedAircraft> GetOrbitTargets()
        => tour.AircraftOrbitEnableBit
            ? AirportTourVisitCamera.FindOrbitTargets(latest,options.Wide.ShowGroundEnableBit,vm.Settings.MaxAgeSeconds,
                options.ShowFlightsUnrelatedToJapanEnableBit,preferDeparture:(planeTourCount+1)%10==0)
            : new Dictionary<string,RenderedAircraft>();
    private void StopManualPlaneOrbit()
    {
        if(solarTesting){FinishSolarTest();return;}
        StopPlaneOrbit();
        if(resumeAirportTour)
        {
            tour.EnableBit=true;
            nextTour=DateTime.Now;
        }
        resumeAirportTour=false;
    }

    private void StartManualPlaneOrbit(string target,double distance,double pitch,double speed,string mode)
    {
        var candidates=MatchingFlights(NormalizeTarget(target)).Take(2).ToArray();
        if(candidates.Length!=1){MessageBox.Show(this,candidates.Length==0?"一致する飛行中の機体がありません。":"複数機が一致しました。登録番号またはICAOを入力してください。");return;}
        var aircraft=candidates[0];
        if(mode=="開始・適用")mode=orbitKey==null?"通常旋回":orbitMode;
        if(orbitKey==aircraft.Key && !automaticOrbit)
        {
            orbitDistance=distance;orbitPitch=pitch;orbitRate=speed;orbitMode=mode;
            return;
        }
        bool resume=tour.EnableBit || resumeAirportTour;
        StopViews();
        resumeAirportTour=resume;
        StartPlaneOrbit(aircraft,distance,pitch,speed,mode,false);
    }

    private void StartPlaneOrbit(RenderedAircraft aircraft,double distance,double pitch,double rate,string mode,bool automatic)
    {
        orbitKey=aircraft.Key;orbitDistance=distance;orbitPitch=pitch;orbitRate=rate;orbitMode=mode;automaticOrbit=automatic;orbitStarted=GeoPane.Now;
        wide.Orbit=false;
        wide.BeginFlightOrbit(aircraft.TrackDeg??0);
    }

    private void StopPlaneOrbit()
    {
        CancelAirportApproach();
        if(largeOrbitActive)
        {
            airportName.Text=lastAirport?.Name??"";
            english.Text=lastAirport?.EnglishName??"";
        }
        largeFollow=null;
        largeOrbitActive=false;
        orbitKey=null;
        wide.EndFlightOrbit();
        if(solarTesting)
        {
            solarTesting=false;
            wide.EndSolarTest();
        }
    }

    private void EndMissingFlight()
    {
        if(solarTesting){FinishSolarTest();return;}
        if(!automaticOrbit){StopManualPlaneOrbit();return;}
        StopPlaneOrbit();
        nextTour=DateTime.Now;
    }

    private void TickPlaneOrbit(double now, double delta)
    {
        if(orbitKey==null || !wide.IsVisible)return;
        if(solarTesting && now-orbitStarted>=LargeAircraftFollowPath.DurationSeconds){FinishSolarTest();return;}
        if(automaticOrbit && !solarTesting && !tour.EnableBit){StopPlaneOrbit();return;}
        var a=largeOrbitActive ? CurrentLarge(orbitKey) : CurrentFlight(orbitKey);
        if(a==null){EndMissingFlight();return;}
        wide.TrackFlight(a,orbitDistance,orbitPitch,orbitRate,delta,now-orbitStarted,orbitMode,automaticOrbit,now,largeOrbitActive ? approachDuration : 0,largeFollow);
    }
}

internal sealed partial class GeoPane
{
    // The map zoom is capped at level 14; the camera may continue toward the aircraft.
    private float? largeOrbitDistance;
    private FlybyAnchor? flybyAnchor;
    private double lastFlightTerrain=-10;
    private DateTimeOffset? realSolarTime,orbitSolarTime;
    private double solarLat,solarLon,solarElevation;
    private string? solarMode;
    private bool wasOrbiting;
    private Bookmark? beforeSolarTest;
    internal void BeginSolarTest()
    {
        wasOrbiting=Orbit;
        beforeSolarTest=new Bookmark("",view,yaw,tilt,scale,renderer.LookUp,Ground:ground);
        renderer.SolarPreview=true;
    }

    internal void EndSolarTest()
    {
        renderer.SolarPreview=false;
        if(beforeSolarTest is not {} b || closed)return;
        beforeSolarTest=null;
        Orbit=wasOrbiting;
        ground=b.Ground;
        renderer.LookUp=b.LookUp;
        yaw=b.Yaw;
        tilt=b.Tilt;
        SetCenter(b.View);
    }

    internal SolarFollow? NearSunEvent(RenderedAircraft plane, DateTimeOffset now) =>
        renderer.Style.Atmosphere && !(renderer.Style.Night && renderer.Style.ForceNight)
            ? SolarFollow.NearEvent(now,plane.Lat,plane.Lon,(plane.AltitudeFt??0)*.3048)
            : null;

    internal void BeginFlightOrbit(double track) { ground=default; yaw=-(float)(track*Math.PI/180); Subscribe(); }
    internal void EndFlightOrbit()
    {
        renderer.AnimateSun=false;
        renderer.LargeOrbitTargetKey=null;
        renderer.TrackingEffects=default;
        flightEffectsSettings=null;
        renderer.LargeOrbitBaseDistance=0;
        largeOrbitDistance=null;
        flybyAnchor=null;
        renderer.FocusHeight=null;
        orbitSolarTime=null;solarMode=null;
        renderer.SolarTime=realSolarTime;
        if(!closed){drawPending=true;Subscribe();}
    }
    internal void UpdateSolarTime(DateTime? time)
    {
        realSolarTime=time.HasValue?new DateTimeOffset(time.Value):null;
        if(orbitSolarTime.HasValue || renderer.SolarTime==realSolarTime)return;
        renderer.SolarTime=realSolarTime;
        drawPending=true;Subscribe();
    }
    private DateTimeOffset OrbitSun(double lat,double lon,double height,string mode)
    {
        double desired=1-Math.Acos(6378137/(6378137+Math.Max(0,height)))*180/Math.PI;
        if(orbitSolarTime.HasValue && solarMode==mode && Math.Abs(lat-solarLat)<.05 && Math.Abs(lon-solarLon)<.05 &&
           Math.Abs(desired-solarElevation)<.05)return orbitSolarTime.Value;
        var offset=TimeSpan.FromMinutes(lon*4);
        var reference=(realSolarTime??DateTimeOffset.UtcNow).UtcDateTime+offset;
        var noon=new DateTimeOffset(reference.Date.AddHours(12)-offset,TimeSpan.Zero);
        bool morning=mode=="朝日";
        var low=morning?noon.AddHours(-12):noon;
        var high=morning?noon:noon.AddHours(12);
        for(int i=0;i<18;i++)
        {
            var mid=low+(high-low)/2;
            if((FlightLighting.Elevation(mid,lat,lon)<desired)==morning)low=mid;
            else high=mid;
        }
        orbitSolarTime=low+(high-low)/2;solarLat=lat;solarLon=lon;solarElevation=desired;solarMode=mode;
        return orbitSolarTime.Value;
    }
    private static TerrainView LargeStart(RenderedAircraft plane,double distance,LargeAircraftFollowPath? follow)
    {
        var center=new TerrainView(plane.Lon,plane.Lat,9);
        var start=follow?.Sample(0,0) ?? LargeAircraftOrbitPath.Sample(0,0,distance,0,1);
        return (center with { Zoom=9+Math.Log2(center.Distance/start.Distance) }).Clamp();
    }

    internal void PreloadLargeOrbit(RenderedAircraft plane,double distance,LargeAircraftFollowPath? follow) =>
        PreloadView(LargeStart(plane,distance,follow),plane.Key);

    private AirportTourSettings? flightEffectsSettings;
    private int contrailRoll;
    private float effectSeed;

    private void UpdateFlightEffects(RenderedAircraft plane)
    {
        if (flightEffectsSettings is not {} settings) return;
        renderer.TrackingEffects = new TrackedFlightEffects(effectSeed,settings.LargeAircraftSwayEnableBit,
            settings.LargeAircraftContrailEnableBit && contrailRoll<settings.LargeAircraftContrailPercent,
            settings.LargeAircraftContrailAltitudeFt*.3048f,(float)(plane.GroundSpeedKt??0)*.514444f);
    }

    internal void StartLargeOrbitView(RenderedAircraft planned,RenderedAircraft current,double distance,
        LargeAircraftFollowPath? follow,AirportTourSettings settings)
    {
        // One draw per visit, independent of camera choice and frame rate.
        flightEffectsSettings=settings;
        contrailRoll=Random.Shared.Next(100);
        effectSeed=Random.Shared.NextSingle()*256;
        UpdateFlightEffects(current);
        renderer.LargeOrbitTargetKey=current.Key;
        renderer.LargeOrbitBaseDistance=follow.HasValue ? 12000f : (float)distance;
        var start=follow?.Sample(0,current.TrackDeg??0) ?? LargeAircraftOrbitPath.Sample(0,current.TrackDeg??0,distance,0,1);
        largeOrbitDistance=(float)start.Distance;
        renderer.FocusHeight=(float)((current.AltitudeFt??0)*.3048*renderer.Style.AltitudeScale);
        renderer.LookUp=0;
        yaw=(float)start.Yaw;
        tilt=(float)(start.Pitch*Math.PI/180);
        if(follow?.Sun is {} sun) ApplySolarPose(sun,0,current.Lat,current.Lon);
        lastFlightTerrain=-10;
        SetCenter(LargeStart(planned,distance,follow));
    }

    private void ApplySolarPose(SolarFollow sun, double elapsed, double lat, double lon)
    {
        var pose=sun.Sample(elapsed,lat,lon,renderer.FocusHeight??0);
        renderer.AnimateSun=true;
        renderer.SolarTime=orbitSolarTime=pose.Time;
        yaw=(float)pose.Yaw;
        tilt=(float)(pose.Pitch*Math.PI/180);
    }

    internal void TrackFlight(RenderedAircraft aircraft,double distance,double pitch,double rate,double delta,double elapsed,string mode,bool automatic,double now,double approachSeconds=0,LargeAircraftFollowPath? follow=null)
    {
        UpdateFlightEffects(aircraft);
        var sample=renderer.SampleAircraft(aircraft.Key,now);
        double lat=sample?.Latitude??aircraft.Lat,lon=sample?.Longitude??aircraft.Lon;
        double altitude=sample?.HeightMetres??(aircraft.AltitudeFt??0)*.3048;
        if(aircraft.IsGround)altitude=(aircraft.RunwaySurfaceAltitudeFt??aircraft.AltitudeFt??0)*.3048;
        renderer.FocusHeight=(float)Math.Max(0,altitude*(aircraft.IsGround?renderer.Style.TerrainScale:renderer.Style.AltitudeScale));
        renderer.LookUp=0;
        double pitchRad=Math.Clamp(pitch*Math.PI/180,.015,1.31);
        if(follow?.Sun is {} sunPath)
        {
            ApplySolarPose(sunPath,elapsed,lat,lon);
            pitchRad=tilt;
            distance=LargeAircraftOrbitPath.Travel(100_000,follow.Value.Distance,elapsed/LargeAircraftFollowPath.ApproachSeconds);
            largeOrbitDistance=(float)distance;
        }
        else if(mode=="朝日" || mode=="夕日")
        {
            renderer.AnimateSun=true;
            var time=OrbitSun(lat,lon,renderer.FocusHeight.Value+distance*Math.Sin(pitchRad),mode);
            renderer.SolarTime=time;
            var (elevation,sun)=FlightLighting.Sun(time,lat,lon);
            yaw=(float)-Math.Atan2(sun.X,sun.Y);
            double fov=Math.Atan(Math.Tan(Math.PI/6)/Math.Max(1,renderer.Aspect));
            pitchRad=Math.Clamp(Math.Min(pitchRad,fov*.8-elevation*Math.PI/180),.015,1.31);
        }
        else
        {
            if(orbitSolarTime.HasValue){renderer.AnimateSun=false;orbitSolarTime=null;solarMode=null;renderer.SolarTime=realSolarTime;}
            if(approachSeconds>0)
            {
                double track=sample?.TrackDegrees??aircraft.TrackDeg??0;
                var path=follow?.Sample(elapsed,track) ?? LargeAircraftOrbitPath.Sample(elapsed,track,distance,rate,approachSeconds);
                if (follow?.Shot is { Kind: AircraftShotKind.Flyby } && elapsed >= approachSeconds)
                {
                    flybyAnchor ??= FlybyAnchor.Place(lat, lon, renderer.FocusHeight.Value, path);
                    path = flybyAnchor.Value.LookAt(lat, lon, renderer.FocusHeight.Value);
                }
                yaw=(float)path.Yaw;
                pitchRad=path.Pitch*Math.PI/180;
                distance=path.Distance;
                largeOrbitDistance=(float)distance;
            }
            else if(automatic)
            {
                double track=sample?.TrackDegrees??aircraft.TrackDeg??0;
                double bearing=(track+180+90*Math.Sin(elapsed*rate/90))*Math.PI/180;
                yaw=(float)(Math.PI-bearing);
                pitchRad=Math.Atan2(800,2500);
                distance=Math.Sqrt(2500*2500+800*800);
            }
            else yaw-=(float)(rate*delta*Math.PI/180);
        }
        tilt=(float)pitchRad;
        var center=new TerrainView(lon,lat,9);
        var targetView=(center with{Zoom=9+Math.Log2(center.Distance/distance)}).Clamp();
        if (follow?.Shot != null && pitchRad < Math.PI/3)
        {
            // The mesh may lag the camera during LOD changes. Sample the loaded
            // terrain at the eye, then recheck after lifting it (radius changes).
            float floor = 0;
            if (displayed is {} mesh && groundPoints != null && groundPoints.TryGetTarget(out var points))
            {
                var (east, north) = TerrainExtent.Offset(mesh, targetView);
                for (int i=0; i<3; i++)
                {
                    float radius=(float)distance*MathF.Cos(tilt);
                    floor=Math.Max(floor,GroundCamera.SurfaceHeight(points,radius,east,north,yaw,scale));
                    float safe=LargeAircraftShot.ClearTerrain(tilt,(float)distance,renderer.FocusHeight.Value,floor);
                    if (safe <= tilt) break;
                    tilt=safe;
                }
            }
            else tilt=LargeAircraftShot.ClearTerrain(tilt,(float)distance,renderer.FocusHeight.Value,floor);
        }
        view=targetView;
        if(now-lastFlightTerrain>=1 && pending==null && (displayed==null || displayed.Value.Level!=targetView.Level ||
            Math.Abs(TerrainExtent.Offset(displayed.Value,targetView).East)>100 || Math.Abs(TerrainExtent.Offset(displayed.Value,targetView).North)>100))
        {
            lastFlightTerrain=now;Navigate(targetView, trackingFlight:true);
        }
        drawPending=true;Subscribe();
    }
}
