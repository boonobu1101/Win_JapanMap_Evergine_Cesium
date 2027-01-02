using System.IO;
using System.Windows.Controls;
using Win_AirMap;
using Win_AirMap.Models;
using Win_JapanMap;
using Win_JapanMap.Services;
using Win_JapanMap.Settings;

internal static partial class Program
{
    private static void TestAircraftLandSelection(SettingsWindow window, AirportTourSettings tour, string directory)
    {
        var tab = window.Tabs.Items.OfType<TabItem>().Single(t => t.Header as string == "飛行機 Orbit");
        var panel = (StackPanel)((ScrollViewer)tab.Content).Content;
        var toggle = panel.Children.OfType<CheckBox>().Single(c =>
            c.GetBindingExpression(CheckBox.IsCheckedProperty)?.ParentBinding.Path.Path == nameof(tour.AircraftJapanLandEnableBit));
        var box = panel.Children.OfType<StackPanel>().SelectMany(p => p.Children.OfType<TextBox>()).Single(b =>
            b.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == nameof(tour.AircraftOffshoreKm));
        Check(toggle.IsChecked == true && tour.AircraftLandLimitKm == 20 && box.IsEnabled, "Land filter defaults on");
        toggle.SetCurrentValue(CheckBox.IsCheckedProperty, false);
        Check(tour.AircraftLandLimitKm == null && !box.IsEnabled, "Land switch off");
        toggle.SetCurrentValue(CheckBox.IsCheckedProperty, true);
        Check(box.IsEnabled && tour.AircraftLandLimitKm == 20, "Land switch binding");
        box.SetCurrentValue(TextBox.TextProperty,"12");
        box.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
        string path = Path.Combine(directory,"tour-land.json");
        tour.Save(path);
        var saved = AirportTourSettings.Load(path);
        Check(saved.AircraftLandLimitKm == 12, "Coast range persisted");
        saved.AircraftOffshoreKm = 200;
        Check(saved.AircraftLandLimitKm == 50,"Upper bound");
        saved.AircraftOffshoreKm = -3;
        Check(saved.AircraftLandLimitKm == 0,"Lower bound");
        File.WriteAllText(path,"{}");
        Check(AirportTourSettings.Load(path).AircraftLandLimitKm == 20, "Legacy profiles default to Japan and 20 km");
        tour.AircraftOffshoreKm = 20;

        foreach (var (label,lat,lon) in new[] {
            ("Tokyo",35.68,139.72), ("Hokkaido",43.1,142.3), ("Shikoku",33.75,133.5),
            ("Kyushu",32.95,130.95), ("Okinawa",26.5,127.95), ("Tsushima",34.2,129.3),
            ("Miyako",24.75,125.3), ("Chichijima",27.08,142.2), ("Minamitorishima",24.29,153.98) })
            Check(JapanOutline.IsNearLand(lat,lon,0),"Mainland / island "+label);
        Check(!JapanOutline.IsNearLand(35,148,50) && !JapanOutline.IsNearLand(33.49,126.49,50)
            && !JapanOutline.IsNearLand(double.NaN,139,20), "Offshore and foreign exclusions");
        foreach (var airport in AirportTourPlanner.Airports)
            Check(JapanOutline.IsNearLand(airport.Latitude, airport.Longitude, 20), "Default range includes "+airport.Code);

        static RenderedAircraft Plane(string key, double lat, double lon) => new()
        {
            Key=key, Flight=key, TypeCode="B788", Lat=lat, Lon=lon,
            GroundSpeedKt=190, TrackDeg=90, AltitudeFt=1000, DestinationAirportCode="HND",
            DisplayState=AircraftDisplayState.FinalApproach
        };
        var sea=Plane("ANA101",35,148);
        var island=Plane("ANA102",27.08,142.2);
        var bay=Plane("ANA103",35.47,139.82);
        Check(!JapanOutline.Allows(bay,0) && JapanOutline.Allows(bay,20),"Tokyo Bay coast margin");
        var rng=new Random(118);
        Check(LargeAircraftSelector.Select([sea,island],120,island.Key,rng,tour.AircraftLandLimitKm)==island &&
            LargeAircraftSelector.Select([sea],120,null,rng,tour.AircraftLandLimitKm)==null,
            "Japan-bound flight offshore cannot bypass selection");
        Check(GeoPreview.FindPreviewTarget([sea],"",120,20).Plane==null &&
            GeoPreview.FindPreviewTarget([sea],sea.Key,120,20).Plane==sea, "Explicit manual target preserved");
        Check(AirportTourVisitCamera.FindOrbitTargets([bay],true,120,true,offshoreKm:0).Count==0 &&
            AirportTourVisitCamera.FindOrbitTargets([bay],true,120,true,offshoreKm:20).ContainsKey("RJTT") &&
            AirportTourVisitCamera.AtAirport("RJTT",[bay],true,120,true,0).Arrival==null &&
            AirportTourVisitCamera.AtAirport("RJTT",[bay],true,120,true,20).Arrival==bay, "Local orbit selection and recheck");
        toggle.SetCurrentValue(CheckBox.IsCheckedProperty,false);
        Check(LargeAircraftSelector.Select([sea],120,null,rng,tour.AircraftLandLimitKm)==sea,
            "Disabled selection permits offshore candidates");
        tour.Save(path);
        Check(AirportTourSettings.Load(path).AircraftLandLimitKm == null, "Explicit OFF survives reload");
        toggle.SetCurrentValue(CheckBox.IsCheckedProperty, true);
        Console.WriteLine($"PASS Japan land picker incl. islands, Tokyo Bay, overseas, manual override, UI, {AirportTourPlanner.Airports.Count} airports");
    }
}
