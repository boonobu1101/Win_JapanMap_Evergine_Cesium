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
    private double orbitSeconds;
    internal static string ShotName(AircraftShotKind kind) => kind switch
    {
        AircraftShotKind.Over => "上を回り込む",
        AircraftShotKind.Under => "下を回り込む",
        AircraftShotKind.Front => "前を回り込む",
        AircraftShotKind.Back => "後ろを回り込む",
        AircraftShotKind.Diagonal => "斜め旋回",
        AircraftShotKind.Wave => "波打つ旋回",
        AircraftShotKind.Free => "自由旋回",
        AircraftShotKind.Overtake => "追い越し撮影",
        AircraftShotKind.HeadOn => "正面すれ違い",
        AircraftShotKind.Top => "真上からの追尾",
        AircraftShotKind.Belly => "下からの見上げ",
        AircraftShotKind.Tail => "後方追尾",
        AircraftShotKind.Spiral => "螺旋降下 Orbit",
        AircraftShotKind.Flyby => "定点通過撮影",
        AircraftShotKind.PullAway => "引き離し撮影",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    internal static string OrbitName(LargeAircraftFollowPath? follow) => follow switch
    {
        null => "通常旋回",
        { Sun: {} sun } => sun.Rising ? "朝日追尾" : "夕日追尾",
        { Shot: {} shot } => ShotName(shot.Kind),
        _ => "固定追尾"
    };

    private void UpdateOrbitMode()
    {
        string name = orbitKey == null ? "" : largeOrbitActive ? OrbitName(largeFollow)
            : automaticOrbit ? "離着陸機追尾" : orbitMode;
        string status = "飛行機の追尾なし";
        if (name.Length > 0)
        {
            string source = flightPreviewActive ? "テスト" : automaticOrbit ? "自動" : "手動";
            status = $"撮影中　{source}・{name}";
            if (largeOrbitActive)
            {
                double elapsed = tourCameraLocked ? 0 : Math.Max(0, GeoPane.Now - orbitStarted);
                string phase = elapsed < approachDuration ? "接近中" : "追尾中";
                status += $"　{phase}　残り {Math.Max(0, Math.Ceiling(largeViewSeconds - elapsed))} 秒";
            }
        }
        orbitLabel.Text = name.Length == 0 ? "View" : name;
        orbitLabel.ToolTip = status;
        if (settingsWindow is Win_AirMap.SettingsWindow w) w.OrbitModeStatus.Text = status;
    }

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
        return plane.PositionOpacity > 0 && plane.IsFresh(vm.Settings.MaxAgeSeconds) ? plane : null;
    }

    private RenderedAircraft? CurrentLarge(string key) =>
        (flightPreviewActive || (tour.EnableBit && tour.AircraftGroup.EnableBit)) &&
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
        if(CurrentLarge(plannedPlane.Key) is not { CanStartTracking:true }){ nextTour=DateTime.Now; return; }
        tourCameraLocked=true;
        if(tour.FadeOutBeforeCameraChangeEnableBit) await wide.FadeTo(1,tour.FadeSeconds,ct);
        ct.ThrowIfCancellationRequested();
        if(CurrentLarge(plannedPlane.Key) is not { CanStartTracking:true } plane){ nextTour=DateTime.Now; return; }
        StopPlaneOrbit();
        previousLargeKey=plane.Key;
        BeginLargeView(plannedPlane,plane,follow);
        await wide.WaitDestination(ct);
        ct.ThrowIfCancellationRequested();
        if(!largeOrbitActive)return;
        if(CurrentLarge(plane.Key) is not { CanStartTracking:true } live)
        {
            StopPlaneOrbit();
            nextTour=DateTime.Now;
            return;
        }
        // Recenter on the live pose after loading the map around the earlier preload position.
        wide.TrackFlight(live,orbitDistance,orbitPitch,orbitRate,0,0,orbitMode,true,GeoPane.Now,approachDuration,largeFollow,orbitSeconds);
        if(tour.FadeOutBeforeCameraChangeEnableBit) await wide.FadeTo(0,tour.FadeSeconds,ct);
        orbitStarted=GeoPane.Now;
        tourHistory.Record(tour,new(AirportTourCameraMode.LargeAircraftOrbit,follow));
        nextTour=DateTime.Now.AddSeconds(largeViewSeconds);
    }

    private void BeginLargeView(RenderedAircraft plannedPlane, RenderedAircraft plane, LargeAircraftFollowPath? follow)
    {
        largeFollow=follow?.WithTiming(tour);
        orbitSeconds=tour.LargeAircraftOrbitSeconds;
        approachDuration=largeFollow?.ApproachDuration ?? tour.LargeAircraftApproachSeconds;
        largeViewSeconds=largeFollow?.TotalSeconds ?? LargeAircraftOrbitPath.Duration(approachDuration,tour.StaySeconds,orbitSeconds);
        StartPlaneOrbit(plane,tour.LargeAircraftOrbitDistanceMeters,5,
            tour.LargeAircraftOrbitSpeedDegPerSecond,"通常旋回",true);
        largeOrbitActive=true;
        TickLabels();
        wide.StartLargeOrbitView(plannedPlane,plane,orbitDistance,largeFollow,tour);
    }

    internal static string LargeFlightCaption(RenderedAircraft plane, string destination)
    {
        static string Value(double? value, string unit) =>
            value is double n && double.IsFinite(n) ? $"{n:#,0} {unit}" : "—";
        string arrival=string.IsNullOrWhiteSpace(destination) ? "—" : destination;
        string route=$"{plane.TypeCode}   行先 {arrival}".TrimStart();
        if (plane.IsPositionEstimated) route += "（位置推定）";
        return $"{route}\n高度 {Value(plane.AltitudeFt,"ft")}   速度 {Value(plane.GroundSpeedKt,"kt")}";
    }

    private bool flightPreviewActive;
    private double largeViewSeconds;
    private static string NormalizeTarget(string value) =>
        string.Concat(value.Where(c=>!char.IsWhiteSpace(c)&&c!='-')).ToUpperInvariant();

    private static bool MatchesTarget(RenderedAircraft a, string key) =>
        key.Length>0 && (NormalizeTarget(a.Key)==key || NormalizeTarget(a.Flight)==key ||
            NormalizeTarget(a.ScheduleFlightNumber)==key || NormalizeTarget(a.Reg)==key || NormalizeTarget(a.ICAO)==key);

    internal static (RenderedAircraft? Plane, string? Error) FindPreviewTarget(
        IReadOnlyList<RenderedAircraft> planes, string target, double maxAgeSeconds)
    {
        var key=NormalizeTarget(target);
        if(key.Length==0)
        {
            var selected=LargeAircraftSelector.Select(planes,maxAgeSeconds,null,Random.Shared);
            return (selected,selected==null ? "飛行中の大型機がありません。ライブ受信またはデータ再生中にお試しください。" : null);
        }
        RenderedAircraft? match=null;
        foreach(var candidate in planes)
        {
            if(!LargeAircraftSelector.IsEligible(candidate,maxAgeSeconds) || !MatchesTarget(candidate,key))continue;
            if(match!=null)return (null,"複数機が一致しました。登録番号またはICAOを入力してください。");
            match=candidate;
        }
        return (match,match==null ? "指定した飛行中の大型機が見つかりません。機体名を空欄にすると自動選択できます。" : null);
    }

    private void StartFlightPreview(string target, AircraftPreview preview)
    {
        Window owner=settingsWindow??this;
        if(!wide.IsVisible){MessageBox.Show(owner,"Wide を表示してから実行してください。");return;}
        if(!options.Wide.ShowModelsEnableBit){MessageBox.Show(owner,"航空機表示で Wide の機体をオンにしてください。");return;}
        var (plane,error)=FindPreviewTarget(latest,target,vm.Settings.MaxAgeSeconds);
        if(plane==null){MessageBox.Show(owner,error!);return;}
        var now=vm.IsDataPlaying && vm.DataPlaybackTime is {} playback ? new DateTimeOffset(playback) : DateTimeOffset.UtcNow;
        var follow=preview.CreatePath(plane,now,tour.LargeAircraftOrbitDistanceMeters,Random.Shared);
        tourTransition?.Cancel();
        CancelFixedTour();
        wide.CancelPreload();
        wide.SetFade(0);
        planned=null;
        preloadCycle=-1;
        StopPlaneOrbit();
        flightPreviewActive=true;
        wide.BeginFlightPreview();
        BeginLargeView(plane,plane,follow);
    }

    private void FinishFlightPreview()
    {
        StopPlaneOrbit();
        if(fixedTour.EnableBit)StartFixedTour();
        else if(tour.EnableBit)nextTour=DateTime.Now;
        else if(playingViews)legStart=GeoPane.Now;
        else if(resumeAirportTour)StopManualPlaneOrbit();
    }

    private bool resumeAirportTour;
    private IReadOnlyDictionary<string,RenderedAircraft> GetOrbitTargets()
        => tour.AircraftGroup.EnableBit && tour.AircraftOrbitEnableBit && options.Wide.ShowModelsEnableBit
            ? AirportTourVisitCamera.FindOrbitTargets(latest,options.Wide.ShowGroundEnableBit,vm.Settings.MaxAgeSeconds,
                options.ShowFlightsUnrelatedToJapanEnableBit,preferDeparture:(planeTourCount+1)%10==0)
            : new Dictionary<string,RenderedAircraft>();
    private void StopManualPlaneOrbit()
    {
        if(flightPreviewActive){FinishFlightPreview();return;}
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
        var key=NormalizeTarget(target);
        var candidates=latest.Where(a=>!a.IsGround && a.IsFresh(vm.Settings.MaxAgeSeconds) && MatchesTarget(a,key))
            .Take(2).ToArray();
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
        RestartPinp();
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
        if(flightPreviewActive)
        {
            flightPreviewActive=false;
            wide.EndFlightPreview();
        }
    }

    private void EndMissingFlight()
    {
        if(flightPreviewActive){FinishFlightPreview();return;}
        if(!automaticOrbit){StopManualPlaneOrbit();return;}
        StopPlaneOrbit();
        nextTour=DateTime.Now;
    }

    private void TickPlaneOrbit(double now, double delta)
    {
        if(orbitKey==null || !wide.IsVisible)return;
        if(flightPreviewActive && now-orbitStarted>=largeViewSeconds){FinishFlightPreview();return;}
        if(automaticOrbit && !flightPreviewActive && !tour.EnableBit){StopPlaneOrbit();return;}
        var a=largeOrbitActive ? CurrentLarge(orbitKey) : CurrentFlight(orbitKey);
        if(a==null){EndMissingFlight();return;}
        wide.TrackFlight(a,orbitDistance,orbitPitch,orbitRate,delta,now-orbitStarted,orbitMode,automaticOrbit,now,largeOrbitActive ? approachDuration : 0,largeFollow,orbitSeconds);
    }
}

internal sealed partial class GeoPane
{
    // The map zoom is capped at level 14; the camera may continue toward the aircraft.
    private float? largeOrbitDistance;
    private FlybyAnchor? flybyAnchor;
    private double lastFlightTerrain=-10;
    private Action? restoreFlightView;
    internal void BeginFlightPreview()
    {
        restoreFlightView=CaptureTestView();
    }

    internal void EndFlightPreview()
    {
        var restore=restoreFlightView;
        restoreFlightView=null;
        restore?.Invoke();
    }

    internal SolarFollow? NearSunEvent(RenderedAircraft plane, DateTimeOffset now) =>
        renderer.Style.Atmosphere && !(renderer.Style.Night && renderer.Style.ForceNight)
            ? SolarFollow.NearEvent(now,plane.Lat,plane.Lon,(plane.AltitudeFt??0)*.3048)
            : null;

    private readonly OrbitCameraHeading cameraHeading = new();

    internal void BeginFlightOrbit(double track)
    {
        cameraHeading.Reset(track);
        ground=default;
        yaw=-(float)(track*Math.PI/180);
        Subscribe();
    }
    internal void EndFlightOrbit()
    {
        renderer.LargeOrbitTargetKey=null;
        renderer.TrackingEffects=default;
        flightEffectsSettings=null;
        renderer.LargeOrbitBaseDistance=0;
        largeOrbitDistance=null;
        flybyAnchor=null;
        renderer.FocusHeight=null;
        if(!closed){drawPending=true;Subscribe();}
    }
    internal void UpdateSolarTime(DateTime? time)
    {
        DateTimeOffset? stamp=time.HasValue ? new DateTimeOffset(time.Value) : null;
        if(renderer.SolarTime==stamp)return;
        renderer.SolarTime=stamp;
        drawPending=true;Subscribe();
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
        if(follow?.Sun != null) ApplySolarPose(0,current.Lat,current.Lon);
        lastFlightTerrain=-10;
        SetCenter(LargeStart(planned,distance,follow));
    }

    private void ApplySolarPose(double progress, double lat, double lon)
    {
        var pose=SolarFollow.Pose(renderer.SolarTime??DateTimeOffset.UtcNow,progress,lat,lon,renderer.FocusHeight??0);
        yaw=(float)pose.Yaw;
        tilt=(float)(pose.Pitch*Math.PI/180);
    }

    internal void TrackFlight(RenderedAircraft aircraft,double distance,double pitch,double rate,double delta,double elapsed,string mode,bool automatic,double now,double approachSeconds=0,LargeAircraftFollowPath? follow=null,double orbitSeconds=0)
    {
        UpdateFlightEffects(aircraft);
        var sample=renderer.SampleAircraft(aircraft.Key,now);
        double lat=sample?.Latitude??aircraft.Lat,lon=sample?.Longitude??aircraft.Lon;
        double altitude=sample?.HeightMetres??(aircraft.AltitudeFt??0)*.3048;
        if(aircraft.IsGround)altitude=(aircraft.RunwaySurfaceAltitudeFt??aircraft.AltitudeFt??0)*.3048;
        renderer.FocusHeight=(float)Math.Max(0,altitude*(aircraft.IsGround?renderer.Style.TerrainScale:renderer.Style.AltitudeScale));
        renderer.LookUp=0;
        double pitchRad=Math.Clamp(pitch*Math.PI/180,.015,1.31);
        if(follow?.Sun != null)
        {
            ApplySolarPose(elapsed/follow.Value.ApproachDuration,lat,lon);
            pitchRad=tilt;
            distance=LargeAircraftOrbitPath.Travel(100_000,follow.Value.Distance,elapsed/follow.Value.ApproachDuration);
            largeOrbitDistance=(float)distance;
        }
        else if(mode=="朝日" || mode=="夕日")
        {
            var time=renderer.SolarTime??DateTimeOffset.UtcNow;
            var (elevation,sun)=FlightLighting.Sun(time,lat,lon);
            yaw=(float)-Math.Atan2(sun.X,sun.Y);
            double fov=Math.Atan(Math.Tan(Math.PI/6)/Math.Max(1,renderer.Aspect));
            pitchRad=Math.Clamp(Math.Min(pitchRad,fov*.8-elevation*Math.PI/180),.015,1.31);
        }
        else
        {
            if(approachSeconds>0)
            {
                double track=cameraHeading.Advance(sample?.TrackDegrees??aircraft.TrackDeg??double.NaN,delta);
                var path=follow?.Sample(elapsed,track) ?? LargeAircraftOrbitPath.Sample(elapsed,track,distance,rate,approachSeconds,orbitSeconds);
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
                double track=cameraHeading.Advance(sample?.TrackDegrees??aircraft.TrackDeg??double.NaN,delta);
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
            if (displayed is {} mesh && renderer.Ground is {} points)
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
