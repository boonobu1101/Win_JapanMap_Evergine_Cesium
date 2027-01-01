using System.IO;
using System.Numerics;
using System.Windows.Controls;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Win_AirMap;
using Win_JapanMap;
using Win_JapanMap.Aircraft;
using Win_JapanMap.Settings;

internal static partial class Program
{
    private static void TestPlaceLabels(TileRenderer renderer)
    {
        var profile=Path.GetTempFileName();
        try
        {
            File.WriteAllText(profile,"""{"EnableGeographicLabels":false,"GeographicLabelFontSize":13}""");
            var settings=Win_AirMap.Services.AppSettingsStore.Load(profile);
            Check(!settings.GroundMapLabelsEnableBit && settings.GeographicLabelFontSize==13,"Legacy label preferences");
            settings.GroundMapLabelsEnableBit=true;
            Win_AirMap.Services.AppSettingsStore.Save(settings,profile);
            var restored=Win_AirMap.Services.AppSettingsStore.Load(profile);
            Check(!restored.EnableGeographicLabels && restored.GroundMapLabelsEnableBit,"Independent label switches");
        }
        finally { File.Delete(profile); }
        var catalog=new PlaceCatalog();
        var view=new TerrainView(139.75,35.68,9);
        var wide=catalog.Near(view,false,100);
        var national=catalog.Near(new(137,35,4),false,100);
        Check(national.Length==220 && national.Select(p=>p.Name).Distinct().Count()==220 &&
            national.All(p=>p.Icon!=null) && national.Count(p=>p.Icon!.Tier==0)==12,"Win Hima Air city catalog");
        Check(wide.Any(p=>p.Name=="東京" && p.Priority==PlaceRank.MajorCity) &&
            wide.Count(p=>p.Name=="横浜")==1 && !wide.Any(p=>p.Name.EndsWith('区')),"Regional city grouping");
        Check(wide.SequenceEqual(wide.OrderBy(p=>p.Priority)),"Geographic priorities");
        var close=catalog.Near(view with { Zoom=13 },true,100);
        Check(close.Any(p=>p.Name=="東京") && close.Any(p=>p.Name=="銀座" && p.Priority==PlaceRank.Featured),
            "Close cities and priority districts");

        const int n=TerrainExtent.Width;
        renderer.Upload(TerrainMesh.Build(view,new float[n*n],n,default),new byte[n*n*4]);
        renderer.Style=new() { GeographicFont=7 };
        renderer.Rasterize=_=>new(Enumerable.Repeat((byte)255,1024).ToArray(),22);
        void Draw()=>renderer.Draw(0,1.54f,view.Distance,1,true);
        Draw();
        var blank=renderer.VerifiedPixels.ToArray();
        renderer.Places=wide;
        Draw();
        var regions=new HashSet<(int,int)>();
        for(int i=0;i<blank.Length;i++)
            if(blank[i]!=renderer.VerifiedPixels[i])regions.Add((i%640*6/640,i/640*4/360));
        Console.WriteLine($"City labels: {renderer.Labels} in {regions.Count}/24 regions");
        Check(regions.Count>=15 && renderer.Labels is >10 and <=100,"Place labels concentrated in the centre");
        int clearCount=renderer.Labels;
        var normalStyle=renderer.Style;
        renderer.Style=normalStyle with { Haze=new(0,1000,0,1000), TerrainHaze=new(0,1000) };
        renderer.Places=[];
        Draw();
        var hazyBlank=renderer.VerifiedPixels.ToArray();
        renderer.Places=wide;
        Draw();
        Check(renderer.Labels==clearCount && Different(hazyBlank,renderer.VerifiedPixels.ToArray())>500,
            "Geographic labels hidden by full haze");
        Console.WriteLine($"PASS {clearCount} geographic labels under full haze");
        renderer.Style=normalStyle with { GeographicLabelLimit=10 };
        Draw();
        Check(renderer.Labels is >0 and <=10,"Visible place limit");
        renderer.Places=[new("東京",35.68,139.75),new("隣",35.681,139.751),new("東京",35.8,139.4)];
        Draw();
        Check(renderer.Labels==1,"Duplicate or crowded place anchors");
        renderer.Places=[];
        Draw();
        Check(renderer.Labels==0 && renderer.VerifiedPixels.SequenceEqual(blank),"Place layer removal");
        var tokyo=wide.Single(p=>p.Name=="東京");
        var low=new TerrainView(tokyo.Longitude,tokyo.Latitude-.018,14);
        renderer.Upload(TerrainMesh.Build(low,new float[n*n],n,default),new byte[n*n*4]);
        float focus=0;
        var pose = new GroundCamera(GroundCamera.MaxSteps,0).Resolve(low.Distance,.8f,0).ForProjection(ref focus);
        renderer.FocusHeight=focus;
        renderer.LookUp=pose.Tilt+pose.Pitch;
        uint[] Level()
        {
            renderer.Draw(0,pose.Tilt,pose.Distance,1,true);
            return renderer.VerifiedPixels.ToArray();
        }
        var groundBlank=Level();
        renderer.Places=[tokyo];
        renderer.Style=renderer.Style with { GeographicFont=14 };
        int small=Different(Level(),groundBlank);
        renderer.Style=renderer.Style with { GeographicFont=28 };
        int large=Different(Level(),groundBlank);
        Check(renderer.Labels==1 && small>30 && large>small*2,"Ground labels and text size");
        renderer.Places=[tokyo with { Latitude=low.Latitude+.10 }];
        Check(groundBlank.SequenceEqual(Level()),"City behind Earth visible at 2 m");
        renderer.Places=[];
        Check(groundBlank.SequenceEqual(Level()),"Ground labels remain after removal");
        renderer.LookUp=0;
        renderer.FocusHeight=null;
        Console.WriteLine($"PASS horizon city at 2 m, 14/28px glyph coverage {small}/{large}");
        Console.WriteLine($"PASS Place priorities, zoom, spacing, limit and removal, {regions.Count}/24 regions");
    }

    private static void TestRegionalLighting(TileRenderer renderer)
    {
        // Wide, looking north over Kanto. A black surface isolates the NL01 layer.
        const int n = TerrainExtent.Width;
        var view = new TerrainView(139.3224, 35.1411, 9.351);
        var mesh = TerrainMesh.Build(view, new float[n*n], n, default);
        var black = new byte[n*n*4];
        var atlas = GeoNightAtlas.RegionalLights;
        Check(ReferenceEquals(atlas, GeoNightAtlas.RegionalLights), "Regional map was rebuilt");
        Check(GeoNightAtlas.Build(view, default) == null, "Wide regional samples still use terrain texels");
        var night = mesh with { RegionalLights = atlas };
        renderer.Aspect = 640f / 360;
        renderer.LookUp = 0;
        var wideHaze = new Vector2(100000,1000000);
        uint[] Capture(float city, Vector2? haze = null)
        {
            renderer.Style = new() { Night=true, ForceNight=true, City=city, Dimming=.5f, MapQualityPercent=200, TerrainHaze=haze ?? wideHaze };
            renderer.CaptureResolved(-.30017f, .4099f, view.Distance, 1);
            return renderer.VerifiedPixels.ToArray();
        }
        renderer.Upload(night, black);
        var nearHaze = new Vector2(23000,167000);
        var nearOn = Capture(1,nearHaze);
        var nearOff = Capture(0,nearHaze);
        var on = Capture(1);
        var off = Capture(0);
        int Glow(int i) => (int)(on[i] & 255) - (int)(off[i] & 255);
        int lit = 0, spikes = 0, nearLit = 0;
        for (int y = 5; y < 85; y++)
        for (int i = y * 640 + 100; i < y * 640 + 540; i++)
        {
            if ((int)(nearOn[i]&255) - (int)(nearOff[i]&255) >= 3) nearLit++;
            if (Glow(i) >= 3) lit++;
            if (Glow(i) - Math.Max(Glow(i-1), Glow(i+1)) >= 8) spikes++;
        }
        Check(lit > nearLit, $"Wide haze did not restore distant lights: {nearLit} -> {lit}");
        Console.WriteLine($"PASS wide haze thresholds, {nearLit} -> {lit} lit samples");
        Check(lit > 200 && spikes < 10, $"Regional lights lost or striped: {lit} lit, {spikes} spikes");
        renderer.Upload(mesh, black);
        Check(Capture(1).SequenceEqual(off), "Regional light bound after removal");
        renderer.Upload(night, black);
        Check(Capture(1).SequenceEqual(on), "Regional light not restored");
        Console.WriteLine($"PASS Wide night light interpolation, {lit} lit pixels, {spikes} spikes, layer restoration");
    }

    private static void TestCitySkyline(string directory)
    {
        // Two faces per building, with duplicated vertices on the shared edge.
        // The third building is in a separate block. Its roof should survive
        // before the second building in the already represented block.
        var vertices = new List<Vector4>();
        var indices = new List<uint>();
        void Building(float east, float height, int id)
        {
            foreach (var x in new[] { 0, 1, 2, 0, 2, 3 })
            {
                indices.Add((uint)(vertices.Count / 2));
                vertices.Add(new(east + (x % 2), 0, x >= 2 ? height : 0, 0xbcc0c3));
                vertices.Add(new(x >= 2 ? height : 0, id, -1, 0));
            }
        }
        Building(10, 90, 1);
        Building(20, 80, 2);
        Building(220, 65, 3);
        var mesh = new SceneryMesh("test",139.78,35.55,vertices.ToArray(),indices.ToArray(),[],[new(-1,0,18)]);
        var city = CityTiles.Reduce(mesh, 4096);
        Check(city.Vertices.Length == 24 && city.Indices.Length == 18, "City vertex sharing");
        var partial = city.Select("test", 2 * (4 * 32 + 6 * 4));
        Check(partial != null && partial.Indices.Length == 12 && partial.Indices.All(i => i < 8) &&
            partial.Vertices[1].Y == 1 && partial.Vertices[9].Y == 3, "City block and height priorities");
        string file = Path.Combine(directory, "skyline");
        CityTiles.WriteSkyline(file, 42, 3, city);
        var cached = CityTiles.ReadSkyline(file, 42, 3);
        Check(cached != null && cached.Vertices.SequenceEqual(city.Vertices) &&
            cached.Indices.SequenceEqual(city.Indices) && cached.Ends.SequenceEqual(city.Ends), "Skyline round trip");
        Check(CityTiles.ReadSkyline(file, 43, 3) == null && CityTiles.ReadSkyline(file, 42, 2) == null,
            "Stale city source or height policy reused");
        const long limit = 2 * (4 * 32 + 6 * 4);
        var limited = CityTiles.ReadSkyline(file,42,3,limit)?.Select("test",limit);
        Check(limited != null && limited.Vertices.SequenceEqual(partial!.Vertices) &&
            limited.Indices.SequenceEqual(partial.Indices), "Partial skyline read differs from full selection");
        using (var stream = File.OpenWrite(file))
        {
            stream.Seek(-4, SeekOrigin.End);
            stream.Write(BitConverter.GetBytes(uint.MaxValue));
        }
        Check(CityTiles.ReadSkyline(file,42,3,1)==null, "Corrupt index in skipped skyline tail");
        using (var stream = File.OpenWrite(file)) stream.SetLength(48);
        Check(CityTiles.ReadSkyline(file, 42, 3) == null, "Truncated skyline cache");
        Console.WriteLine("PASS city block coverage, whole buildings, vertex sharing and cache validation");
    }

    private static void TestRenderingOptions(SettingsWindow window, RenderingSettings settings, string directory)
    {
        var page = window.Tabs.Items.OfType<TabItem>().Single(i => i.Header as string == "描画・負荷");
        var panel = (StackPanel)((ScrollViewer)page.Content).Content;
        var flags = panel.Children.OfType<CheckBox>().ToDictionary(
            c => c.GetBindingExpression(CheckBox.IsCheckedProperty)!.ParentBinding.Path.Path);
        var controls = panel.Children.OfType<StackPanel>().SelectMany(row => row.Children.OfType<Slider>())
            .ToDictionary(c => c.GetBindingExpression(Slider.ValueProperty)!.ParentBinding.Path.Path);
        var sliders = controls.Where(p=>p.Key.StartsWith("Taxiway")).Select(p=>p.Value).ToArray();
        var legacyPath = Path.Combine(directory,"legacy-haze.json");
        File.WriteAllText(legacyPath, """{"HazeHorizontalScale":0.1,"HazeVerticalScale":0.1}""");
        var oldApp = new Win_AirMap.Models.AppSettings { AircraftFadeStartKm=70, AircraftFadeEndKm=500 };
        var migrated = RenderingSettings.Load(legacyPath,oldApp);
        Check(migrated.Haze == new HazeDistances(700000,5000000,700000,5000000),"Legacy long distance migration");
        migrated.HazeHorizontalEndKm = 6500;
        migrated.Save(legacyPath);
        Check(RenderingSettings.Load(legacyPath,oldApp).Haze == migrated.Haze, "Saved distances override legacy settings");
        Console.WriteLine("PASS haze migration and reload");
        void Slide(string key, double km) => controls[key].SetCurrentValue(Slider.ValueProperty, km);
        Check(settings.Haze == new HazeDistances(23000,167000,210000,1500000), "Haze defaults");
        var input = panel.Children.OfType<StackPanel>().SelectMany(row=>row.Children.OfType<TextBox>())
            .Single(t=>t.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path==nameof(settings.HazeHorizontalStartKm));
        input.SetCurrentValue(TextBox.TextProperty, "42");
        input.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
        Check(controls[nameof(settings.HazeHorizontalStartKm)].Value==42,"Distance entry updates slider");
        Slide(nameof(settings.HazeHorizontalStartKm), 180);
        Check(settings.HazeHorizontalEndKm == 181, "Live start crossing");
        Slide(nameof(settings.HazeHorizontalEndKm), 100);
        Check(settings.HazeHorizontalStartKm == 99, "Live end crossing");
        Slide(nameof(settings.HazeHorizontalStartKm), 20);
        Slide(nameof(settings.HazeVerticalStartKm), 300);
        Slide(nameof(settings.HazeVerticalEndKm), 900);
        var h = settings.Haze;
        Slide(nameof(settings.HazeTerrainStartKm), 75);
        Slide(nameof(settings.HazeTerrainEndKm), 525);
        Check(settings.TerrainHaze==new Vector2(75000,525000) && settings.Haze==h, "Independent terrain sliders");
        Check(h == new HazeDistances(20000,100000,300000,900000), "Live distance binding");
        Check(h.Transmission(new(20000,0,0))==1 && h.Transmission(new(0,100000,0))==0 &&
            Math.Abs(h.Transmission(new(0,0,-600000))-.5f)<.0001f &&
            h.Transmission(new(12000,16000,300000))==1, "Directional haze thresholds");
        Check(h.Transmission(new(48000,64000,-600000))==.15625f &&
            h.Transmission(new(60000,0,750000))==.15625f &&
            h.Transmission(new(60000,0,-600000))==.5f &&
            h.Transmission(new(60000,0,-900000))==0, "Stronger axis wins without compounding");
        Console.WriteLine("PASS diagonal haze: horizontal, vertical, tie and cutoff");
        Console.WriteLine("PASS haze slider bindings, crossed ranges and directional distances");
        Check(flags.Count==9 && flags.Values.All(box=>box.IsChecked == false), "Rendering defaults");
        string path = Path.Combine(directory,"rendering.json");
        foreach (var (key,box) in flags)
        {
            box.SetCurrentValue(CheckBox.IsCheckedProperty,true);
            bool taxiway = key == nameof(settings.TaxiwayLightsEnableBit);
            Check(sliders.Length == 2 && sliders.All(s=>s.IsEnabled == taxiway), "Taxiway controls");
            if (taxiway)
            {
                sliders[0].SetCurrentValue(Slider.ValueProperty, 180d);
                sliders[1].SetCurrentValue(Slider.ValueProperty, 50d);
            }
            settings.Save(path);
            DesktopApp.Rendering = RenderingSettings.Load(path);
            foreach (bool airport in new[] {false,true})
            {
                var style = GeoAircraftAdapter.Style(new(),new(),airport);
                Check(style.Haze == h && style.TerrainHaze==settings.TerrainHaze, "Shared haze settings");
                foreach (string name in flags.Keys)
                {
                    var mapped = typeof(FlightStyle).GetProperty(name[..^"EnableBit".Length])!;
                    Check((bool)mapped.GetValue(style)! == (key==name), $"Independent rendering option {key} vs {name}");
                }
                if (taxiway) Check(style.TaxiwaySpread==1.8f && style.TaxiwayDimming==.5f, "Taxiway slider mapping");
            }
            box.SetCurrentValue(CheckBox.IsCheckedProperty,false);
        }
        DesktopApp.Rendering = new();
        Console.WriteLine("PASS 9 independent WPF options, persisted values and flight styles");
    }

    // Check the two exposed T2 north gallery ends that flickered at low pitch.
    private static void TestGalleryEnds(TerrainMesh scene, bool doubleHeight)
    {
        var vertices = scene.Scenery.Single(m => m.Id.StartsWith("haneda-terminal-detail#")).Vertices;
        var (sin, cos) = MathF.SinCos(30.15f * MathF.PI / 180);
        foreach (var (x, y) in new[] { (765f, 396f), (743f, 639f) })
        {
            float? wall = null, trim = null;
            for (int i = 0; i < vertices.Length; i += 2)
            {
                var v = vertices[i];
                float north = cos * v.Y - sin * v.X;
                if (MathF.Abs(north - y) > .1f) continue;
                float east = cos * v.X + sin * v.Y - x;
                float height = v.Z / (doubleHeight ? 2 : 1);
                if (MathF.Abs(east - 12) < .001f && MathF.Abs(height - 5.32f) < .001f) wall = north;
                if (MathF.Abs(east - 12.475f) < .001f && MathF.Abs(height - 5.3f) < .001f) trim = north;
            }
            Check(trim - wall >= .019f, $"T2 gallery fascia clearance at ({x}, {y})");
        }
    }

    // The lit stand numbers and apron floodlights used to blink as they
    // moved between SSAA samples. Keep the clock fixed to exclude beacons.
    private static void TestNightOrbit(TileRenderer renderer)
    {
        renderer.Style = new() { Night=true, ForceNight=true, MapQualityPercent=200, BuildingCulling=true };
        const int width = 520, height = 270;
        var previous = new byte[width * height];
        var older = new byte[previous.Length];
        int spikes = 0, bright = 0;
        for (int frame = 0; frame < 32; frame++)
        {
            renderer.CaptureResolved(1.567f + frame * MathF.PI / 3600, .23f, 1250, 1, .42);
            var pixels = renderer.VerifiedPixels;
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                byte green = (byte)((pixels[(y + 45) * 640 + x + 60] >> 8) & 255);
                if (green > 128) bright++;
                if (frame >= 2 && Math.Abs(previous[i] - older[i]) >= 128 &&
                    Math.Abs(green - previous[i]) >= 128 && Math.Abs(green - older[i]) <= 16)
                    spikes++;
                older[i] = previous[i];
                previous[i] = green;
            }
        }
        Check(bright > 1000, $"Missing night lighting ({bright} bright samples)");
        Check(spikes <= 5, $"Night orbit produced {spikes} single-frame spikes");
        Console.WriteLine($"PASS 2x night orbit, {spikes} single-frame spikes, {bright} bright samples");
    }

    private static void TestRendering(TileRenderer renderer, TerrainMesh original, byte[] pixels)
    {
        var scene = original with { Scenery=original.Scenery.Select(s=>s.WithVisibilityBounds()).ToArray() };
        renderer.Upload(scene,pixels);
        TestNightOrbit(renderer);
        var view = new TerrainPass.BuildingView(Matrix4x4.Identity,1,Vector4.Zero);
        var block = new TerrainPass.BuildingBatch(-1,0,3,Vector4.Zero,Vector4.One);
        Check(view.Visible(block,Vector4.Zero) && !view.Visible(block,new(20,20,0,0)), "Offscreen rejection");
        Check(scene.Scenery.Any(m=>m.Batches?.Length>10),"Large model batching");
        for (int i=0;i<12;i++)
        {
            uint Render(bool cull)
            {
                renderer.Style = new() { BuildingCulling=cull, Atmosphere=i%2==0,
                    Night=i%3==0, ForceNight=i%3==0 };
                renderer.Draw(.31f+i*.51f,.37f,1200,(i%3)*1.5f,true,70,-20);
                return renderer.ColorSignature;
            }
            Check(Render(false)==Render(true), $"Building visibility at fractional orbit {i}");
        }
        renderer.Style = new() { CacheBackground=true, BuildingCulling=true, Atmosphere=true };
        void Draw(float angle=.3f) => renderer.Draw(angle,.48f,2700,1,false,20,30,.8);
        var originalStyle = renderer.Style;
        foreach (bool atmosphere in new[]{true,false})
        {
            renderer.Style = originalStyle with { Atmosphere=atmosphere };
            void VerifyHaze() => renderer.Draw(.3f,.48f,2700,1,true,20,30,.8);
            VerifyHaze(); VerifyHaze(); VerifyHaze();
            var clear = renderer.ColorSignature;
            renderer.Style = renderer.Style with { Haze=new(0,1000,0,1000) };
            VerifyHaze();
            Check(renderer.ColorSignature == clear,"Aircraft haze changed the terrain");
            renderer.Style = renderer.Style with { TerrainHaze=new(0,1000) };
            VerifyHaze();
            Check(renderer.ColorSignature != clear,"Haze slider did not invalidate the cached terrain");
        }
        uint[] Horizon(Vector2 range)
        {
            renderer.Style=originalStyle with { TerrainHaze=range };
            renderer.Draw(.3f,.05f,2700,1,true,20,30,.8);
            return renderer.VerifiedPixels.ToArray();
        }
        var distant=Horizon(new(300000,465000));
        var close=Horizon(new(10000,20000));
        int changed=Enumerable.Range(0,640*100).Count(i=>distant[i]!=close[i]);
        Check(changed>100,"Horizon sky did not respond to terrain distance");
        Console.WriteLine($"PASS horizon haze, {changed} changed sky pixels");
        Console.WriteLine("PASS haze changes on cached terrain with solar atmosphere ON and OFF");
        renderer.Style = originalStyle;
        foreach (int quality in new[]{0,150,200,100})
        {
            renderer.Style=renderer.Style with { MapQualityPercent=quality };
            long start=renderer.BackgroundHits;
            Draw(); Draw(); Draw();
            Check(renderer.BackgroundHits==start+1,"Static background was not reused");
            renderer.Fade=.4f;
            Draw();
            Check(renderer.BackgroundHits==start+2,"Fade should remain live");
            renderer.Fade=0;
            Draw(.302f); Draw(.304f);
            Check(renderer.BackgroundHits==start+2,"Orbit reused an outdated frame");
        }
        Draw(); Draw();
        long before = renderer.BackgroundHits;
        renderer.SolarTime = renderer.SolarTime!.Value.AddHours(3);
        Draw();
        renderer.Refine(new byte[2048*2048*4],0,0);
        Draw();
        renderer.Upload(scene,pixels);
        Draw();
        renderer.Style = renderer.Style with { CacheBackground=false };
        Draw(); Draw(); Draw();
        Check(renderer.BackgroundHits==before,"Time, imagery, scene or OFF did not invalidate cache");

        var test = TerrainMesh.Build(original.View,new float[original.Width*original.Width],original.Width,default);
        TestDepthPrecision(renderer,test);
        uint Lamps(int kind, bool enabled, float spread, float dimming)
        {
            renderer.Upload(test with { Lamps=[new(0,0,1,BitConverter.Int32BitsToSingle(0xff00|kind))],LampGround=[0] },pixels);
            renderer.Style=new() { Night=true, ForceNight=true, TaxiwayLights=enabled, TaxiwaySpread=spread, TaxiwayDimming=dimming };
            renderer.Draw(.3f,.6f,5600,1,true);
            return renderer.ColorSignature;
        }
        foreach (int kind in new[]{10,11})
        {
            uint full=Lamps(kind,true,2.5f,0);
            Check(full!=Lamps(kind,true,.5f,0) && full!=Lamps(kind,true,2.5f,1.5f), "Taxiway spread and dimming");
        }
        Check(Lamps(7,false,1,0)==Lamps(7,true,2,1),"Runway lights affected by taxiway adjustment");
        TestCachedLamps(renderer,test,pixels);
        Console.WriteLine("PASS 12 culling comparisons, background cache, SSAA, sky and taxiway isolation");
    }

    private static void TestCachedLamps(TileRenderer renderer, TerrainMesh test, byte[] pixels)
    {
        static Vector4 Lamp(float x,int kind) => new(x,0,20,BitConverter.Int32BitsToSingle(0xff00|kind));
        // Two overlapping lights straddle a flashing one. Reordering the
        // constant lights, or caching the strobe, must alter this comparison.
        renderer.Upload(test with { Lamps=[Lamp(-9,10),Lamp(0,13),Lamp(9,8)],LampGround=[4,4,4] },pixels);
        foreach (bool batch in new[] { true, false })
        {
            renderer.Style=new() { Night=true,ForceNight=true,CacheBackground=false,
                MapQualityPercent=batch ? 100 : 150,BatchGroundLights=batch };
            uint[] Frame(double seconds)
            {
                renderer.CaptureResolved(.3f,.6f,2200,2,seconds);
                return renderer.VerifiedPixels.ToArray();
            }
            var on=Frame(.01);
            var off=Frame(1.1);
            Check(!on.AsSpan().SequenceEqual(off),"No approach flash");
            long hits=renderer.BackgroundHits;
            renderer.Style=renderer.Style with { CacheBackground=true };
            Frame(.01);
            Frame(.01);
            Check(off.AsSpan().SequenceEqual(Frame(1.1)) && on.AsSpan().SequenceEqual(Frame(2.01)) &&
                renderer.BackgroundHits>=hits+2,"Cached lights changed the flash phase or blend order");
        }
        Console.WriteLine("PASS steady lights, approach flash timing and blend order with background reuse");
    }

    private static void TestDepthPrecision(TileRenderer renderer, TerrainMesh terrain)
    {
        // A white surface 12 cm above the ground, like the Haneda Garden slab.
        // At 4.6 km, standard depth rounds its samples onto the terrain.
        var vertices = new Vector4[1024];
        vertices[0]=new(-300,-300,.12f,0xffffff);
        vertices[2]=new( 300,-300,.12f,0xffffff);
        vertices[4]=new( 300, 300,.12f,0xffffff);
        vertices[6]=new(-300, 300,.12f,0xffffff);
        var slab = new SceneryMesh("slab",0,0,vertices,[0,1,2,0,2,3],[],[new(-1,0,6)]) { SceneLocal=true };
        var background = new byte[terrain.Width*terrain.Width*4];
        var scene = terrain with { Scenery=[slab.WithVisibilityBounds()] };
        renderer.Upload(scene,background);
        renderer.Style = new() { BuildingCulling=true, Atmosphere=true, CacheBackground=true };
        uint legacy = renderer.CaptureResolved(.32f,.89f,4600,1);
        renderer.Style = renderer.Style with { MapQualityPercent=200 };
        for (int i=0;i<16;i++)
        {
            renderer.CaptureResolved(.32f+i*MathF.PI/10800,.89f,4600,1);
            var pixels = renderer.VerifiedPixels;
            for (int y=168;y<192;y++)
                for (int x=308;x<332;x++)
                    Check((pixels[y*640+x]&255)>100, "Ground flickered through the raised slab");
        }
        renderer.Style = renderer.Style with { MapQualityPercent=0 };
        Check(renderer.CaptureResolved(.32f,.89f,4600,1)==legacy, "Native depth was not restored");

        renderer.Style = new() { Night=true, ForceNight=true, MapQualityPercent=200, TaxiwayLights=true };
        uint Lamp(float z)
        {
            renderer.Upload(terrain with { Lamps=[new(0,0,z,BitConverter.Int32BitsToSingle(0xff0a))], LampGround=[0] },background);
            return renderer.CaptureResolved(.4f,.8f,800,1);
        }
        renderer.Upload(terrain,background);
        uint unlit=renderer.CaptureResolved(.4f,.8f,800,1);
        Check(Lamp(2)!=unlit && Lamp(-20)==unlit, "Reversed depth hid a lamp or exposed one through terrain");
        Console.WriteLine("PASS SSAA 2x orbit, 12 cm separation, lamp occlusion and native depth restoration");
    }

    private static async Task TestPreloadAsync()
    {
        const long memory=8L<<30;
        Check(PreloadBudget.Choose(25,memory,false).Loads==3 && PreloadBudget.Choose(50,memory,false).Loads==2
              && PreloadBudget.Choose(90,memory,false).Loads==1 && PreloadBudget.Choose(20,memory,true).Loads==1
              && PreloadBudget.Choose(20,1L<<30,false).Loads==1, "Preload capacity");
        foreach (var budget in new PreloadBudget?[] {null,new()})
        {
            int[] hits = new int[12];
            await GeoTiles.ForEachTileAsync(Enumerable.Range(0,hits.Length),budget,default,
                async (i,ct)=> { await Task.Delay(1,ct); Interlocked.Increment(ref hits[i]); });
            Check(hits.All(h=>h==1),"Incomplete or duplicate tiles");
        }
        using var request=new CancellationTokenSource();
        int active=0;
        try
        {
            await GeoTiles.ForEachTileAsync(Enumerable.Range(0,20),new(),request.Token,async (_,token)=>
            {
                Interlocked.Increment(ref active);
                try { request.Cancel(); await Task.Delay(20,token); }
                finally { Interlocked.Decrement(ref active); }
            });
            throw new InvalidOperationException("Cancellation ignored");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        Check(active==0,"Cancelled preload left writers running");
        Console.WriteLine("PASS preload CPU, memory and slow-frame budgets, tile completeness and cancellation");
    }
}
