using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using Win_AirMap.Models;
using Win_AirMap.ViewModels;
using Win_JapanMap.Aircraft;
using Win_JapanMap.Services;
using Win_JapanMap.Settings;

namespace Win_JapanMap;

internal static class DesktopApp
{
    internal const string Root = @"D:\_codex\Win_JapanMap_Evergine_Cesium";
    internal static string SettingsPath => Path.Combine(Root,"AirMap","settings.json");
    internal static string MapFile => Path.Combine(Root,"map.txt");
    internal static uint RenderHeight=1440;
    internal static int Extra=26;
    internal static bool FineMap=true;
    internal static HanedaScenerySettings Scenery=new();
    internal static RenderingSettings Rendering=new();
    internal static string RenderingPath => Path.Combine(Root,"rendering.json");
    internal static string ResolutionPath=>Path.Combine(Root,"display-resolution.json");
    internal static uint RenderWidth=>RenderHeight*16/9;
    internal static string Map = "航空写真";
    internal static void Log(string message) {
        try { File.AppendAllText(Path.Combine(Root,"startup.log"),$"{DateTime.Now:O} {Environment.ProcessId} {message}\n"); }
        catch(IOException) {}
    }

    [STAThread]
    public static void Main()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            foreach(var file in new[]{@"AirMap\settings.json",@"AirMap\settings_viewpoints.csv",@"AirMap\trajectory_patterns.csv","airport-tour.json","aircraft-display.json","haneda-scenery.json","plateau-lod.json","display-resolution.json"})
            {
                var original=Path.Combine(@"D:\_codex\Win_JapanMap",file);
                var target=Path.Combine(Root,file);
                if(!File.Exists(target) && File.Exists(original)) File.Copy(original,target);
            }
            // Always start with GSI imagery.
            Map="航空写真";
            Rendering=RenderingSettings.Load(RenderingPath);
            Scenery=HanedaScenerySettings.Load(Path.Combine(Root,"haneda-scenery.json"));
            var resolution=ResolutionPath;
            if(File.Exists(resolution)){
                using var json=System.Text.Json.JsonDocument.Parse(File.ReadAllText(resolution));
                if(json.RootElement.TryGetProperty("HighResolution3DMapEnableBit",out var high))FineMap=high.GetBoolean();
                if(json.RootElement.TryGetProperty("ExtraHeightPixels",out var extra))Extra=extra.GetInt32();
                if(json.RootElement.TryGetProperty("Height",out var h))RenderHeight=h.GetUInt32() is 1080u or 1440u or 2160u?h.GetUInt32():1440u;
            }
            var app=new Application();
            var window=new GeoPreview(false,Map is "航空写真" or "Bing",Map=="Esri",true,true);
            window.Connect();
            app.Run(window);
        }
        catch(Exception ex) { Log(ex.ToString()); MessageBox.Show(ex.Message,"Evergine 起動エラー"); }
    }
}

internal sealed partial class GeoPreview
{
    private readonly string displayPath=Path.Combine(DesktopApp.Root,"aircraft-display.json");
    private readonly string tourPath=Path.Combine(DesktopApp.Root,"airport-tour.json");
    private readonly Fr24RelayHost relay=new();
    private readonly AirportTourPlanner planner=new();
    private readonly JapanFlightVisibility.FrameFilter visibility=new();
    private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
    private readonly TextBlock info=new(){VerticalAlignment=VerticalAlignment.Center};
    private MainViewModel vm=null!;
    private AircraftDisplayOptions options=null!;
    private AirportTourSettings tour=null!;
    private IReadOnlyList<RenderedAircraft> latest=[];
    private IReadOnlyList<RenderedAircraft>? incoming;
    private bool filtering,stopping,starting,allowClose;
    private int generation,cycle;
    private TourAirport? lastAirport;
    private DateTime nextTour;
    private Window? settingsWindow;
    private int ticks;
    private DateTime lastFlightAwareAirportSelection;
    private string flightAwareAirportSelectionKey = "";

    private void UpdateFlightAwareAirportSelection(IReadOnlyList<RenderedAircraft> aircraft, bool force = false)
    {
        var now = DateTime.UtcNow;
        if (!force && now - lastFlightAwareAirportSelection < TimeSpan.FromSeconds(60)) return;
        lastFlightAwareAirportSelection = now;
        var selected = NationwideAirportTrafficSelector.SelectAirportCodes(aircraft, AirportTourPlanner.Airports);
        var codes = new[] { "RJTT", lastAirport?.Code }
            .OfType<string>().Concat(selected).Distinct(StringComparer.OrdinalIgnoreCase).Take(48).ToArray();
        var key = string.Join(',', codes.Order(StringComparer.OrdinalIgnoreCase));
        if (string.Equals(key, flightAwareAirportSelectionKey, StringComparison.Ordinal)) return;
        flightAwareAirportSelectionKey = key;
        vm.SetFlightAwareAirportCodes(codes);
        DesktopApp.Log($"FlightAware airports={codes.Length}: {string.Join(',', codes)}");
    }

    internal void Connect()
    {
        Title="Win JapanMap   |   Evergine Cesium";
        vm=new MainViewModel(Dispatcher,DesktopApp.SettingsPath,false);
        DesktopApp.Rendering=RenderingSettings.Load(DesktopApp.RenderingPath, vm.Settings);
        wide.InitBookmarks(vm.Settings.WideViewpoints);
        detail!.InitBookmarks(vm.Settings.WideViewpoints);
        airport!.InitBookmarks(vm.Settings.AirportViewpoints);
        foreach(var pane in new[]{wide,detail,airport}){
            pane.PlaceSettings=vm.Settings;
            pane.OrbitSeconds=()=>vm.Settings.ViewpointOrbitSeconds;
            pane.ChangeScale=delta=>{
                vm.Settings.TerrainExaggeration+=delta;
                RefreshScene();
            };
        }
        vm.SetReferenceAirports(AirportTourPlanner.Airports.Select(a=>new AirportReference(a.Code,a.Name,a.Latitude,a.Longitude,
            a.ElevationMeters,a.IataCode,AirportTourPlanner.GetAircraftRunwayPoints(a),LandingAltitudeProfileCatalog.SlopeFor(a.Code))
            {LandingRunways=LandingAltitudeProfileCatalog.RunwaysFor(a.Code)}));
        options=AircraftDisplayOptions.Load(displayPath,vm.Settings);
        tour=AirportTourSettings.Load(tourPath);
        InitializeFixedTour();
        var legacy=Path.Combine(@"D:\_codex\Win_JapanMap","aircraft-display.json");
        if(!File.Exists(Path.Combine(DesktopApp.Root,"layout-v2")) && File.Exists(legacy))
        {
            options.AirportViewEnableBit=AircraftDisplayOptions.Load(legacy,vm.Settings).AirportViewEnableBit;
            options.Save(displayPath);
            File.WriteAllText(Path.Combine(DesktopApp.Root,"layout-v2"),"1");
        }
        options.ApplySharedDataRequirements(vm.Settings);
        options.PropertyChanged+=(_,_)=>{options.ApplySharedDataRequirements(vm.Settings);Receive(latestInput);};
        vm.RenderedAircraftUpdated+=(_,frame)=>{
            if (stopping) return;
            if (frame.Count == 0 && !vm.IsRunning && !vm.IsDataPlaying)
            {
                // Invalidate both the pending filter and any conversion of the final frame.
                generation++;
                ResetSpecial();
                pinpHistory.Dispose();
                latest=latestInput=[];
                incoming=null;
                if(planned?.Large!=null) planned=null;
                if(orbitKey!=null) EndMissingFlight();
                pending=null;
                wide.ClearAircraft();
                detail?.ClearAircraft();
                airport?.ClearAircraft();
                TickLabels();
                return;
            }
            UpdateFlightAwareAirportSelection(frame);
            Receive(frame);
        };
        vm.DataPlaybackFileBrowseRequested+=(_,_)=>Browse();
        vm.DataPlaybackFolderBrowseRequested+=(_,_)=>Folder(vm.SetDataPlaybackFile);
        vm.DataRecordingFolderBrowseRequested+=(_,_)=>Folder(vm.SetDataRecordingFolder);

        SetupMain();
        tour.PropertyChanged += SpecialSettingChanged;
        timer.Tick+=(_,_)=>{
            TickMain();
            info.Text=$"  {vm.StatusText}   {latest.Count}機   {vm.DataPlaybackStatus}";
            if(++ticks is 5 or 15 or 30 or 60) DesktopApp.Log($"live={vm.IsRunning} playback={vm.IsDataPlaying} aircraft={latest.Count} {wide.Summary} {detail!.Summary} {airport!.Summary}");
        };
        ContentRendered+=async (_,_)=>{RefreshScene();timer.Start();await StartConfiguredDataSource();};
        Closing+=async (_,e)=>{
            if(allowClose)return;
            e.Cancel=true;
            if(stopping)return;
            stopping=true;
            timer.Stop();
            CancelFixedTour();
            tourTransition?.Cancel();wide.CancelPreload();
            settingsWindow?.Close();
            try {await Stop();Save();}
            catch(Exception ex){DesktopApp.Log(ex.ToString());}
            finally {allowClose=true;_ = Dispatcher.BeginInvoke(Close);}
        };
    }

    private IReadOnlyList<RenderedAircraft> latestInput=[];

    private async Task StartConfiguredDataSource()
    {
        if(vm.Settings.ReplayInsteadOfFr24EnableBit)
        {
            var configuredPath=string.IsNullOrWhiteSpace(vm.Settings.DataPlaybackFile)
                ?vm.Settings.DataRecordingFolder:vm.Settings.DataPlaybackFile;
            DesktopApp.Log($"ReplayInsteadOfFr24 enabled; playback source={configuredPath}");
            vm.PlayDataCommand.Execute(null);
            return;
        }

        await StartLive();
    }
    private async void Receive(IReadOnlyList<RenderedAircraft> frame)
    {
        if(stopping)return;
        incoming=latestInput=frame;
        if(filtering)return;
        filtering=true;
        try{
            while(incoming is {} input && !stopping){
                incoming=null;
                int rev=generation;
                var foreign=options.ShowFlightsUnrelatedToJapanEnableBit;
                var session = SpecialForFrame();
                var time = session?.Time ?? default;
                double age = vm.Settings.MaxAgeSeconds;
                var (result,hits) = await Task.Run(() =>
                {
                    var visible = visibility.Filter(input,foreign,rev);
                    return (visible,session?.Scan(visible,time,age));
                });
                if(rev!=generation || stopping)continue;
                if (session != null && session == special && hits != null) session.Publish(hits);
                latest=result;
                RefreshScene();
            }
        }catch(Exception ex){DesktopApp.Log(ex.ToString());}
        finally{filtering=false;}
    }
    private void RefreshScene()=>QueueAircraft(latest,options,vm.Settings);
    private async Task StartLive()
    {
        if(vm.Settings.ReplayInsteadOfFr24EnableBit)
        {
            vm.PlayDataCommand.Execute(null);
            return;
        }
        if(stopping||starting||vm.IsRunning)return;
        if(vm.IsDataPlaying)await Stop();
        int rev=++generation;
        starting=true;
        try{await relay.StartAsync(vm.Settings);if(!stopping && rev==generation)vm.Start();}
        catch(Exception ex){DesktopApp.Log(ex.ToString());info.Text=ex.Message;}
        finally{starting=false;}
    }
    private async Task Stop()
    {
        generation++;
        ResetSpecial();
        pinpHistory.Dispose();
        await vm.StopAsync();
        await relay.StopAsync();
        latest=latestInput=[];
        incoming=null;
        if(!stopping)RefreshScene();
    }
    private void Save(){StorePlayback();vm.SaveSettings();options.Save(displayPath);tour.Save(tourPath);fixedTour.Save(FixedTourPath);}
    private readonly TourHistory tourHistory = new();
    private TourStop? PlanNext()
    {
        // The manual Next Airport button still works outside the automatic tour.
        if (!tour.EnableBit) return PlanAirport() is {} manual ? new(manual) : null;
        bool canFilm = tour.AircraftGroup.EnableBit && options.Wide.ShowModelsEnableBit;
        var priority = canFilm && tour.SpecialFlightSelectionEnableBit
            ? special?.Select(latest,vm.Settings.MaxAgeSeconds,tour.AircraftLandLimitKm) : null;
        var now = vm.IsDataPlaying && vm.DataPlaybackTime is {} playback
            ? new DateTimeOffset(playback) : DateTimeOffset.UtcNow;
        var specialCamera = priority == null ? null : TourSelection.Draw(tour,Random.Shared,false,false,priority,
            wide.NearSunEvent(priority,now),tourHistory);
        bool excludeSpecial = specialCamera != null;
        var traffic = TourTraffic(excludeSpecial);
        var shot = tour.AirportGroup.EnableBit ? PlanAirport() : null;
        if (shot != null && !tour.FixedAirportEnableBit && !tour.AirportOrbitEnableBit)
        {
            var (landing,departure) = AirportTraffic(shot.Airport,traffic);
            bool models = options.Wide.ShowModelsEnableBit;
            if (!AirportFilmSelection.HasStay(tour,Conditions(shot.Airport),
                models && (landing ?? departure) != null,models && departure != null)) shot = null;
        }

        var large = canFilm
            ? LargeAircraftSelector.Select(traffic,vm.Settings.MaxAgeSeconds,previousLargeKey,Random.Shared,tour.AircraftLandLimitKm) : null;
        var targets = GetOrbitTargets(traffic);
        bool local = targets.Count > 0 && (string.IsNullOrWhiteSpace(tour.AirportCodes) ||
            AirportTourPlanner.NextSpecifiedAirport(tour.AirportCodes,lastAirport,targets) != null);
        var choice = TourSelection.Draw(tour,Random.Shared,shot != null,local,large,
            large == null ? null : wide.NearSunEvent(large,now),tourHistory);
        if (specialCamera is {} camera && priority != null &&
            TourSelection.ChooseSpecial(tour,Random.Shared,tourHistory,shot != null,choice,specialCamera))
            return new(null,new(camera.Mode,priority),new(tour,camera.Follow,Random.Shared))
                { SpecialEvent = SpecialInfo(priority)!.EventId };
        if (choice is not {} selected)
        {
            upcoming.Text="巡回できるカメラ・対象機がありません";
            return null;
        }
        if (selected.Mode == AirportTourCameraMode.LargeAircraftOrbit)
            return new(null,new(selected.Mode,large),new(tour,selected.Follow,Random.Shared));
        if (selected.Mode == AirportTourCameraMode.AircraftOrbit)
        {
            var visit = PlanAirport(targets);
            if (visit == null || !targets.TryGetValue(visit.Airport.Code,out var target)) return null;
            // A local flight is an aircraft cut. Never replace it with an airport film.
            return new(visit,new(selected.Mode,target) { ExcludeSpecial=excludeSpecial }) { Entry=ChooseEntry(visit,AirportFilmMode.Direct) };
        }
        return new(shot,new(selected.Mode) { ExcludeSpecial=excludeSpecial }) { Entry=AirportEntry.RegionalDirect(shot!,tour,Random.Shared) };
    }

    private async void PrepareNextStop(TourStop stop)
    {
        if(stop.Entry is {} direct) wide.PreloadAirport(direct);
        else if(stop.Large is {} plane) wide.PreloadLargeOrbit(plane,stop.View!);
        else if(stop.Shot is {} shot)
        {
            // Check the destination raster before choosing a weather-sensitive entry.
            if (tour.AirportApproachEnableBit && tour.AirportCinematicApproachEnableBit)
                await Task.WhenAny(wide.PrepareAirportSky(shot), Task.Delay(500));
            if (!ReferenceEquals(planned, stop) || stopping || !tour.PreloadEnableBit) return;
            wide.PreloadAirport(stop.Entry ??= ChooseEntry(shot));
        }
    }

    private AirportTourShot? PlanAirport(IReadOnlyDictionary<string,RenderedAircraft>? required=null)
    {
        bool airportCamera=required==null;
        if(!string.IsNullOrWhiteSpace(tour.AirportCodes)){
            var target=AirportTourPlanner.NextSpecifiedAirport(tour.AirportCodes,lastAirport,required);
            if(target==null){upcoming.Text="空港コードを確認してください";return null;}
            return planner.PlanSpecifiedShot(target,tour,AirportTourPlanner.NearbyAircraftCount(target,latest,options.Wide.ShowGroundEnableBit,vm.Settings.MaxAgeSeconds),cycle,airportCamera);
        }
        return planner.Next(latest,tour.PrioritizeTraffic,tour.MinimumPitchDeg,tour.MaximumPitchDeg,
            tour.MinimumCameraDistanceMeters,tour.MaximumCameraDistanceMeters,
            options.Wide.ShowGroundEnableBit,tour.MajorAirportOverviewHeightMeters,tour.MajorAirportOverviewDistanceMeters,
            vm.Settings.MaxAgeSeconds,recordVisit:false,enableMajorAirportOverview:tour.MajorAirportOverviewEnableBit,
            enableMajorAirportStandardView:tour.MajorAirportStandardViewEnableBit,
            enableMajorAirportPriority:tour.MajorAirportPriorityEnableBit,
            priorityRegionalAirportInterval:tour.MajorAirportPriorityRegionalInterval,
            automaticSelectionIndex:cycle,requiredOrbitTargets:required,zoomSettings:airportCamera?tour:null);
    }
    // A pending load blocks duplicate visits, but the camera can keep following
    // the current view until the fade actually starts.
    private CancellationTokenSource? tourTransition;
    private bool tourCameraLocked;
    private async void NextAirport()
    {
        if(flightPreviewActive)FinishFlightPreview();
        LeaveFixedTour();
        if(tourTransition!=null)return;
        var stop=planned??PlanNext();
        planned=null;
        if(stop?.Large is {} candidate && LargeCandidate(candidate,stop.SpecialEvent) == null ||
            stop?.Camera?.Mode==AirportTourCameraMode.AircraftOrbit &&
            !GetOrbitTargets(TourTraffic(stop.Camera.ExcludeSpecial)).ContainsKey(stop.Shot!.Airport.Code)) stop=PlanNext();
        if(stop==null){nextTour=DateTime.Now.AddSeconds(3);return;}
        using var transition=new CancellationTokenSource();
        tourTransition=transition;
        try
        {
            if(stop.Large is {} large)
            {
                await ShowLargeOrbit(large,stop.View!,transition.Token,stop.SpecialEvent);
                return;
            }
            var shot=stop.Shot!;
            // On an immediate cut with no speculative preload, query weather only
            // after this airport has been selected. An unavailable feed never stalls the tour.
            if (stop.Entry == null && tour.AirportApproachEnableBit && tour.AirportCinematicApproachEnableBit)
            {
                await Task.WhenAny(wide.PrepareAirportSky(shot), Task.Delay(500,transition.Token));
                transition.Token.ThrowIfCancellationRequested();
            }
            stop.Entry ??= ChooseEntry(shot);
            if(tour.PreloadEnableBit){
                wide.PreloadAirport(stop.Entry);
                if(!await wide.WaitPreload(transition.Token)){
                    planned=stop;
                    nextTour=DateTime.Now.AddSeconds(1);
                    DesktopApp.Log($"Tour deferred {shot.Airport.Code}: terrain or detail still loading");
                    return;
                }
            }
            transition.Token.ThrowIfCancellationRequested();
            tourCameraLocked=tour.FadeOutBeforeCameraChangeEnableBit;
            if(tourCameraLocked)await wide.FadeTo(1,tour.FadeSeconds,transition.Token);
            planner.CommitPlanned(shot);
            cycle++;
            var intermission=tour.IntermissionViewpoints.Where(s=>!string.IsNullOrEmpty(s)).ToArray();
            int slot=cycle%20==0 && intermission.Length>0?wide.IndexOfSlot(ViewpointGrid.ParseLabel(intermission[(cycle/20-1)%intermission.Length])):-1;
            if(slot>=0)
            {
                ShowBookmark(slot);
                nextTour=DateTime.Now.AddSeconds(tour.StaySeconds);
            }
            else ShowAirportStop(stop);
            if(tourCameraLocked)
            {
                await wide.WaitDestination(transition.Token);
                await wide.FadeTo(0,tour.FadeSeconds,transition.Token);
                if (airportStay == null)
                    nextTour=DateTime.Now.AddSeconds(AirportTourPlanner.StayDurationSeconds(tour.StaySeconds,shot));
            }
        }
        catch(OperationCanceledException){}
        finally
        {
            if(tourCameraLocked)wide.SetFade(0);
            tourCameraLocked=false;
            tourTransition=null;
        }
    }
    private void Browse()
    {
        var dlg=new OpenFileDialog{Filter="航空機記録|*.zip;*.jsonl;*.json|すべて|*.*"};
        if(dlg.ShowDialog(settingsWindow??this)==true)vm.SetDataPlaybackFile(dlg.FileName);
    }
    private void Folder(Action<string> apply)
    {
        var dlg=new OpenFolderDialog();
        if(dlg.ShowDialog(settingsWindow??this)==true)apply(dlg.FolderName);
    }
    private void Settings()
    {
        if(settingsWindow!=null){settingsWindow.Activate();return;}
        var w=new Win_AirMap.SettingsWindow(vm){Owner=this,Title="航空機と地図の設定"};
        var originalKey=vm.Settings.EsriApiKey;
        var refresh=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(120)};
        refresh.Tick+=(_,_)=>{refresh.Stop();RefreshScene();};
        void Changed(object? sender,System.ComponentModel.PropertyChangedEventArgs e){
            refresh.Stop();refresh.Start();
        }
        vm.Settings.PropertyChanged+=Changed;
        var sceneryPath=Path.Combine(DesktopApp.Root,"haneda-scenery.json");
        var scenery=HanedaScenerySettings.Load(sceneryPath);
        scenery.HighResolution3DMapEnableBit=DesktopApp.FineMap;
        bool sceneryChanged=false, qualityChanged=false;
        void SceneryChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs change)
        {
            if(change.PropertyName is nameof(scenery.MapQualityEnableBit) or nameof(scenery.SsaaPercent))
                qualityChanged=true;
            else sceneryChanged=true;
        }
        scenery.PropertyChanged+=SceneryChanged;
        var lodPath=Path.Combine(DesktopApp.Root,"plateau-lod.json");
        var lod=PlateauLodSettings.Load(lodPath);
        lod.PropertyChanged+=(_,_)=>sceneryChanged=true;
        var rendering = RenderingSettings.Load(DesktopApp.RenderingPath, vm.Settings);
        bool renderingChanged = false;
        void MarkRenderingChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs change)
        {
            renderingChanged = true;
            if (stopping) return;
            if (change.PropertyName?.StartsWith("Haze",StringComparison.Ordinal)==true ||
                change.PropertyName is nameof(rendering.StarrySkyEnableBit) or nameof(rendering.StarCount))
            {
                var current=DesktopApp.Rendering;
                current.HazeTerrainEndKm=rendering.HazeTerrainEndKm;
                current.HazeTerrainStartKm=rendering.HazeTerrainStartKm;
                current.HazeHorizontalEndKm=rendering.HazeHorizontalEndKm;
                current.HazeHorizontalStartKm=rendering.HazeHorizontalStartKm;
                current.HazeVerticalEndKm=rendering.HazeVerticalEndKm;
                current.HazeVerticalStartKm=rendering.HazeVerticalStartKm;
                current.StarrySkyEnableBit=rendering.StarrySkyEnableBit;
                current.StarCount=rendering.StarCount;
                wide.RefreshRendering();
                detail?.RefreshRendering();
                airport?.RefreshRendering();
                return;
            }
            if (change.PropertyName?.StartsWith("Himawari",StringComparison.Ordinal)!=true) return;
            var live=DesktopApp.Rendering;
            live.HimawariCloudsEnableBit=rendering.HimawariCloudsEnableBit;
            live.HimawariOpacityPercent=rendering.HimawariOpacityPercent;
            live.HimawariPrecipitationEnableBit=rendering.HimawariPrecipitationEnableBit;
            live.HimawariRealisticRainEnableBit=rendering.HimawariRealisticRainEnableBit;
            live.HimawariAnimationEnableBit=rendering.HimawariAnimationEnableBit;
            live.HimawariWeatherStrengthPercent=rendering.HimawariWeatherStrengthPercent;
            UpdateCloudLayers();
        }
        rendering.PropertyChanged += MarkRenderingChanged;
        w.Configure(options,tour,scenery,lod,rendering,StartManualPlaneOrbit,StopManualPlaneOrbit,
            fixedTour,wide.CameraNames);
        settingsWindow=w;
        UpdateOrbitMode();
        UpdatePinp();
        w.OrbitFlightChoices=()=>AircraftPreviewChoice.From(latest,vm.Settings.MaxAgeSeconds);
        w.AircraftPreviewRequested+=StartFlightPreview;
        w.AirportFilmTestRequested+=StartAirportTest;
        w.WeatherRefresh+=()=>UpdateCloudLayers(force:true);
        UpdateCloudLayers();
        w.Closed+=(_,_)=>{
            refresh.Stop();
            vm.Settings.PropertyChanged-=Changed;
            scenery.PropertyChanged-=SceneryChanged;
            rendering.PropertyChanged -= MarkRenderingChanged;
            bool needBounds = rendering.BuildingCullingEnableBit && !DesktopApp.Rendering.BuildingCullingEnableBit;
            if (renderingChanged)
            {
                rendering.Save(DesktopApp.RenderingPath);
                DesktopApp.Rendering = rendering;
                if (!stopping) UpdateCloudLayers();
            }
            settingsWindow=null;
            planned=null;
            if(!largeOrbitActive && airportStay==null)nextTour=DateTime.Now.AddSeconds(tour.StaySeconds);
            if(!flightPreviewActive)
            {
                if(fixedTour.EnableBit){
                    if(!stopping)StartFixedTour();
                }else if(tour.EnableBit){
                    playingViews=false;
                    wide.Orbit &= tour.AirportGroup.EnableBit && tour.AirportOrbitEnableBit;
                    if(mode.SelectedIndex is not (3 or 4 or 5))mode.SelectedIndex=1;
                }else if(mode.SelectedIndex==1 || fixedRun!=null)mode.SelectedIndex=0;
            }
            Save();
            // Quality changes are applied to resident textures by RefreshScene.
            // They do not invalidate a prepared airport or require another tile download.
            if(sceneryChanged || qualityChanged){
                scenery.Save(sceneryPath);
                DesktopApp.Scenery=scenery;
                if(sceneryChanged)lod.Save(lodPath);
            }
            if(needBounds || sceneryChanged || scenery.HighResolution3DMapEnableBit!=DesktopApp.FineMap){
                if(scenery.HighResolution3DMapEnableBit!=DesktopApp.FineMap){
                    DesktopApp.FineMap=scenery.HighResolution3DMapEnableBit;
                    var cfg=System.Text.Json.Nodes.JsonNode.Parse(File.Exists(DesktopApp.ResolutionPath)
                        ? File.ReadAllText(DesktopApp.ResolutionPath):"{}")!;
                    cfg["HighResolution3DMapEnableBit"]=DesktopApp.FineMap;
                    File.WriteAllText(DesktopApp.ResolutionPath,cfg.ToJsonString());
                }
                if(!stopping)foreach(var pane in new[]{wide,detail!,airport!})pane.ReloadTerrain();
            }
            if(DesktopApp.Map=="Esri" && originalKey!=vm.Settings.EsriApiKey)
                foreach(var pane in new[]{wide,detail!,airport!})
                    pane.ChangeMap(DesktopApp.Map,vm.Settings.EsriApiKey??"");
            RefreshScene();
        };
        w.Show();
    }
}
internal sealed partial class GeoPane
{
    internal string Summary=>$"{role} tiles={uploads} models={renderer.AircraftInstances} labels={renderer.Labels} trails={renderer.Segments}";
    internal void ResumeTour(AirportTourShot shot){follow.IsChecked=true;FollowTour(shot);}
}
