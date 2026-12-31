#if GEO_PREVIEW
using CommonGeoRenderer;
using System.IO;
using System.Text.Json;
using System.Windows.Controls;
using Win_AirMap.Models;
using Win_JapanMap.Aircraft;

namespace Win_JapanMap;

internal sealed partial class GeoPane
{
    private readonly TextBlock aircraftStatus = new();
    private readonly GeoAircraftAdapter aircraftAdapter = new();
    private static readonly System.Diagnostics.Stopwatch aircraftClock = System.Diagnostics.Stopwatch.StartNew();
    private (IReadOnlyList<RenderedAircraft> Frame, bool ByType, FlightStyle Style)? nextAircraft;
    private const double SnapshotInterval = 1d / 12;
    private double lastStart = -1, lastPrepared = -1;
    private bool converting, subscribed, drawPending;
    private bool checkLive = Environment.GetCommandLineArgs().Contains("--geo-live-check");
    private int receivedFrames, visibleFrames, intermediateFrames;
    private int sourceCount, modelCount;
    private int lastFlash = -1;
    private double lastSolarDraw = -30;
    private double lastStatus = -1;

    internal void QueueAircraft(IReadOnlyList<RenderedAircraft> frame, bool byType, FlightStyle style)
    {
        if (closed) return;
        nextAircraft = (frame, byType, style);
        Subscribe();
    }

    private void Subscribe()
    {
        if (subscribed) return;
        System.Windows.Media.CompositionTarget.Rendering += RenderAircraftFrame;
        subscribed = true;
    }

    private void StopAircraftFrames()
    {
        if (subscribed) System.Windows.Media.CompositionTarget.Rendering -= RenderAircraftFrame;
        subscribed = false;
        nextAircraft = null;
    }

    private async Task PrepareAircraftAsync(IReadOnlyList<RenderedAircraft> frame, bool byType, FlightStyle style)
    {
        converting = true;
        try
        {
            var poses = await Task.Run(() => aircraftAdapter.ConvertFrame(frame, byType, style));
            if (closed) return;
            Accept(poses,frame.Count,style,aircraftClock.Elapsed.TotalSeconds);
        }
        catch (Exception ex) { aircraftStatus.Text = "航空機変換失敗 " + ex.Message; }
        finally { converting = false; }
    }

    private static FlightStyle CurrentRendering(FlightStyle style)
    {
        var live=DesktopApp.Rendering;
        return style.Haze==live.Haze && style.TerrainHaze==live.TerrainHaze &&
            style.StarrySky==live.StarrySkyEnableBit && style.StarCount==live.StarCount ? style :
            style with { Haze=live.Haze, TerrainHaze=live.TerrainHaze,
                StarrySky=live.StarrySkyEnableBit, StarCount=live.StarCount };
    }

    internal void RefreshRendering()
    {
        if (closed) return;
        Subscribe();
        renderer.Style = CurrentRendering(renderer.Style);
        drawPending = true;
    }

    internal static double Now => aircraftClock.Elapsed.TotalSeconds;
    internal void Accept(AircraftPose[] poses, int count, FlightStyle style, double now)
    {
        if (closed) return;
        Subscribe();
        if(renderer.Style.TerrainScale!=style.TerrainScale)scale=style.TerrainScale;
        // A conversion queued before a slider movement can finish after the preview.
        renderer.Style = CurrentRendering(style);
        double gap = now - lastPrepared;
        double duration = lastPrepared < 0 || gap > 1 ? 0 : Math.Clamp(gap, SnapshotInterval, .2);
        renderer.TransitionAircraft(poses, now, duration);
        lastPrepared = now;
        sourceCount = count;
        modelCount = poses.Length;
        receivedFrames++;
        drawPending = true;
    }

    [ThreadStatic] private static TimeSpan? frameTick;
    [ThreadStatic] private static double frameSeconds;
    private static double FrameTime(TimeSpan tick)
    {
        if (frameTick != tick) { frameTick=tick; frameSeconds=Now; }
        return frameSeconds;
    }

    internal void EnsureOrbitFrames() => Subscribe();
    internal Func<double, bool>? BeforeOrbitFrame { get; set; }
    private double lastApproachFrame;
    private double lastWeatherFrame = -1;
    private TimeSpan? lastRenderedTick;
    private void RenderAircraftFrame(object? sender, EventArgs e)
    {
        if (closed || !IsVisible || owner.WindowState == System.Windows.WindowState.Minimized) return;
        if (e is System.Windows.Media.RenderingEventArgs rendering)
        {
            if (lastRenderedTick == rendering.RenderingTime) return;
            lastRenderedTick = rendering.RenderingTime;
        }
        double now = e is System.Windows.Media.RenderingEventArgs tick ? FrameTime(tick.RenderingTime) : Now;
        bool orbitActive = BeforeOrbitFrame?.Invoke(now) == true;
        if (!converting && nextAircraft is { } next && (next.Frame.Count == 0 || now - lastStart >= SnapshotInterval))
        {
            nextAircraft = null;
            lastStart = now;
            _ = PrepareAircraftAsync(next.Frame, next.ByType, next.Style);
        }
        try
        {
            bool stars = renderer.Style.StarrySky && renderer.Style.StarCount > 0;
            int flash = FlightLighting.Flashes(now);
            bool ambient = renderer.ApproachActive && now-lastApproachFrame>=.045 || renderer.Lights > 0 && flash != lastFlash ||
                (renderer.Style.Night || renderer.Style.Auto || renderer.Style.Atmosphere || stars) && now-lastSolarDraw >= 30;
            // Only drive extra frames for precipitation visible from this camera.
            // Normal aircraft and orbit frames keep their original cadence.
            bool weather = animateWeather && cloudLayer != null && renderer.IsAnimatingWeather;
            if ((orbitActive || drawPending || ambient || weather && now-lastWeatherFrame >= .031) && displayed != null)
            {
                long builds = renderer.AircraftBatchBuilds;
                long bytes = renderer.AircraftUploadBytes + renderer.AircraftPaletteBytes;
                bool verify = checkLive && visibleFrames < 3 && modelCount > 0;
                Draw(verify,now);
                lastWeatherFrame = now;
                lastFlash = flash;
                lastApproachFrame=now;
                if (now-lastSolarDraw >= 30) lastSolarDraw = now;
                drawPending = renderer.IsInterpolating(now);
                if (drawPending && renderer.AircraftInstances > 0 && builds == renderer.AircraftBatchBuilds &&
                    bytes == renderer.AircraftUploadBytes + renderer.AircraftPaletteBytes) intermediateFrames++;
                if (verify && renderer.MovingInstances > 0 && renderer.AircraftPixels > 0) visibleFrames++;
                if (checkLive && visibleFrames >= 3 && intermediateFrames >= 10)
                {
                    checkLive = false;
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), $"GeoLive-{Environment.ProcessId}{(multi ? "-" + role : "")}.log"),
                        $"updates={receivedFrames} received={sourceCount} instances={renderer.AircraftInstances} moving={renderer.MovingInstances} draws={renderer.AircraftDrawCalls} verifiedFrames={visibleFrames} interpolatedWithoutUploads={intermediateFrames} motionBytes={renderer.AircraftUploadBytes} paletteBytes={renderer.AircraftPaletteBytes} labels={renderer.Labels} trails={renderer.Segments} lights={renderer.Lights}");
                }
                if (now - lastStatus >= .5 || sourceCount == 0 && lastStatus < lastPrepared)
                {
                    lastStatus = now;
                    aircraftStatus.Text = $"航空機　受信 {sourceCount}　モデル対象 {modelCount}　描画要求 {renderer.AircraftInstances}　ラベル {renderer.Labels}　航跡区間 {renderer.Segments}　灯火 {renderer.Lights}";
                }
            }
            if (!weather && BeforeOrbitFrame == null && !converting && nextAircraft == null && !drawPending && renderer.Lights == 0 && !renderer.Style.Night && !renderer.Style.Auto && !renderer.Style.Atmosphere && !stars) StopAircraftFrames();
        }
        catch (Exception ex)
        {
            StopAircraftFrames();
            aircraftStatus.Text = "航空機描画失敗 " + ex.Message;
        }
    }
    // Accept a saved JapanMap Wide payload, or one polling batch per line for a short GPU replay.
    internal static IEnumerable<RenderedAircraft[]> ReadFrames(string path)
    {
        var resolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(type =>
        {
            if (type.Type != typeof(RenderedAircraft)) return;
            foreach (var property in type.Properties)
            {
                if (property.Name == nameof(RenderedAircraft.GeoTrackPoints)) property.Name = "track";
                if (property.Name == nameof(RenderedAircraft.PatternGeoTrackPoints)) property.Name = "patternTrack";
            }
        });
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, TypeInfoResolver = resolver };
        options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        if (path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var line in File.ReadLines(path).Take(100))
            {
                using var batch = JsonDocument.Parse(line);
                yield return batch.RootElement.GetProperty("Updates").Deserialize<RenderedAircraft[]>(options)!;
            }
        }
        else
        {
            using var input = File.OpenRead(path);
            using var doc = JsonDocument.Parse(input);
            yield return doc.RootElement.GetProperty("aircraft").Deserialize<RenderedAircraft[]>(options)!;
        }
    }

    private void VerifyInterpolation(AircraftPose sample, TerrainView camera, List<string> lines)
    {
        const double epoch = 604800; // precision after seven days
        var origin = sample with { Ground = false, HeightMetres = 800, TrackDegrees = 0 };
        System.Numerics.Vector2 Capture(double t)
        {
            renderer.Draw(0, .8f, camera.Distance * .32f, 1, true, seconds: epoch + t);
            if (renderer.AircraftPixels == 0) throw new InvalidDataException("No aircraft in motion probe");
            return renderer.AircraftCentre;
        }

        void CheckAxis(string name, AircraftPose from, AircraftPose to, bool horizontal)
        {
            renderer.UpdateAircraft([origin]);
            var reference = Capture(0);
            renderer.TransitionAircraft([from], epoch - .5, 0);
            renderer.TransitionAircraft([to], epoch, .2);
            var start = Capture(0);
            long builds = renderer.AircraftBatchBuilds;
            long bytes = renderer.AircraftUploadBytes + renderer.AircraftPaletteBytes;
            var last = start;
            for (int i = 1; i <= 8; i++)
            {
                var centre = Capture(i*.025);
                if (i == 4 && System.Numerics.Vector2.Distance(centre, reference) > 1.5f)
                    throw new InvalidDataException($"{name} midpoint {centre} expected {reference}");
                if ((horizontal ? centre.X-last.X : last.Y-centre.Y) < .25f)
                    throw new InvalidDataException($"{name} did not advance {last} -> {centre}");
                last = centre;
            }
            if (renderer.AircraftBatchBuilds != builds || bytes != renderer.AircraftUploadBytes + renderer.AircraftPaletteBytes)
                throw new InvalidDataException("Interpolation reuploaded instances");
            if (Capture(.5) != last) throw new InvalidDataException("Motion overshoot");
            lines.Add($"{name} {start} -> {last} 8 steps, no instance uploads");
        }
        CheckAxis("longitude", origin with { Longitude = origin.Longitude-.007 },
            origin with { Longitude = origin.Longitude+.007 }, true);
        CheckAxis("latitude", origin with { Latitude = origin.Latitude-.005 },
            origin with { Latitude = origin.Latitude+.005 }, false);
        CheckAxis("altitude", origin with { HeightMetres = 560 }, origin with { HeightMetres = 1040 }, false);
        renderer.UpdateAircraft([origin]);
        Capture(0);
        uint north = renderer.AircraftMask;
        renderer.TransitionAircraft([origin with { TrackDegrees = 350 }], epoch-.5, 0);
        renderer.TransitionAircraft([origin with { TrackDegrees = 10 }], epoch, .2);
        Capture(0);
        var before = renderer.AircraftMask;
        Capture(.1);
        if (renderer.AircraftMask != north || before == north)
            throw new InvalidDataException($"Heading midpoint {renderer.AircraftMask:X8} expected {north:X8}");
        Capture(.2);
        if (renderer.AircraftMask == north || renderer.AircraftMask == before)
            throw new InvalidDataException("Heading did not advance");
        lines.Add($"350 -> 0 -> 10 matched north silhouette {north:X8}");

        var many = Enumerable.Range(0,257).Select(i => origin with { Key = $"probe-{i}" }).ToArray();
        renderer.UpdateAircraft(many);
        Capture(0);
        if (renderer.AircraftInstances != 257 || renderer.AircraftDrawCalls != 3)
            throw new InvalidDataException("Instance page boundary failed");
        long palette = renderer.AircraftPaletteBytes, motion = renderer.AircraftUploadBytes;
        renderer.UpdateAircraft(many);
        Capture(0);
        if (palette != renderer.AircraftPaletteBytes || motion != renderer.AircraftUploadBytes)
            throw new InvalidDataException("Identical snapshot uploaded");
        many[^1] = origin with { Key = "probe-256", TrackDegrees = 90 };
        renderer.UpdateAircraft(many);
        Capture(0);
        if (palette != renderer.AircraftPaletteBytes || renderer.AircraftUploadBytes - motion != 48)
            throw new InvalidDataException("Dirty page isolation failed");
        lines.Add("257 instances, 3 draws, identical=0 bytes, last pose only=48 bytes");
    }

    private void VerifyFlightLayers(RenderedAircraft[] frame,TerrainView camera,List<string> lines)
    {
        var all = new FlightStyle { Labels=true, Trails=true, Lights=true, Night=true, Auto=true };
        var poses = aircraftAdapter.ConvertFrame(frame,true,all);
        renderer.UpdateAircraft(poses);
        renderer.SolarTime = new DateTimeOffset(2026,6,21,3,0,0,TimeSpan.Zero);
        uint DrawLayer(FlightStyle style, double time = 0)
        {
            renderer.Style = style;
            renderer.Draw(.1f,1.15f,camera.Distance,1,true,seconds:time);
            return renderer.ColorSignature;
        }
        var day = DrawLayer(all);
        lines.Add($"Wide labels={renderer.Labels} trails={renderer.Segments} lamps={renderer.Lights}");
        if (renderer.Labels == 0 || renderer.Segments == 0 || renderer.Lights != 5*renderer.AircraftInstances)
            throw new InvalidDataException(lines[^1]);
        uint labelsOff = DrawLayer(all with { Labels=false });
        uint trailsOff = DrawLayer(all with { Trails=false });
        uint lightsOff = DrawLayer(all with { Lights=false });
        uint blink = DrawLayer(all,.11);
        renderer.SolarTime = renderer.SolarTime.Value.AddHours(12);
        uint night = DrawLayer(all);
        uint unlit = DrawLayer(all with { City=0,Airport=0 });
        uint city = DrawLayer(all with { Airport=0 });
        uint airport = DrawLayer(all with { City=0 });
        var report = $"day={day:X8} labelsOff={labelsOff:X8} trailsOff={trailsOff:X8} lightsOff={lightsOff:X8} blink={blink:X8} night={night:X8} unlit={unlit:X8} city={city:X8} airport={airport:X8}";
        lines.Add(report);
        if (new HashSet<uint>{day,labelsOff,trailsOff,lightsOff,blink,night,unlit,city,airport}.Count != 9)
            throw new InvalidDataException(report);
        renderer.SolarTime = renderer.SolarTime.Value.AddHours(-12);
        if (DrawLayer(all with { ForceNight=true }) != night)
            throw new InvalidDataException("Forced night differs from full night");

        // Isolate each layer from the same moving model and compare changed screen pixels.
        var sample = poses[0] with { Ground=false, HeightMetres=650, TrackDegrees=0 };
        var decoration = sample.Decoration! with { Label="羽田 NH123★\n2133ft 179kt", Phase=0 };
        sample = sample with { Decoration=decoration };
        renderer.TransitionAircraft([sample with { Longitude=sample.Longitude-.007 }],0,0);
        renderer.TransitionAircraft([sample with { Longitude=sample.Longitude+.007 }],.5,.2);
        var plain = all with { Lights=false, Labels=false, Trails=false };
        double ChangedX(FlightStyle layer,double time)
        {
            DrawLayer(plain,time);
            var background = renderer.VerifiedPixels.ToArray();
            DrawLayer(layer,time);
            var pixels = renderer.VerifiedPixels;
            long sum=0;
            int changed=0;
            for (int i=0;i<pixels.Length;i++)
                if (pixels[i]!=background[i]) { changed++; sum+=i%768; }
            if (changed==0) throw new InvalidDataException($"Layer missing {layer}");
            return (double)sum/changed;
        }
        foreach (var (name,layer) in new[] { ("label",plain with { Labels=true }),
            ("navigation", plain with { Lights=true }), ("trail",plain with { Trails=true }) })
        {
            double begin=ChangedX(layer,.5), middle=ChangedX(layer,.6), end=ChangedX(layer,.7);
            lines.Add($"{name} changed pixels centroid X {begin:F1} -> {middle:F1} -> {end:F1}");
            if (middle<=begin || end<=middle) throw new InvalidDataException(lines[^1]);
        }
        var lightStyle = plain with { Lights=true };
        uint first = DrawLayer(lightStyle,6), gap = DrawLayer(lightStyle,6.10);
        uint second = DrawLayer(lightStyle,6.15), steady = DrawLayer(lightStyle,6.25);
        if (first!=second || first==gap || gap==steady)
            throw new InvalidDataException($"Unexpected flash pattern {first:X8} {gap:X8} {second:X8} {steady:X8}");
        lines.Add($"Strobe/beacon {first:X8} {gap:X8} {second:X8} {steady:X8}");
        renderer.UpdateAircraft([]);
        DrawLayer(all);
        if (renderer.Labels+renderer.Lights+renderer.Segments != 0)
            throw new InvalidDataException("Stale overlays");
        renderer.SolarTime = null;
        renderer.Style = new();
    }

    private async Task VerifyAircraftAsync(string path, CancellationToken token)
    {
        var frames = await Task.Run(() => ReadFrames(path).ToArray(), token);
        var first = frames[0][0];
        var camera = new TerrainView(first.Lon, first.Lat, frames.Length > 1 ? 11 : 12);
        var terrain = await Task.Run(() => tiles.LoadAsync(camera, token), token);
        token.ThrowIfCancellationRequested();
        renderer.Upload(terrain.Mesh, terrain.Pixels);
        uint Capture(double seconds = 0)
        {
            renderer.Draw(.1f, 1.15f, camera.Distance, 1, true, seconds: seconds);
            return renderer.ColorSignature;
        }
        var baseline = Capture();
        var hashes = new HashSet<uint>();
        var lines = new List<string>();
        int interpolated = 0, different = 0;
        uint previous = baseline;
        foreach (var frame in frames)
        {
            var poses = aircraftAdapter.ConvertFrame(frame, true);
            double time = lines.Count * .125;
            renderer.TransitionAircraft(poses, time, .125);
            var middle = Capture(time + .0625);
            var uploaded = renderer.AircraftUploadBytes + renderer.AircraftPaletteBytes;
            var hash = Capture(time + .125);
            if (renderer.AircraftUploadBytes + renderer.AircraftPaletteBytes != uploaded)
                throw new InvalidDataException("Duplicate endpoint transfer");
            if (renderer.MovingInstances > 0)
            {
                interpolated++;
                if (middle != previous && middle != hash) different++;
            }
            previous = hash;
            if (hash == baseline || renderer.AircraftPixels == 0)
                throw new InvalidDataException($"Aircraft absent at frame {lines.Count}, instances={renderer.AircraftInstances}");
            hashes.Add(hash);
            lines.Add($"source={frame.Length} poses={poses.Length} submitted={renderer.AircraftInstances} pixels={renderer.AircraftPixels} hash={hash:X8}");
        }
        renderer.UpdateAircraft([]);
        if (Capture() != baseline || renderer.AircraftPixels != 0 || (frames.Length > 1 && hashes.Count < 2))
            throw new InvalidDataException("Aircraft removal or motion failed");
        if (interpolated > 0 && different == 0) throw new InvalidDataException("Missing replay midpoints");
        lines.Add($"Replay interpolated={interpolated} midpointsDifferentFromBothEnds={different} poseBytes={renderer.AircraftUploadBytes} paletteBytes={renderer.AircraftPaletteBytes} labels={renderer.Labels} trails={renderer.Segments} lights={renderer.Lights}");
        var single = aircraftAdapter.ConvertFrame(frames[0], true)[0];
        renderer.UpdateAircraft([single with { HeightMetres = -1000, Ground = false }]);
        if (Capture() != baseline || renderer.AircraftPixels != 0 || renderer.AircraftInstances != 1)
            throw new InvalidDataException("Depth occlusion failed");
        VerifyInterpolation(single, camera, lines);
        if (frames.Length == 1) VerifyFlightLayers(frames[0],camera,lines);
        renderer.UpdateAircraft([single]);
        var moved = await Task.Run(() => tiles.LoadAsync(camera.Pan(48, 0), token), token);
        token.ThrowIfCancellationRequested();
        renderer.Upload(moved.Mesh, moved.Pixels);
        Capture();
        if (renderer.AircraftPixels == 0) throw new InvalidDataException("Aircraft lost after terrain update");
        lines.Add($"Depth OK, moved pixels={renderer.AircraftPixels}");
        Finish($"Aircraft OK frames={frames.Length} distinct={hashes.Count} restored={baseline:X8}\n" + string.Join("\n", lines), 0);
    }
}
#endif
