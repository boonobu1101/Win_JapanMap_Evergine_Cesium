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
            foreach(var file in new[]{@"AirMap\settings.json",@"AirMap\settings_viewpoints.csv",@"AirMap\trajectory_patterns.csv","airport-tour.json","aircraft-display.json","haneda-scenery.json","display-resolution.json"})
            {
                var original=Path.Combine(@"D:\_codex\Win_JapanMap",file);
                var target=Path.Combine(Root,file);
                if(!File.Exists(target) && File.Exists(original)) File.Copy(original,target);
            }
            if(File.Exists(MapFile)) Map=File.ReadAllText(MapFile).Trim();
            else Map=Win_AirMap.Services.AppSettingsStore.Load(SettingsPath).BackgroundImagery switch{
                CesiumMapSettings.EsriWorldImageryProvider=>"Esri",
                CesiumMapSettings.BingImagery=>"Bing",_=>"航空写真"};
            var resolution=ResolutionPath;
            if(File.Exists(resolution)){
                using var json=System.Text.Json.JsonDocument.Parse(File.ReadAllText(resolution));
                if(json.RootElement.TryGetProperty("HighResolution3DMapEnableBit",out var high))FineMap=high.GetBoolean();
                if(json.RootElement.TryGetProperty("ExtraHeightPixels",out var extra))Extra=extra.GetInt32();
                if(json.RootElement.TryGetProperty("Height",out var h))RenderHeight=Math.Clamp(h.GetUInt32(),720u,2160u);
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

    internal void Connect()
    {
        Title="Win JapanMap   |   Evergine Cesium";
        vm=new MainViewModel(Dispatcher,DesktopApp.SettingsPath,false);
        wide.InitBookmarks(vm.Settings.WideViewpoints);
        detail!.InitBookmarks(vm.Settings.WideViewpoints);
        airport!.InitBookmarks(vm.Settings.AirportViewpoints);
        foreach(var pane in new[]{wide,detail,airport}){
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
        var legacy=Path.Combine(@"D:\_codex\Win_JapanMap","aircraft-display.json");
        if(!File.Exists(Path.Combine(DesktopApp.Root,"layout-v2")) && File.Exists(legacy))
        {
            options.AirportViewEnableBit=AircraftDisplayOptions.Load(legacy,vm.Settings).AirportViewEnableBit;
            options.Save(displayPath);
            File.WriteAllText(Path.Combine(DesktopApp.Root,"layout-v2"),"1");
        }
        options.ApplySharedDataRequirements(vm.Settings);
        options.PropertyChanged+=(_,_)=>{options.ApplySharedDataRequirements(vm.Settings);Receive(latestInput);};
        vm.RenderedAircraftUpdated+=(_,frame)=>Receive(frame);
        vm.DataPlaybackFileBrowseRequested+=(_,_)=>Browse();
        vm.DataPlaybackFolderBrowseRequested+=(_,_)=>Folder(vm.SetDataPlaybackFile);
        vm.DataRecordingFolderBrowseRequested+=(_,_)=>Folder(vm.SetDataRecordingFolder);

        SetupMain();
        timer.Tick+=(_,_)=>{
            TickMain();
            info.Text=$"  {vm.StatusText}   {latest.Count}機   {vm.DataPlaybackStatus}";
            if(++ticks is 5 or 15 or 30 or 60) DesktopApp.Log($"live={vm.IsRunning} playback={vm.IsDataPlaying} aircraft={latest.Count} {wide.Summary} {detail!.Summary} {airport!.Summary}");
        };
        ContentRendered+=async (_,_)=>{RefreshScene();timer.Start();await StartLive();};
        Closing+=async (_,e)=>{
            if(allowClose)return;
            e.Cancel=true;
            if(stopping)return;
            stopping=true;
            timer.Stop();
            settingsWindow?.Close();
            try {await Stop();Save();}
            catch(Exception ex){DesktopApp.Log(ex.ToString());}
            finally {allowClose=true;_ = Dispatcher.BeginInvoke(Close);}
        };
    }

    private IReadOnlyList<RenderedAircraft> latestInput=[];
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
                var result=await Task.Run(()=>JapanFlightVisibility.FilterVisibleAircraft(input,foreign));
                if(rev!=generation || stopping)continue;
                latest=result;
                RefreshScene();
            }
        }catch(Exception ex){DesktopApp.Log(ex.ToString());}
        finally{filtering=false;}
    }
    private void RefreshScene()=>QueueAircraft(latest,options,vm.Settings);
    private async Task StartLive()
    {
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
        await vm.StopAsync();
        await relay.StopAsync();
        latest=latestInput=[];
        incoming=null;
        if(!stopping)RefreshScene();
    }
    private void Save(){StorePlayback();vm.SaveSettings();options.Save(displayPath);tour.Save(tourPath);}
    private AirportTourShot? PlanNext()
    {
        if(tour.FixedAirportEnableBit && !string.IsNullOrWhiteSpace(tour.AirportCodes)){
            var target=AirportTourPlanner.NextSpecifiedAirport(tour.AirportCodes,lastAirport);
            if(target==null){upcoming.Text="空港コードを確認してください";return null;}
            return planner.PlanSpecifiedShot(target,tour,latest.Count,cycle,true);
        }
        return planner.Next(latest,tour.PrioritizeTraffic,tour.MinimumPitchDeg,tour.MaximumPitchDeg,
            tour.MinimumCameraDistanceMeters,tour.MaximumCameraDistanceMeters,
            options.Wide.ShowGroundEnableBit,tour.MajorAirportOverviewHeightMeters,tour.MajorAirportOverviewDistanceMeters,
            vm.Settings.MaxAgeSeconds,recordVisit:false,enableMajorAirportOverview:tour.MajorAirportOverviewEnableBit,
            enableMajorAirportStandardView:tour.MajorAirportStandardViewEnableBit,
            enableMajorAirportPriority:tour.MajorAirportPriorityEnableBit,
            priorityRegionalAirportInterval:tour.MajorAirportPriorityRegionalInterval,
            automaticSelectionIndex:cycle,zoomSettings:tour);
    }
    private void NextAirport()
    {
        var shot=planned??PlanNext();
        planned=null;
        if(shot==null){nextTour=DateTime.Now.AddSeconds(3);return;}
        planner.CommitPlanned(shot);
        cycle++;
        ShowShot(shot);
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
        bool sceneryChanged=false;
        scenery.PropertyChanged+=(_,_)=>sceneryChanged=true;
        w.Configure(options,tour,scenery);
        settingsWindow=w;
        w.Closed+=(_,_)=>{
            refresh.Stop();
            vm.Settings.PropertyChanged-=Changed;
            settingsWindow=null;
            planned=null;
            nextTour=DateTime.Now.AddSeconds(tour.StaySeconds);
            if(tour.EnableBit){
                playingViews=false;
                wide.Orbit=tour.AirportOrbitEnableBit;
                if(mode.SelectedIndex is not (3 or 4 or 5))mode.SelectedIndex=1;
            }else if(mode.SelectedIndex==1)mode.SelectedIndex=0;
            Save();
            if(sceneryChanged || scenery.HighResolution3DMapEnableBit!=DesktopApp.FineMap){
                if(sceneryChanged)scenery.Save(sceneryPath);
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
