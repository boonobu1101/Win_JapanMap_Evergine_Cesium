using System.IO;
using System.Windows.Interop;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Win_AirMap.Models;
using Win_AirMap.Services;
using Win_JapanMap;
using Win_JapanMap.Aircraft;
using Win_JapanMap.Services;
using Win_JapanMap.Settings;

internal static partial class Program
{
    // Offline integration probe. The recording supplies aircraft only. Terrain and cloud
    // coverage are deliberately constant so no external services or saved settings are used.
    private static void TestReplayTour(string recording)
    {
        var source = new DataPlaybackService();
        var file = DataPlaybackService.ResolvePlaybackPath(recording);
        var folder = Directory.CreateTempSubdirectory("TourReplay-");
        try
        {
            var repository = new AircraftRepository(new TrajectoryPatternStore(Path.Combine(folder.FullName,"patterns.csv")))
                { GenerateLocalTrackPoints = false };
            repository.SetReferenceAirports(AirportTourPlanner.Airports.Select(a => new AirportReference(
                a.Code, a.Name, a.Latitude, a.Longitude, a.ElevationMeters, a.IataCode,
                AirportTourPlanner.GetAircraftRunwayPoints(a), LandingAltitudeProfileCatalog.SlopeFor(a.Code))
                { LandingRunways=LandingAltitudeProfileCatalog.RunwaysFor(a.Code) }));
            var settings = new AppSettings { CenterLat=35.5536, CenterLon=139.7856, RadiusNm=120,
                FetchRadiusMultiplier=3, ShowGround=true, MaxAgeSeconds=120 };
            var tour = new AirportTourSettings { MajorAirportOverviewEnableBit=true,
                MajorAirportStandardViewEnableBit=true, MajorAirportZoomEnableBit=true };
            var random = new Random(793);
            var planner = new AirportTourPlanner(random);
            var adapter = new GeoAircraftAdapter();
            using var window = new HwndSource(new HwndSourceParameters("TourReplay",640,360){ WindowStyle=0 });
            using var renderer = new TileRenderer();
            renderer.Initialize(window.Handle,640,360);
            renderer.Aspect = 640f/360;
            renderer.Style = new FlightStyle { Atmosphere=true, Lights=true };
            const int width = TerrainExtent.Width;
            var dem = new float[width*width];
            var map = Enumerable.Repeat((byte)100,width*width*4).ToArray();
            var clouds = new HimawariClouds(118,19,156,50,1,1,[102,85,255,255],DateTimeOffset.UnixEpoch);
            var schedules = source.LoadScheduleFramesAsync(file,default).GetAwaiter().GetResult();
            var schedule = AirportScheduleSnapshot.Empty;
            var airports = new List<string>();
            var largeKeys = new HashSet<string>();
            var cinematic = CinematicExamples().ToArray();
            var kinds = new HashSet<AircraftShotKind>();
            int polls=0, updates=0, snapshots=0, aircraft=0, targets=0, largeShots=0, frames=0, scheduleIndex=0;
            DateTime last=DateTime.MinValue, next=DateTime.MinValue, start=DateTime.MinValue;
            AirportApproachPath? path=null;
            int phase=0;
            var batches = source.StreamPollingBatchesAsync(file).GetAsyncEnumerator();
            try
            {
                while (batches.MoveNextAsync().AsTask().GetAwaiter().GetResult())
                {
                    var batch = batches.Current;
                    var now = batch.PollTime;
                    if ((now-last).TotalSeconds>settings.MaxAgeSeconds)
                    {
                        repository.Clear();
                        next=now;
                        path=null;
                    }
                    last=now;
                    polls++;
                    updates+=batch.Updates.Count;
                    repository.MergeRange(batch.Updates,settings,now);
                    while(scheduleIndex<schedules.Count && schedules[scheduleIndex].RecordedAt<=now)
                        schedule=schedules[scheduleIndex++].Snapshot;
                    var traffic=repository.BuildRenderedSnapshot(settings,now,schedule,out _);
                    if(traffic.Count==0) continue;
                    snapshots++;
                    aircraft+=traffic.Count;
                    if(now<next) continue;
                    renderer.SolarTime=new DateTimeOffset(now);
                    var visible=JapanFlightVisibility.FilterVisibleAircraft(traffic,true);
                    var poses=adapter.ConvertFrame(visible,true,renderer.Style);
                    if(poses.Length==0) continue;
                    renderer.UpdateAircraft(poses);
                    if(path==null)
                    {
                        var shot=planner.Next(visible,true,enableMajorAirportStandardView:true,
                            automaticSelectionIndex:airports.Count,zoomSettings:tour);
                        if(shot==null) continue;
                        airports.Add(shot.Airport.Code);
                        path=AirportApproachPath.For(shot);
                        start=now;
                        phase=0;
                    }
                    var p=path.Value;
                    var pose=p.Sample(Math.Min(60,(now-start).TotalSeconds));
                    renderer.LookUp=pose.LookUp;
                    renderer.Upload(TerrainMesh.Build(pose.View,dem,width,default),map);
                    float yaw=p.Yaw-(phase==3?MathF.PI/6:0);
                    renderer.SetHimawariClouds(clouds,.65f);
                    renderer.Draw(yaw,pose.Tilt,pose.View.Distance,1,true);
                    Check(renderer.VerifiedPixels.Length==640*360,"Missing replay frame");
                    frames++;
                    if(phase==0)
                    {
                        var first=renderer.VerifiedPixels.ToArray();
                        renderer.SetHimawariClouds(null,0);
                        renderer.Draw(yaw,pose.Tilt,pose.View.Distance,1,true);
                        Check(Different(first,renderer.VerifiedPixels.ToArray())>500,"Cloud missing from first aerial frame");
                        renderer.SetHimawariClouds(clouds,.65f);
                    }
                    if(phase==2)
                    {
                        var active=AirportTourVisitCamera.FindOrbitTargets(visible,true,settings.MaxAgeSeconds,true);
                        targets+=active.Count;
                        var large=LargeAircraftSelector.Select(visible,settings.MaxAgeSeconds,null,random);
                        if(large!=null)
                        {
                            var sample=LargeAircraftOrbitPath.Sample(90,large.TrackDeg!.Value,12000,1,60);
                            renderer.LargeOrbitTargetKey=large.Key;
                            renderer.LargeOrbitBaseDistance=12000;
                            renderer.FocusHeight=(float)(large.AltitudeFt!.Value*.3048);
                            renderer.LookUp=0;
                            renderer.Upload(TerrainMesh.Build(new(large.Lon,large.Lat,14),dem,width,default),map);
                            renderer.Draw((float)sample.Yaw,(float)(sample.Pitch*Math.PI/180),(float)sample.Distance,1,true);
                            Check(renderer.AircraftPixels>20,"Missing close-up replay aircraft");
                            // Isolate the selected aircraft so background traffic cannot pass the visibility test.
                            var shot = cinematic[largeShots % cinematic.Length];
                            var subject = poses.Single(a=>a.Key==large.Key);
                            renderer.UpdateAircraft([subject]);
                            var view = shot.Sample((60+shot.TotalSeconds)/2, subject.TrackDegrees);
                            float pitch = LargeAircraftShot.ClearTerrain((float)(view.Pitch*Math.PI/180),
                                (float)view.Distance, renderer.FocusHeight.Value * renderer.Style.AltitudeScale, 0);
                            renderer.Draw((float)view.Yaw,pitch,(float)view.Distance,1,true);
                            Check(renderer.AircraftPixels>5, $"Missing replay subject {large.TypeCode} in {shot.Kind}");
                            kinds.Add(shot.Kind);
                            largeKeys.Add(large.Key);
                            largeShots++;
                            renderer.LargeOrbitTargetKey=null;
                            renderer.LargeOrbitBaseDistance=0;
                            renderer.FocusHeight=null;
                        }
                    }
                    next=start.AddSeconds(phase switch { 0=>30, 1=>60, 2=>75, _=>90 });
                    if(++phase==4) path=null;
                }
            }
            finally { batches.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
            Check(polls>0 && frames>0,$"No replayable airport traffic in {file}");
            Console.WriteLine($"PASS replay {Path.GetFileName(file)} polls={polls} updates={updates} snapshots={snapshots} aircraftRows={aircraft} " +
                $"airportFrames={frames} aerialCloudChecks={airports.Count} uniqueAirports={airports.Distinct().Count()} " +
                $"arrivalDepartureCandidates={targets} largeShots={largeShots} uniqueLarge={largeKeys.Count} cinematicKinds={kinds.Count} airports={string.Join(",",airports)}");
        }
        finally { folder.Delete(recursive:true); }
    }
}
