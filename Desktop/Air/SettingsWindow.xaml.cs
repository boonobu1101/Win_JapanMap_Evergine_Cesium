using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Win_JapanMap;
using Win_JapanMap.Aircraft;
using Win_JapanMap.Settings;
using Win_JapanMap.Services;
using Win_AirMap.ViewModels;
namespace Win_AirMap;

public partial class SettingsWindow : Window
{
    internal TextBlock WeatherStatus { get; } = new() { TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,6,0,6) };
    internal TextBlock OrbitModeStatus { get; } = new() { Text="大型機の撮影待ち", TextWrapping=TextWrapping.Wrap, FontSize=16 };
    internal event Action? WeatherRefresh;
    internal Func<AircraftPreviewChoice[]> OrbitFlightChoices { get; set; } = ()=>[];
    internal event Action<string,AircraftPreview>? AircraftPreviewRequested;
    internal event Action<string,AirportFilmMode>? AirportFilmTestRequested;
    public SettingsWindow(MainViewModel vm){InitializeComponent();DataContext=vm;}

    internal void Configure(AircraftDisplayOptions options,AirportTourSettings tour,HanedaScenerySettings scenery,PlateauLodSettings lod,RenderingSettings rendering,
        Action<string,double,double,double,string> startOrbit,Action stopOrbit,
        FixedCameraTourSettings? fixedTour=null,IReadOnlyList<string>? fixedCameraLabels=null)
    {
        var panel=new StackPanel{Margin=new Thickness(18)};
        int pageIndex=0;
        void Page(string name){
            Tabs.Items.Insert(pageIndex++,new TabItem{Header=name,Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}});
            panel=new StackPanel{Margin=new Thickness(18)};
        }
        void Heading(string title)=>panel.Children.Add(new TextBlock{Style=(Style)FindResource("PanelHeader"),Text=title,FontSize=18,Margin=new Thickness(0,14,0,6)});
        void Field(object source,string key,string title, string? enabledBy=null)
        {
            var bind=new Binding(key){Source=source,Mode=BindingMode.TwoWay,ValidatesOnExceptions=true};
            if (key == nameof(Win_AirMap.Models.AppSettings.NightDistanceDimmingPercent))
                bind.UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged;
            if(source.GetType().GetProperty(key)?.PropertyType==typeof(bool))
            {
                var check=new CheckBox{Content=title,Margin=new Thickness(0,4,0,4)};
                check.SetBinding(CheckBox.IsCheckedProperty,bind);
                panel.Children.Add(check);
            }
            else
            {
                var line=new StackPanel{Orientation=Orientation.Horizontal};
                if (enabledBy != null) line.SetBinding(IsEnabledProperty, new Binding(enabledBy) { Source=source });
                line.Children.Add(new TextBlock{Style=(Style)FindResource("SettingLabel"),Text=title,Width=268,VerticalAlignment=VerticalAlignment.Center});
                if(key is "EsriApiKey" or "CesiumIonToken"){
                    var prop=source.GetType().GetProperty(key)!;
                    var secret=new PasswordBox{Width=340,Margin=new Thickness(2),Password=prop.GetValue(source) as string??""};
                    secret.PasswordChanged+=(_,_)=>prop.SetValue(source,secret.Password);
                    line.Children.Add(secret);panel.Children.Add(line);return;
                }
                var box=new TextBox{Width=340,Margin=new Thickness(2)};
                box.SetBinding(TextBox.TextProperty,bind);
                line.Children.Add(box);
                panel.Children.Add(line);
            }
        }
        Heading("地図・昼夜");
        Heading("地図の切替はメイン画面上部の「地図」から行えます");
        var settings=((MainViewModel)DataContext).Settings;
        Field(settings,"EsriApiKey","Esri API キー");
        Field(settings,"CesiumIonToken","衛星写真（Bing）用 Cesium ion トークン");
        Field(settings,"ImageryVisible","背景地図を表示");
        Field(settings,"TerrainVisible","地形の起伏を表示");
        Field(settings,"EnableWideGsiTerrain","Wide / Detail 国土地理院の標高を使用");
        Field(settings,"EnableAirportGsiTerrain","Airport 国土地理院の標高を使用");
        Field(settings,"TerrainExaggeration","地形の高さ倍率（0.2～5）");
        Field(settings,"AltitudeScale","航空機・航跡の高度倍率（1～20）");
        Field(settings,"SkyColor","空の色（#RRGGBB）");
        Field(settings,"SkyBrightness","空の明るさ・手動（0～2.5）");
        Field(settings,"SkyBrightnessDay","空の明るさ・昼（0～2.5）");
        Field(settings,"SkyBrightnessNight","空の明るさ・夜（0～2.5）");
        Field(settings,"SkyBrightnessAuto","空と地図の明るさを自動調整");
        Field(settings,"NightLightingEnableBit","夜景を有効にする");
        Field(settings,"NightLightingForceNightEnableBit","強制夜間");
        Field(settings,"NightCityLightSpreadPercent","市街地の光の広がり (%)");
        Field(settings,"NightAirportLightSpreadPercent","空港の光の広がり (%)");
        Field(settings,"NightDistanceDimmingPercent","遠景の減光 (%)");
        Field(settings,"NightUnlitDarknessPercent","未照明部分の暗さ (%)");
        Field(settings,"NightCityLightIntensityPercent","市街地の光量 (%)");
        Field(settings,"NightAirportLightIntensityPercent","空港の光量 (%)");
        Heading("夜の星空");
        Field(rendering, nameof(rendering.StarrySkyEnableBit), "夜間に星を表示する");
        const int maxStars = CommonGeoRenderer.FlightStyle.MaximumStarCount;
        var starRow = new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(0,6,0,4) };
        starRow.SetBinding(IsEnabledProperty, new Binding(nameof(rendering.StarrySkyEnableBit)) { Source=rendering });
        starRow.Children.Add(new TextBlock { Style=(Style)FindResource("SettingLabel"), Width=190,
            Text=$"全天の星の数（0～{maxStars}個）" });
        var stars = new Slider { Width=280, Maximum=maxStars, SmallChange=1, LargeChange=250,
            TickFrequency=1, IsSnapToTickEnabled=true, IsMoveToPointEnabled=true };
        stars.SetBinding(Slider.ValueProperty, new Binding(nameof(rendering.StarCount))
            { Source=rendering, Mode=BindingMode.TwoWay, UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged });
        starRow.Children.Add(stars);
        var starInput = new TextBox { Style=(Style)FindResource("SettingBox"), TextAlignment=TextAlignment.Right,
            Margin=new Thickness(8,0,0,0), ToolTip="星の数を入力し、Enterで反映" };
        starInput.SetBinding(TextBox.TextProperty, new Binding(nameof(rendering.StarCount))
            { Source=rendering, Mode=BindingMode.TwoWay, UpdateSourceTrigger=UpdateSourceTrigger.LostFocus });
        starInput.KeyDown += (_,e) => {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            var binding = starInput.GetBindingExpression(TextBox.TextProperty)!;
            binding.UpdateSource();
            binding.UpdateTarget();
            e.Handled = true;
        };
        starRow.Children.Add(starInput);
        panel.Children.Add(starRow);
        panel.Children.Add(new TextBlock { Style=(Style)FindResource("SettingLabel"), TextWrapping=TextWrapping.Wrap,
            Text="明るい星から順に表示します。見える星は地点・日時・方角・雲で変わります。空の明るさが手動で大気散乱がオフの場合も、夜は空を暗くします。" });
        Page("地図・昼夜");
        foreach(var name in new[]{"Wide","Airport"}){
            Heading(name=="Wide"?"Wide / Detail":"Airport");
            Field(settings,name+"MapGain","地図の明るさ・手動／昼（0.3～2.5）");
            Field(settings,name+"MapGainMin","地図の明るさ・夜（0.3～2.5）");
            Field(settings,name+"MapContrast","コントラスト（0.3～2.5）");
            Field(settings,name+"MapSaturation","彩度（0～2.5）");
            Field(settings,name+"MapGamma","ガンマ（0.3～2.5）");
            Field(settings,name+"MapTemperature","色温度・寒色～暖色（−100～100）");
            Field(settings,name+"MapTint","色かぶり・緑～紫（−100～100）");
        }
        Page("色調整");
        Heading("地図と建物（設定を閉じた時に反映）");
        Field(scenery, nameof(scenery.MapQualityEnableBit), "斜め線のギザつき・ちらつきを抑える（全空港・GPU）");
        var qualityLine = new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(20,2,0,8) };
        qualityLine.SetBinding(IsEnabledProperty, new Binding(nameof(scenery.MapQualityEnableBit)) { Source=scenery });
        qualityLine.Children.Add(new TextBlock { Style=(Style)FindResource("SettingLabel"), Text="内部描画倍率（SSAA）", VerticalAlignment=VerticalAlignment.Center, Width=180 });
        var quality = new ComboBox { Style=(Style)FindResource("ReadabilityCombo"), Width=245, SelectedValuePath=nameof(ComboBoxItem.Tag) };
        foreach (int percent in new[] { 100, 125, 150, 200 })
            quality.Items.Add(new ComboBoxItem { Tag=percent, Content=percent == 100 ? "等倍（GPUフィルターのみ）" : $"{percent / 100.0:0.##} 倍" });
        quality.SetBinding(ComboBox.SelectedValueProperty, new Binding(nameof(scenery.SsaaPercent)) { Source=scenery, Mode=BindingMode.TwoWay });
        qualityLine.Children.Add(quality);
        panel.Children.Add(qualityLine);
        Field(scenery, nameof(scenery.HanedaPavementEnableBit), "羽田空港の路面・標識（滑走路、誘導路、駐機場）");
        Field(scenery, nameof(scenery.HanedaDetailEnableBit), "羽田空港の詳細3D（ターミナル、搭乗橋、道路、駐車場）");
        Field(lod,"PlateauLod2EnableBit","PLATEAU LOD2");
        Field(lod,"PlateauLod3EnableBit","PLATEAU LOD3（優先）");
        Field(scenery,"HighResolution3DMapEnableBit","地図の中心部を高精細で描画");
        Field(scenery,"EnableBit","羽田空港・周辺の高精細3Dモデル");
        Field(scenery,"NaritaEnableBit","成田国際空港（RJAA）高精細3D");
        Field(scenery,"KansaiEnableBit","関西国際空港（RJBB）高精細3D");
        Field(scenery,"DoubleHeightEnableBit","建物の高さを2倍にする");
        Field(scenery,"WardCacheEnableBit","羽田周辺① 市街地3Dデコードキャッシュ（60秒）");
        Field(scenery,"WardThrottleEnableBit","羽田周辺② 市街地の地区判定を間引く");
        Field(scenery,"SceneryStaggerEnableBit","羽田周辺③ 市街地の読み込みを分散");
        Field(scenery,"AviationLightBatchEnableBit","羽田周辺④ 航空灯のGPU描画をまとめる");
        Field(scenery,"Lighting","空港建物の発光材質");
        Field(scenery,"Shadows","昼間の空港建物の落ち影");
        Heading("羽田空港と周辺地域");
        Field(scenery,"Terminals","旅客ターミナル");
        Field(scenery,"Towers","管制塔");
        Field(scenery,"Bridges","搭乗橋");
        Field(scenery,"Central","中央地区");
        Field(scenery,"Service","整備地区");
        Field(scenery,"Tanks","タンク");
        Field(scenery,"JonanEnableBit","城南島");
        Field(scenery,"OtaEnableBit","大田区");
        Field(scenery,"ShinagawaEnableBit","品川区");
        Field(scenery,"TokyoEnableBit","東京周辺");
        Field(scenery,"KawasakiEnableBit","川崎周辺");
        Field(scenery,"KisarazuEnableBit","木更津周辺");
        Field(scenery,"AquaLineEnableBit","東京湾アクアライン");
        Page("高精細3D");
        Heading("機体の描画（設定を閉じると反映）");
        Field(rendering, nameof(rendering.AircraftHeadlightsEnableBit), "走行灯・着陸灯と路面への照射");
        Field(rendering, nameof(rendering.AircraftCabinLightsEnableBit), "夜間の客室窓・垂直尾翼の照明");
        Field(rendering, nameof(rendering.AircraftGearEnableBit), "着陸脚・タイヤ・エンジンファン");
        Field(rendering, nameof(rendering.AirlineLiveryEnableBit), "航空会社別の機体塗装");
        Heading("航空機のかすみの距離（全画面共通・すぐに反映）");
        var hazeLabel = (Style)FindResource("SettingLabel");
        panel.Children.Add(new TextBlock { Style=hazeLabel, TextWrapping=TextWrapping.Wrap,
            Text="水平・垂直の強い方を適用します。開始と終了が重なると、もう一方の距離も動きます。" });
        void HazeRow(string key, string label, int min, int max)
        {
            var row = new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(0,6,0,6) };
            row.Children.Add(new TextBlock { Style=hazeLabel, Text=label, Width=190 });
            var slider = new Slider { Width=280, Minimum=min, Maximum=max, SmallChange=1, LargeChange=10,
                TickFrequency=1, IsSnapToTickEnabled=true, IsMoveToPointEnabled=true, ToolTip="左右キーで1 kmずつ調整" };
            slider.SetBinding(Slider.ValueProperty, new Binding(key) { Source=rendering, Mode=BindingMode.TwoWay,
                UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged });
            row.Children.Add(slider);
            var value = new TextBox { Width=72, Margin=new Thickness(6,0,4,0), TextAlignment=TextAlignment.Right,
                ToolTip=$"{min}～{max} km（Enterで反映）" };
            value.SetBinding(TextBox.TextProperty, new Binding(key) { Source=rendering, Mode=BindingMode.TwoWay,
                UpdateSourceTrigger=UpdateSourceTrigger.LostFocus });
            value.KeyDown += (_,e) => {
                if (e.Key != System.Windows.Input.Key.Enter) return;
                var binding = value.GetBindingExpression(TextBox.TextProperty)!;
                binding.UpdateSource();
                binding.UpdateTarget();
                e.Handled = true;
            };
            row.Children.Add(value);
            row.Children.Add(new TextBlock { Style=hazeLabel, Text="km", VerticalAlignment=VerticalAlignment.Center });
            panel.Children.Add(row);
        }
        HazeRow(nameof(rendering.HazeHorizontalStartKm), "水平　かすみ始める距離", 0, RenderingSettings.DistanceLimit-1);
        HazeRow(nameof(rendering.HazeHorizontalEndKm), "水平　消える距離", 1, RenderingSettings.DistanceLimit);
        HazeRow(nameof(rendering.HazeVerticalStartKm), "垂直　かすみ始める距離", 0, RenderingSettings.DistanceLimit-1);
        HazeRow(nameof(rendering.HazeVerticalEndKm), "垂直　消える距離", 1, RenderingSettings.DistanceLimit);
        Heading("地形・建物・地平線のかすみ（全画面共通・すぐに反映）");
        panel.Children.Add(new TextBlock { Style=hazeLabel, TextWrapping=TextWrapping.Wrap,
            Text="カメラからの直線距離で調整します。海岸線と地名ラベルには適用しません。" });
        HazeRow(nameof(rendering.HazeTerrainStartKm), "かすみ始める距離", 0, RenderingSettings.DistanceLimit-1);
        HazeRow(nameof(rendering.HazeTerrainEndKm), "消える距離", 1, RenderingSettings.DistanceLimit);
        Heading("空と誘導路");
        Field(rendering, nameof(rendering.AtmosphereEnableBit), "大気散乱（太陽の位置に合わせてかすみと空の色を変える）");
        Field(rendering, nameof(rendering.TaxiwayLightsEnableBit), "青・緑の誘導路灯をほかの空港灯火と別に調整");
        void TaxiwaySlider(string key, string label, int min, int max)
        {
            var row = new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(20,5,0,5) };
            row.SetBinding(IsEnabledProperty, new Binding(nameof(rendering.TaxiwayLightsEnableBit)) { Source=rendering });
            var style = (Style)FindResource("SettingLabel");
            row.Children.Add(new TextBlock { Text=label, Style=style, Width=160 });
            var slider = new Slider { Width=280, Minimum=min, Maximum=max, IsSnapToTickEnabled=true, TickFrequency=1 };
            slider.SetBinding(Slider.ValueProperty,new Binding(key){ Source=rendering, Mode=BindingMode.TwoWay });
            row.Children.Add(slider);
            var value = new TextBlock { Style=style, Width=64, TextAlignment=TextAlignment.Right };
            value.SetBinding(TextBlock.TextProperty,new Binding(key){ Source=rendering, StringFormat="{0} %" });
            row.Children.Add(value);
            panel.Children.Add(row);
        }
        TaxiwaySlider(nameof(rendering.TaxiwaySpreadPercent), "誘導路灯の広がり", 50, 250);
        TaxiwaySlider(nameof(rendering.TaxiwayDimmingPercent), "誘導路灯の遠景減光", 0, 200);
        Heading("描画と先読みの負荷軽減");
        Field(rendering, nameof(rendering.BuildingCullingEnableBit), "画面外の建物の描画を省く");
        Field(rendering, nameof(rendering.CacheBackgroundEnableBit), "固定視点の背景をGPUに保存して再利用");
        Field(rendering, nameof(rendering.AdaptivePreloadEnableBit), "空港巡回の先読み量をCPU負荷に合わせて調整（地図の先読み時）");
        Page("描画・負荷");
        Heading("Win Hima Air との連携（変更はすぐに反映）");
        WeatherStatus.Style=(Style)FindResource("SettingLabel");
        panel.Children.Add(WeatherStatus);
        var retry = new Button { Content="今すぐ受信", HorizontalAlignment=HorizontalAlignment.Left,
            Padding=new Thickness(12,4,12,4), Margin=new Thickness(0,0,0,8) };
        retry.Click+=(_,_)=>WeatherRefresh?.Invoke();
        panel.Children.Add(retry);
        Field(rendering, nameof(rendering.HimawariCloudsEnableBit), "表示中の地図にひまわりの雲を重ねる");
        var cloudLabel = (Style)FindResource("SettingLabel");
        void PercentRow(string label, string key, string enabled, int min, int max)
        {
            var row = new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(20,8,0,16) };
            row.SetBinding(IsEnabledProperty, new Binding(enabled) { Source=rendering });
            row.Children.Add(new TextBlock { Text=label, Style=cloudLabel, Width=160 });
            var slider = new Slider { Width=280, Minimum=min, Maximum=max, IsSnapToTickEnabled=true, TickFrequency=1 };
            slider.SetBinding(Slider.ValueProperty,new Binding(key){ Source=rendering, Mode=BindingMode.TwoWay });
            row.Children.Add(slider);
            var percent = new TextBlock { Style=cloudLabel, Width=64, TextAlignment=TextAlignment.Right };
            percent.SetBinding(TextBlock.TextProperty,new Binding(key){ Source=rendering, StringFormat="{0} %" });
            row.Children.Add(percent);
            panel.Children.Add(row);
        }
        PercentRow("雲の不透明度", nameof(rendering.HimawariOpacityPercent), nameof(rendering.HimawariCloudsEnableBit), 1, 100);
        Heading("雨と雪（推定）");
        Field(rendering, nameof(rendering.HimawariPrecipitationEnableBit), "地表に雨と雪を表示する");
        void WeatherOption(string key, string label)
        {
            var box = new CheckBox { Content=label, Margin=new Thickness(20,4,0,4) };
            box.SetBinding(CheckBox.IsCheckedProperty, new Binding(key) { Source=rendering, Mode=BindingMode.TwoWay });
            box.SetBinding(IsEnabledProperty, new Binding(nameof(rendering.HimawariPrecipitationEnableBit)) { Source=rendering });
            panel.Children.Add(box);
        }
        WeatherOption(nameof(rendering.HimawariRealisticRainEnableBit), "自然な雨の表現（オフで従来の水色表示）");
        WeatherOption(nameof(rendering.HimawariAnimationEnableBit), "雨の幕と地上付近の雨・雪を動かす");
        PercentRow("雨雪の強さ", nameof(rendering.HimawariWeatherStrengthPercent), nameof(rendering.HimawariPrecipitationEnableBit), 10, 200);
        void Note(string text) => panel.Children.Add(new TextBlock { Style=cloudLabel, Text=text,
            TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,4,0,4) });
        Note("「自然な雨の表現」では、雨の強さに応じて地面が暗くなり、雨の幕や空港の濡れた路面の反射が見えます。雪は白く表示します。");
        Note("同じPCの Win Hima Air で「地図アプリへ雲を配信」をオンにしてください。");
        Note("別PCを使う場合は、配信元で「上の参照先」を選びます。日別ZIPの保存先ではなく、frames と history のあるフォルダーを指定してください。");
        Note("受信済みでも雲が頭上にある場合は「操作 → 地上 2 m から見上げ（+30°）」で確認できます。");
        Note("雨雪には配信元の同時刻の降水データを使います。Win Hima Air の「雨と雪を地図に重ねる（推定）」をオンにして記録してください。");
        Note("雨雪の動きは地上に近づいて横から確認できます。風の記録がないときは風による横流れを止めます。");
        Note("Wide・Detail・Airport の表示範囲に応じて受信します。航空機の過去データを再生中も気象は最新の完成観測です。");
        Page("ひまわり雲");
        ConfigureHimaPinp(panel, settings.HimaPinp, Heading, Note);
        Page("ひまわりPinP");
        Field(options,"ReadableLabelsEnableBit","読みやすいラベル");
        Field(options,"ShowFlightsUnrelatedToJapanEnableBit","日本発着以外の便も表示");
        foreach(var (name,view) in new[]{("Wide",options.Wide),("Airport",options.Airport)})
        {
            Heading(name=="Wide"?"Wide / Detail":"Airport");
            Field(view,"ShowModelsEnableBit","機体");
            Field(view,"GroundShadowsEnableBit","航空機の地上影");
            Field(view,"ShowGroundEnableBit","地上機");
            Field(view,"TypeSpecificModelsEnableBit","機種別モデル");
            Field(view,"HighPrecisionPolygonsEnableBit","高精細航空機ポリゴン");
            Field(view,"ShowLabelsEnableBit","ラベル");
            Field(view,"StableLabelsEnableBit","ラベル位置を安定化");
            Field(view,"ShowTrailsEnableBit","航跡");
            Field(view,"AviationLightsEnableBit","航空灯");
            Field(settings,name+"InfoFontSize","文字サイズ");
            Field(settings,name+"TrailWidthScale","航跡の太さ");
            Field(view,"AltitudeLinesEnableBit","航空機から地上までの高度線");
            Field(settings,name+"AircraftSize","飛行中の機体倍率（0.4～10）");
            Field(settings,name+"GroundAircraftSize","地上の機体倍率（0.4～10）");
            Field(settings,name+"AircraftFarSizePixels","遠方の機体サイズ（8～120 px）");
        }
        Heading("航空機の距離減衰は「描画・負荷」の「航空機のかすみの距離」で調整できます");
        Page("航空機表示");
        ConfigureFlightPrediction(panel, settings, Heading, Note);
        Page("飛行機補間・予測");
        ConfigureLandingPrediction(panel, settings, Heading, Note);
        Page("着陸・滑走予測");
        Heading("巡回の撮影対象");
        Field(tour,"EnableBit","自動巡回を有効にする（次回起動時も適用）");
        var shares = new CameraShares(tour);
        StackPanel WeightedCamera(string enabled, string weight, string label, object? source = null, Panel? destination = null, AirportFilmMode? film = null)
        {
            source ??= tour;
            var row = new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(0,4,0,4) };
            var check = new CheckBox { Content=label, Width=destination == null ? 268 : 180, VerticalAlignment=VerticalAlignment.Center };
            check.SetBinding(CheckBox.IsCheckedProperty, new Binding(enabled) { Source=source, Mode=BindingMode.TwoWay });
            row.Children.Add(check);
            row.Children.Add(new TextBlock { Text="重み", Style=(Style)FindResource("SettingLabel"),
                Width=destination == null ? 48 : 36, VerticalAlignment=VerticalAlignment.Center });
            var picker = new ComboBox { Width=destination == null ? 100 : 78, Style=(Style)FindResource("ReadabilityCombo"),
                ItemsSource=Enumerable.Range(1,AirportTourSettings.MaximumWeight), MaxDropDownHeight=285 };
            picker.SetBinding(IsEnabledProperty, new Binding(enabled) { Source=source });
            picker.SetBinding(ComboBox.SelectedItemProperty, new Binding(weight) { Source=source, Mode=BindingMode.TwoWay });
            row.Children.Add(picker);
            if (source != tour.AirportGroup && source != tour.AircraftGroup)
                shares.Add(row,check,picker,weight,source,film,destination!=null);
            (destination ?? panel).Children.Add(row);
            return row;
        }
        Note("最初に空港か飛行機を選び、次にその中のカメラを選びます。各グループのカメラ数や重みを変えても、ここで指定した比率は変わりません。");
        Button LinkToTab(string title,string tab)
        {
            var open=new Button { Content=title, HorizontalAlignment=HorizontalAlignment.Left };
            open.Click+=(_,_)=>{
                var page=Tabs.Items.OfType<TabItem>().Single(item=>item.Header as string==tab);
                Tabs.SelectedItem=page;
                ((ScrollViewer)page.Content).ScrollToTop();
            };
            return open;
        }
        void Group(AirportFilmOption option, string label, string tab)
        {
            var row=WeightedCamera(nameof(option.EnableBit),nameof(option.Weight),label,option);
            var open=LinkToTab(tab+" の設定へ",tab);
            open.Margin=new Thickness(18,0,0,0);
            row.Children.Add(open);
        }
        Group(tour.AirportGroup,"空港","空港演出");
        Group(tour.AircraftGroup,"飛行機","飛行機 Orbit");
        var ratio=new TextBlock { Style=(Style)FindResource("SettingLabel") };
        panel.Children.Add(ratio);
        void ShowRatio(object? sender, System.ComponentModel.PropertyChangedEventArgs? e)
        {
            int airport=tour.AirportGroup.EnableBit ? tour.AirportGroup.Weight : 0;
            int aircraft=tour.AircraftGroup.EnableBit ? tour.AircraftGroup.Weight : 0;
            int total=airport+aircraft;
            ratio.Text=total==0 ? "撮影対象を選んでください。" :
                $"撮影回数の目標比率　空港 {100d*airport/total:0.#}％　飛行機 {100d*aircraft/total:0.#}％";
        }
        ShowRatio(null,null);
        tour.AirportGroup.PropertyChanged+=ShowRatio;
        tour.AircraftGroup.PropertyChanged+=ShowRatio;
        Closed+=(_,_)=>{
            tour.AirportGroup.PropertyChanged-=ShowRatio;
            tour.AircraftGroup.PropertyChanged-=ShowRatio;
        };
        Note("重みは選ばれる回数の比率です。撮影時間により配信時間の割合は変わります。撮影できないグループは抽選から除きます。");
        Heading("連続撮影の制限と比率補正");
        Field(tour,nameof(tour.TourBalanceEnableBit),"連続撮影の制限と比率補正を有効にする（オフで従来の抽選）");
        var balance = new StackPanel { Margin=new Thickness(20,2,0,0) };
        balance.SetBinding(IsEnabledProperty,new Binding(nameof(tour.TourBalanceEnableBit)) { Source=tour });
        panel.Children.Add(balance);
        var limits = new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(0,4,0,4) };
        balance.Children.Add(limits);
        void Limit(string title,string key)
        {
            limits.Children.Add(new TextBlock { Text=title, Style=(Style)FindResource("SettingLabel"), VerticalAlignment=VerticalAlignment.Center });
            var picker = new ComboBox { Width=88, Style=(Style)FindResource("ReadabilityCombo"),
                ItemsSource=Enumerable.Range(1,AirportTourSettings.MaximumConsecutiveCount), MaxDropDownHeight=285, Margin=new Thickness(8,0,24,0) };
            picker.SetBinding(ComboBox.SelectedItemProperty,new Binding(key) { Source=tour, Mode=BindingMode.TwoWay });
            limits.Children.Add(picker);
        }
        Limit("空港の最大連続回数",nameof(tour.MaxConsecutiveAirports));
        Limit("飛行機の最大連続回数",nameof(tour.MaxConsecutiveAircraft));
        void BalanceOption(string key,string title)
        {
            var check = new CheckBox { Content=title, Margin=new Thickness(0,4,0,4) };
            check.SetBinding(CheckBox.IsCheckedProperty,new Binding(key) { Source=tour, Mode=BindingMode.TwoWay });
            balance.Children.Add(check);
        }
        BalanceOption(nameof(tour.AvoidRepeatedCameraEnableBit),"同じ撮影モードの連続を禁止する（空港への接近・到着後・飛行機）");
        BalanceOption(nameof(tour.CorrectTourRatioEnableBit),"空港と飛行機の撮影回数が目標比率に近づくように抽選を補正する");
        Note("最大連続回数を優先します。どちらも1回なら交互に撮影します。ほかに撮影できる候補がない場合は連続を許可します。");
        Heading("巡回の切り替え");
        Field(tour,"FadeSeconds","フェードアウト／イン（秒）");
        Field(tour,"PreloadEnableBit","次の撮影地点の地図を先読み");
        Field(tour,"FadeOutBeforeCameraChangeEnableBit","フェードアウト完了後にカメラを変更");
        var viewpointChoices=new[]{new {Name="使用しない",Value=""}}.Concat(
            Enumerable.Range(0,30).Select(i=>new {Name=Win_AirMap.Models.ViewpointGrid.GetLabel(i),Value=Win_AirMap.Models.ViewpointGrid.GetLabel(i)})).ToArray();
        foreach(var index in Enumerable.Range(1,5))
        {
            panel.Children.Add(new TextBlock{Text=$"20回に1回表示する視点 {index}"});
            var dropdown=new ComboBox{Width=340,HorizontalAlignment=HorizontalAlignment.Left,ItemsSource=viewpointChoices,DisplayMemberPath="Name",SelectedValuePath="Value"};
            dropdown.SetBinding(ComboBox.SelectedValueProperty,new Binding($"IntermissionViewpoint{index}"){Source=tour,Mode=BindingMode.TwoWay});
            panel.Children.Add(dropdown);
        }
        Heading("保存視点の自動切替");
        Field(settings,"ViewpointPlaybackSeconds","保存視点間の移動時間（秒）");
        Field(settings,"ViewpointPlaybackHoldSeconds","到着後の停止時間（秒）");
        Field(settings,"ViewpointMovePitchDownDeg","移動中に加える俯角（度）");
        Page("視点・空港巡回");

        panel.Children.Add(LinkToTab("← 空港と飛行機の割合に戻る","視点・空港巡回"));
        Heading("空港演出（Wide）");
        Note("主要空港・地方空港ともに、空港への入り方と到着後の動きを別々に抽選します。");
        Field(tour, nameof(tour.AirportFilmPriorityEnableBit), "天候・時間帯・離着陸の状況に合う演出を優先する");
        Field(tour,"StaySeconds","到着後の滞在時間（秒）");
        Field(tour, nameof(tour.AirportFilmApproachSeconds), "接近時間（10～180秒）");
        Field(tour, nameof(tour.AirportFilmSpeed), "カメラの移動速度（0.5～2倍）");
        Note("滑走路着陸アプローチは指定の接近時間で滑走路入口に着き、その3分の1の時間を追加して上昇し、空港の表示位置まで移動します。");
        Note("接近と到着後の演出は、それぞれの所要時間を速度倍率で割って再生します。2倍なら半分の時間です。");
        var testCode = new TextBox { Style=(Style)FindResource("SettingBox"), Width=120,
            CharacterCasing=CharacterCasing.Upper, MaxLength=4, VerticalContentAlignment=VerticalAlignment.Center };
        panel.Children.Add(new StackPanel
        {
            Orientation=Orientation.Horizontal,
            Children = { new TextBlock { Style=(Style)FindResource("SettingLabel"),
                Text="テスト空港（空欄で現在の空港）", Width=268 }, testCode }
        });
        Note("空港コード例　羽田 RJTT、関西 RJBB。各行の「テスト」を押すと設定を閉じ、抽選せずにその演出を確認できます。");
        void FilmRow(AirportFilmMode mode, string label)
        {
            var option = tour.Film(mode);
            var row = WeightedCamera(nameof(option.EnableBit), nameof(option.Weight), label, option, film:mode);
            var test = new Button { Content="テスト", Tag=mode, ToolTip=label + "をテスト", Margin=new Thickness(18,0,0,0) };
            test.Click += (_,_) =>
            {
                string code = testCode.Text.Trim().ToUpperInvariant();
                if (IsVisible) Close();
                AirportFilmTestRequested?.Invoke(code, mode);
            };
            row.Children.Add(test);
        }
        Heading("空港への接近");
        Note("自動巡回で地方空港の対象機が3機以下のときは、接近演出を省き、到着位置から撮影を開始します。");
        Field(tour, nameof(tour.AirportApproachEnableBit), "接近を有効にする（オフで空港を直接表示）");
        Note("重みの右は各抽選枠内の基準選択率です。天候・時間帯による優先や、対象がないカメラの除外で実際の割合は変わります。");
        FilmRow(AirportFilmMode.Direct, "直接表示");
        FilmRow(AirportFilmMode.Overhead, "上空から接近");
        WeightedCamera(nameof(tour.AirportCinematicApproachEnableBit), nameof(tour.AirportFilmApproachWeight), "演出付きの接近（9種類の抽選枠）");
        Note("以下の9種類は「演出付きの接近」が選ばれた場合の内訳です。");
        FilmRow(AirportFilmMode.Horizontal, "水平アプローチ");
        FilmRow(AirportFilmMode.Landing, "滑走路着陸アプローチ");
        FilmRow(AirportFilmMode.Slide, "横方向スライド");
        FilmRow(AirportFilmMode.Spiral, "螺旋降下Orbit");
        FilmRow(AirportFilmMode.Horizon, "地平線から出現");
        FilmRow(AirportFilmMode.Sea, "海上から接近");
        FilmRow(AirportFilmMode.Cloud, "雲を抜けて接近");
        FilmRow(AirportFilmMode.City, "都市上空から接近");
        FilmRow(AirportFilmMode.Bank, "バンク旋回進入");
        Heading("到着後のカメラ");
        Note("空港の固定表示・旋回と、以下の8種類の演出を同じ重みの基準で抽選します。条件に合う演出を優先する設定は上で変更できます。");
        WeightedCamera(nameof(tour.FixedAirportEnableBit), nameof(tour.FixedAirportWeight), "空港の固定表示");
        WeightedCamera(nameof(tour.AirportOrbitEnableBit), nameof(tour.AirportOrbitWeight), "空港の周りを旋回");
        Field(tour,"AirportOrbitSpeedDegPerSecond","空港の旋回速度（度／秒）");
        Field(tour, nameof(tour.AirportCinematicStayEnableBit), "以下の8種類の演出を抽選に含める");
        Note("管制塔風カメラには離着陸中の機体、離陸機追尾には離陸中の機体が必要です。");
        FilmRow(AirportFilmMode.RunwayAlong, "滑走路沿いの移動");
        FilmRow(AirportFilmMode.RunwayAcross, "滑走路横断");
        FilmRow(AirportFilmMode.Terminal, "ターミナル巡回");
        FilmRow(AirportFilmMode.LowOrbit, "低空Orbit");
        FilmRow(AirportFilmMode.WaveOrbit, "上下Orbit");
        FilmRow(AirportFilmMode.Tower, "管制塔風カメラ");
        FilmRow(AirportFilmMode.Departure, "離陸機追尾");
        FilmRow(AirportFilmMode.PullAway, "引き離し撮影");
        Heading("空港の巡回条件と基本視点");
        Field(tour,"MinimumPitchDeg","最小俯角（度）");
        Field(tour,"MaximumPitchDeg","最大俯角（度）");
        Field(tour,"MinimumCameraDistanceMeters","最小距離（m）");
        Field(tour,"MaximumCameraDistanceMeters","最大距離（m）");
        Field(tour,"AirportCodes","巡回空港（指定順・空欄で全国）");
        Field(tour,"PrioritizeTraffic","表示回数・未表示時間・航空機の動きを優先");
        Field(tour,"MajorAirportPriorityEnableBit","主要空港を優先");
        Field(tour,"MajorAirportPriorityRegionalInterval","地方空港を挟む間隔（回）");
        Heading("主要空港の視点");
        panel.Children.Add(new TextBlock { Style=(Style)FindResource("SettingLabel"), TextWrapping=TextWrapping.Wrap,
            Text="有効な視点が同じ重みなら従来の順番で表示します。重みに差を付けると、主要空港の視点枠で抽選します。" });
        WeightedCamera(nameof(tour.MajorAirportOverviewEnableBit), nameof(tour.MajorAirportOverviewWeight), "主要空港の全景");
        WeightedCamera(nameof(tour.MajorAirportStandardViewEnableBit), nameof(tour.MajorAirportStandardViewWeight), "主要空港の標準視点");
        WeightedCamera(nameof(tour.MajorAirportZoomEnableBit), nameof(tour.MajorAirportZoomWeight), "主要空港の拡大視点");
        Field(tour,"MajorAirportOverviewHeightMeters","主要空港の全景高度（m）");
        Field(tour,"MajorAirportOverviewDistanceMeters","主要空港の全景距離（m）");
        Field(tour,"MajorAirportZoomMinimumPitchDeg","主要空港ズームの俯角下限");
        Field(tour,"MajorAirportZoomMaximumPitchDeg","主要空港ズームの俯角上限");
        Field(tour,"MajorAirportZoomMinimumCameraDistanceMeters","主要空港ズームの距離下限");
        Field(tour,"MajorAirportZoomMaximumCameraDistanceMeters","主要空港ズームの距離上限");
        Page("空港演出");
        Heading("固定カメラ巡回（Wide）");
        AddFixedCameraControls(panel, fixedTour ?? new(), fixedCameraLabels ?? []);
        Page("固定カメラ巡回");
        Heading("Win Hima Air の地名表示（全国220地点）");
        Field(settings,"EnableGeographicLabels","俯瞰で地名を表示");
        Field(settings,"GroundMapLabelsEnableBit","水平・地上視点で地名を表示");
        Field(settings,"FineMapLabelsEnableBit","駅・川・名所・町名の詳細地名を追加");
        void SliderField(string key,string label,double min,double max)
        {
            var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,5,0,5)};
            row.Children.Add(new TextBlock{Text=label,Width=268,TextWrapping=TextWrapping.Wrap});
            var slider=new Slider{Width=280,Minimum=min,Maximum=max,TickFrequency=1,IsSnapToTickEnabled=true,AutoToolTipPlacement=System.Windows.Controls.Primitives.AutoToolTipPlacement.TopLeft};
            slider.SetBinding(Slider.ValueProperty,new Binding(key){Source=settings,Mode=BindingMode.TwoWay});
            row.Children.Add(slider);
            var value=new TextBlock{Width=52,TextAlignment=TextAlignment.Right};
            value.SetBinding(TextBlock.TextProperty,new Binding("Value"){Source=slider,StringFormat="F0"});
            row.Children.Add(value);panel.Children.Add(row);
        }
        SliderField("GeographicLabelFontSize","基準文字サイズ（都市名はズーム連動）",4,40);
        SliderField("FineMapLabelCount","画面内の最大表示数（10～1000）",10,1000);
        SliderField("FineMapLabelsUpdateIntervalSeconds","カメラ移動時の更新間隔（1～120秒）",1,120);
        Page("地名");
        panel.Children.Add(LinkToTab("← 空港と飛行機の割合に戻る","視点・空港巡回"));
        OrbitModeStatus.Style=(Style)FindResource("PanelHeader");
        panel.Children.Add(OrbitModeStatus);
        Heading("飛行機の自動選択");
        Field(tour, nameof(tour.AircraftJapanLandEnableBit), "日本の陸地・離島とその周辺を飛ぶ機体だけを選択する");
        Field(tour, nameof(tour.AircraftOffshoreKm), "海岸からの距離（0～50 km）", nameof(tour.AircraftJapanLandEnableBit));
        Note("0 kmで地図上の陸地のみ、初期値は海岸から20 kmまでです。地図の機体表示や便名指定、追尾中の機体には影響しません。");
        Field(tour, nameof(tour.SpecialFlightSelectionEnableBit), "注目フライトを優先して選択する（初期値 OFF）");
        Note("目的地変更（ダイバート）、引き返し、着陸のやり直し、上空待機（楕円旋回を含む）が対象です。注目機と通常巡回の両方を選べるときは、次の撮影をそれぞれ50％で抽選します。右上に状況を表示し、ひまわりPinPがオンの場合は右下に長時間の軌跡を赤い線で表示します。");
        Heading("飛行機のカメラの重み");
        Note("「視点・空港巡回」で飛行機が選ばれたとき、有効で撮影できるカメラを重みに応じて選びます。通常の自動選択では、離着陸機 Orbit 以外は飛行中の大型機が対象です。朝日・夕日追尾は日の出・日没の前後30分が対象です。");
        panel.Children.Add(shares.PeriodPicker());
        var bulk=new StackPanel { Orientation=Orientation.Horizontal };
        foreach (bool enabled in new[]{true,false})
        {
            var button=new Button { Content=enabled ? "全カメラを選択" : "全カメラの選択を解除",
                Margin=new Thickness(0,4,8,4), ToolTip="飛行機の20項目が対象です。重みの値は保持します。" };
            button.Click+=(_,_)=>{
                tour.AircraftOrbitEnableBit=enabled;
                tour.NormalOrbit.EnableBit=tour.FixedFollow.EnableBit=enabled;
                tour.Sunrise.EnableBit=tour.Sunset.EnableBit=enabled;
                foreach(var kind in Enum.GetValues<AircraftShotKind>()) tour.Shot(kind).EnableBit=enabled;
            };
            bulk.Children.Add(button);
        }
        panel.Children.Add(bulk);
        var aircraftWeights=new System.Windows.Controls.Primitives.UniformGrid { Columns=2 };
        panel.Children.Add(aircraftWeights);
        void FlightWeight(AirportFilmOption option,string label) =>
            WeightedCamera(nameof(option.EnableBit),nameof(option.Weight),label,option,aircraftWeights);
        WeightedCamera(nameof(tour.AircraftOrbitEnableBit),nameof(tour.AircraftOrbitWeight),"離着陸機 Orbit",tour,aircraftWeights);
        FlightWeight(tour.NormalOrbit,"通常旋回");
        FlightWeight(tour.FixedFollow,"固定追尾");
        FlightWeight(tour.Sunrise,"朝日追尾");
        FlightWeight(tour.Sunset,"夕日追尾");
        foreach(var kind in Enum.GetValues<AircraftShotKind>())
            FlightWeight(tour.Shot(kind),GeoPreview.ShotName(kind));
        void OrbitNote(string text) => panel.Children.Add(new TextBlock {
            Style=(Style)FindResource("SettingLabel"),TextWrapping=TextWrapping.Wrap,Text=text,Margin=new Thickness(0,3,0,6) });
        Heading("大型機の撮影時間");
        OrbitNote("空港巡回で選ばれた大型機と、下の「上空から大型機を追尾」「大型機の朝日・夕日テスト」に適用します。変更は次の撮影から反映されます。撮影全体の長さは接近時間と接近後の時間の合計です。");
        void Seconds(string key, string title, string range)
        {
            var row=new StackPanel { Orientation=Orientation.Horizontal };
            row.Children.Add(new TextBlock { Style=(Style)FindResource("SettingLabel"), Text=title, Width=230 });
            var box=new TextBox { Style=(Style)FindResource("SettingBox"), Width=96 };
            var binding=box.SetBinding(TextBox.TextProperty,new Binding(key) {
                Source=tour, Mode=BindingMode.TwoWay, UpdateSourceTrigger=UpdateSourceTrigger.Explicit });
            void Commit()
            {
                binding.UpdateSource();
                binding.UpdateTarget();
            }
            box.LostFocus+=(_,_)=>Commit();
            box.KeyDown+=(_,e)=>{
                if(e.Key!=System.Windows.Input.Key.Enter)return;
                Commit();
                e.Handled=true;
            };
            Closing+=(_,_)=>{if(box.IsFocused)Commit();};
            row.Children.Add(box);
            row.Children.Add(new TextBlock { Style=(Style)FindResource("SettingLabel"), Text=range, Margin=new Thickness(12,0,0,0) });
            panel.Children.Add(row);
        }
        Seconds(nameof(tour.LargeAircraftApproachSeconds),"接近（通常旋回）","3～60秒");
        Seconds(nameof(tour.LargeAircraftFollowApproachSeconds),"接近（その他の大型機演出）","3～180秒");
        Seconds(nameof(tour.LargeAircraftOrbitSeconds),"接近後の通常旋回","1～3600秒　0で自動");
        Seconds(nameof(tour.LargeAircraftFixedSeconds),"接近後の固定追尾","1～3600秒");
        Seconds(nameof(tour.LargeAircraftShotSeconds),"接近後の立体旋回・特殊撮影","1～3600秒　0で自動");
        Seconds(nameof(tour.LargeAircraftSolarSeconds),"接近後の朝日・夕日追尾","1～3600秒");
        OrbitNote("通常旋回を自動にすると、接近後に120秒旋回し、撮影全体が空港の滞在時間より短い場合はその時間まで延長します。立体旋回・特殊撮影の自動設定では、演出に応じて接近後に90秒・150秒・180秒のいずれかで撮影します。");
        Heading("旋回速度と距離");
        OrbitNote("大型機への接近は、撮影ごとに開始距離を抽選します。接近時間は同じなので、近くから始まるほどゆっくりズームします。旋回中に離れる距離も往復ごとに変わります。");
        Field(tour,"AircraftOrbitSpeedDegPerSecond","離着陸機の旋回速度（度／秒）");
        Field(tour,nameof(tour.LargeAircraftOrbitDistanceMeters),"側面到達時の距離（6,000～50,000 m）");
        Field(tour,nameof(tour.LargeAircraftOrbitSpeedDegPerSecond),"大型機の旋回速度（0.5～15度／秒）");
        Heading("大型機の飛行機雲と揺れ");
        Field(tour,nameof(tour.LargeAircraftContrailEnableBit),"大型機のエンジン後方に飛行機雲を表示（濃さはランダム）");
        Field(tour,nameof(tour.LargeAircraftContrailPercent),"飛行機雲の発生確率（0～100％）");
        Field(tour,nameof(tour.LargeAircraftContrailAltitudeFt),"飛行機雲の最低高度（0～60,000 ft）");
        Field(tour,nameof(tour.LargeAircraftSwayEnableBit),"追尾中の大型機をわずかに左右に揺らす");
        Heading("手動追尾・テスト（Wide）");

        panel.Children.Add(new TextBlock{Style=(Style)FindResource("SettingLabel"),Text="便名・機体名（選択または手入力）"});
        var targetRow=new StackPanel{Orientation=Orientation.Horizontal};
        var targetBox=new ComboBox{Style=(Style)FindResource("ReadabilityCombo"),Width=340,
            IsEditable=true,IsTextSearchEnabled=false,MaxDropDownHeight=320};
        var refreshFlights=new Button{Content="更新",Margin=new Thickness(8,0,8,0)};
        var flightCount=new TextBlock{Style=(Style)FindResource("SettingLabel")};
        targetRow.Children.Add(targetBox);
        targetRow.Children.Add(refreshFlights);
        targetRow.Children.Add(flightCount);
        panel.Children.Add(targetRow);
        AircraftPreviewChoice? missing=null;
        AircraftPreviewChoice? SelectedFlight()
        {
            if(targetBox.SelectedItem is AircraftPreviewChoice item && targetBox.Text==item.Label)return item;
            return missing!=null && targetBox.Text==missing.Label+"（対象外）" ? missing : null;
        }
        string OrbitTarget() => SelectedFlight()?.Key ?? targetBox.Text;
        void RefreshFlights()
        {
            var selected=SelectedFlight();
            string text=targetBox.Text;
            var choices=OrbitFlightChoices();
            targetBox.ItemsSource=choices;
            var retained=selected==null ? null : choices.FirstOrDefault(c=>c.Key==selected.Key);
            targetBox.SelectedItem=retained;
            // Keep a missing target explicit. A blank field would start a different aircraft.
            missing=retained==null ? selected : null;
            targetBox.Text=missing!=null ? missing.Label+"（対象外）" : retained?.Label ?? text;
            flightCount.Text=$"飛行中の大型機 {choices.Length}機";
        }
        targetBox.Loaded+=(_,_)=>{if(targetBox.ItemsSource==null)RefreshFlights();};
        refreshFlights.Click+=(_,_)=>RefreshFlights();
        var distanceBox=new TextBox{Text="2500",Width=340,HorizontalAlignment=HorizontalAlignment.Left};
        var pitchBox=new TextBox{Text="18",Width=340,HorizontalAlignment=HorizontalAlignment.Left};
        var speedBox=new TextBox{Text=settings.ManualAircraftOrbitSpeedDegPerSecond.ToString(),Width=340,HorizontalAlignment=HorizontalAlignment.Left};
        foreach(var (label,box) in new[]{("距離（m）",distanceBox),("俯角（°）",pitchBox),("最大旋回速度（°/秒）",speedBox)})
        { panel.Children.Add(new TextBlock{Style=(Style)FindResource("SettingLabel"),Text=label});panel.Children.Add(box); }
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,8,0,0)};
        foreach(var type in new[]{"開始・適用","朝日","夕日","通常旋回","Stop"})
        {
            var button=new Button{Content=type,Margin=new Thickness(2),Padding=new Thickness(8,4,8,4)};
            button.Click+=(_,_)=> {
                if(type=="Stop"){stopOrbit();return;}
                if(!double.TryParse(distanceBox.Text,out var d)||!double.TryParse(pitchBox.Text,out var p)||!double.TryParse(speedBox.Text,out var speed)
                   ||d<100||d>20000||p<0||p>75||speed<.5||speed>60)
                {MessageBox.Show(this,"距離100～20000m、俯角0～75°、速度0.5～60°/秒を指定してください。");return;}
                settings.ManualAircraftOrbitSpeedDegPerSecond=speed;
                startOrbit(OrbitTarget(),d,p,speed,type);
            };
            buttons.Children.Add(button);
        }
        panel.Children.Add(buttons);
        Heading("上空から大型機を追尾");
        OrbitNote("「更新」で候補を取得し、便名を選択してください。登録番号の手入力もできます。空欄なら飛行中の大型機を自動選択します。ボタンを押すと Wide で1回再生し、終了後は元の表示や巡回に戻ります。途中で止めるには Stop を押してください。");
        OrbitNote("側面 Orbit は通常旋回の設定を使います。固定追尾は9方向から1つを選びます。各演出の時間は上の「大型機の撮影時間」で設定できます。");
        Button PreviewButton(string label, AircraftPreview preview)
        {
            var button=new Button { Content=label, Margin=new Thickness(2), Padding=new Thickness(6,3,6,3) };
            button.Click+=(_,_)=>AircraftPreviewRequested?.Invoke(OrbitTarget(),preview);
            return button;
        }
        var shots=new System.Windows.Controls.Primitives.UniformGrid { Columns=3 };
        shots.Children.Add(PreviewButton("側面 Orbit（接近・離脱）",new(AircraftPreviewMode.Orbit)));
        shots.Children.Add(PreviewButton("固定追尾（9方向）",new(AircraftPreviewMode.Fixed)));
        shots.Children.Add(PreviewButton("おまかせ（下の15種類）",new(AircraftPreviewMode.Cinematic)));
        void Camera(string label, AircraftShotKind kind) =>
            shots.Children.Add(PreviewButton(label,new(AircraftPreviewMode.Cinematic,kind)));
        foreach(var kind in Enum.GetValues<AircraftShotKind>()) Camera(GeoPreview.ShotName(kind),kind);
        panel.Children.Add(shots);
        Heading("大型機の朝日・夕日テスト");
        OrbitNote("朝日・夕日とも、現在の太陽の方角へカメラを向けます。データ再生中は再生日時に従います。時間帯や大気散乱の設定によって太陽が見えないことがあります。");
        var tests=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,8,0,0)};
        tests.Children.Add(PreviewButton("朝日テスト",new(AircraftPreviewMode.Sunrise)));
        tests.Children.Add(PreviewButton("夕日テスト",new(AircraftPreviewMode.Sunset)));
        panel.Children.Add(tests);
        Page("飛行機 Orbit");
        shares.Refresh();
        tour.PropertyChanged+=shares.TourChanged;
        Closed+=(_,_)=>tour.PropertyChanged-=shares.TourChanged;
        Tabs.SelectedIndex=0;
    }
}
