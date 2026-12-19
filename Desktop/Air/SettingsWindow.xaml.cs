using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Win_JapanMap;
using Win_JapanMap.Aircraft;
using Win_JapanMap.Settings;
using Win_AirMap.ViewModels;
namespace Win_AirMap;

public partial class SettingsWindow : Window
{
    public SettingsWindow(MainViewModel vm){InitializeComponent();DataContext=vm;}

    internal void Configure(AircraftDisplayOptions options,AirportTourSettings tour,HanedaScenerySettings scenery)
    {
        var panel=new StackPanel{Margin=new Thickness(18)};
        int pageIndex=0;
        void Page(string name){
            Tabs.Items.Insert(pageIndex++,new TabItem{Header=name,Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}});
            panel=new StackPanel{Margin=new Thickness(18)};
        }
        void Heading(string title)=>panel.Children.Add(new TextBlock{Style=(Style)FindResource("PanelHeader"),Text=title,FontSize=18,Margin=new Thickness(0,14,0,6)});
        void Field(object source,string key,string title)
        {
            var bind=new Binding(key){Source=source,Mode=BindingMode.TwoWay,ValidatesOnExceptions=true};
            if(source.GetType().GetProperty(key)?.PropertyType==typeof(bool))
            {
                var check=new CheckBox{Content=title,Margin=new Thickness(0,4,0,4)};
                check.SetBinding(CheckBox.IsCheckedProperty,bind);
                panel.Children.Add(check);
            }
            else
            {
                var line=new StackPanel{Orientation=Orientation.Horizontal};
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
        Field(scenery,"HighResolution3DMapEnableBit","地図の中心部を高精細で描画");
        Field(scenery,"EnableBit","空港・湾岸・市街地の3Dモデル");
        Field(scenery,"NaritaEnableBit","成田国際空港（RJAA）高精細3D");
        Field(scenery,"KansaiEnableBit","関西国際空港（RJBB）高精細3D");
        Field(scenery,"DoubleHeightEnableBit","建物の高さを2倍にする");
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
        Field(options,"ReadableLabelsEnableBit","読みやすいラベル");
        Field(options,"ShowFlightsUnrelatedToJapanEnableBit","日本発着以外の便も表示");
        foreach(var (name,view) in new[]{("Wide",options.Wide),("Airport",options.Airport)})
        {
            Heading(name=="Wide"?"Wide / Detail":"Airport");
            Field(view,"ShowModelsEnableBit","機体");
            Field(view,"ShowGroundEnableBit","地上機");
            Field(view,"TypeSpecificModelsEnableBit","機種別モデル");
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
        Page("航空機表示");
        Heading("視点の自動切替");
        Field(settings,"ViewpointPlaybackSeconds","保存視点間の移動時間（秒）");
        Field(settings,"ViewpointPlaybackHoldSeconds","到着後の停止時間（秒）");
        Field(settings,"ViewpointMovePitchDownDeg","移動中に加える俯角（度）");
        Field(tour,"EnableBit","空港巡回を有効にする（次回起動時も適用）");
        Field(tour,"AirportOrbitEnableBit","空港の周りを旋回");
        Field(tour,"AirportOrbitSpeedDegPerSecond","旋回速度（度／秒）");
        Field(tour,"MinimumPitchDeg","最小俯角（度）");
        Field(tour,"MaximumPitchDeg","最大俯角（度）");
        Field(tour,"MinimumCameraDistanceMeters","最小距離（m）");
        Field(tour,"MaximumCameraDistanceMeters","最大距離（m）");
        Field(tour,"FixedAirportEnableBit","空港を指定");
        Field(tour,"AirportCodes","巡回順（RJTT,RJAA,RJBB）");
        Field(tour,"StaySeconds","滞在時間（秒）");
        Field(tour,"PrioritizeTraffic","航空機の多い空港を優先");
        Field(tour,"MajorAirportPriorityEnableBit","主要空港を優先");
        Field(tour,"MajorAirportPriorityRegionalInterval","地方空港を挟む間隔（回）");
        Field(tour,"MajorAirportOverviewEnableBit","主要空港の全景");
        Field(tour,"MajorAirportStandardViewEnableBit","主要空港の標準視点");
        Field(tour,"MajorAirportZoomEnableBit","主要空港の拡大視点");
        Page("視点・空港巡回");
        Tabs.SelectedIndex=0;
    }
}
