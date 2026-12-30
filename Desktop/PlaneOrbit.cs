using CommonGeoRenderer;
using Win_AirMap.Models;
using Win_JapanMap.Services;
using System.Windows;

namespace Win_JapanMap;

internal sealed partial class GeoPreview
{
    private string? orbitKey;
    private double orbitDistance,orbitPitch,orbitRate,orbitStarted;
    private string orbitMode="通常旋回";
    private bool automaticOrbit;
    private int planeTourCount;
    private bool resumeAirportTour;
    private IReadOnlyDictionary<string,RenderedAircraft> GetOrbitTargets()
        => tour.AircraftOrbitEnableBit
            ? AirportTourVisitCamera.FindOrbitTargets(latest,options.Wide.ShowGroundEnableBit,vm.Settings.MaxAgeSeconds,
                options.ShowFlightsUnrelatedToJapanEnableBit,preferDeparture:(planeTourCount+1)%10==0)
            : new Dictionary<string,RenderedAircraft>();
    private void StopManualPlaneOrbit()
    {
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
        static string Normalize(string value)=>string.Concat(value.Where(c=>!char.IsWhiteSpace(c)&&c!='-')).ToUpperInvariant();
        target=Normalize(target);
        var candidates=latest.Where(a=>!a.IsGround && a.AgeSeconds<=vm.Settings.MaxAgeSeconds && target.Length>0
            && new[]{a.Key,a.Flight,a.ScheduleFlightNumber,a.Reg,a.ICAO}.Any(s=>Normalize(s)==target)).Take(2).ToArray();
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
        StartPlaneOrbit(aircraft.Key,distance,pitch,speed,mode,false);
    }

    private void StartPlaneOrbit(string key,double distance,double pitch,double rate,string mode,bool automatic)
    {
        orbitKey=key;orbitDistance=distance;orbitPitch=pitch;orbitRate=rate;orbitMode=mode;automaticOrbit=automatic;orbitStarted=GeoPane.Now;
        wide.Orbit=false;
        var aircraft=latest.FirstOrDefault(a=>a.Key==key);
        wide.BeginFlightOrbit(aircraft?.TrackDeg??0);
    }

    private void StopPlaneOrbit()
    {
        orbitKey=null;
        wide.EndFlightOrbit();
    }

    private void TickPlaneOrbit(double now, double delta)
    {
        if(orbitKey==null || !wide.IsVisible)return;
        if(automaticOrbit && !tour.EnableBit){StopPlaneOrbit();return;}
        var a=latest.FirstOrDefault(x=>x.Key==orbitKey);
        if(a==null || a.AgeSeconds>vm.Settings.MaxAgeSeconds)return;
        wide.TrackFlight(a,orbitDistance,orbitPitch,orbitRate,delta,now-orbitStarted,orbitMode,automaticOrbit,now);
    }
}

internal sealed partial class GeoPane
{
    private double lastFlightTerrain=-10;
    private DateTimeOffset? realSolarTime,orbitSolarTime;
    private double solarLat,solarLon,solarElevation;
    private string? solarMode;
    internal void BeginFlightOrbit(double track) { ground=default; yaw=-(float)(track*Math.PI/180); Subscribe(); }
    internal void EndFlightOrbit()
    {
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
    internal void TrackFlight(RenderedAircraft aircraft,double distance,double pitch,double rate,double delta,double elapsed,string mode,bool automatic,double now)
    {
        var sample=renderer.SampleAircraft(aircraft.Key,now);
        double lat=sample?.Latitude??aircraft.Lat,lon=sample?.Longitude??aircraft.Lon;
        double altitude=sample?.HeightMetres??(aircraft.AltitudeFt??0)*.3048;
        if(aircraft.IsGround)altitude=(aircraft.RunwaySurfaceAltitudeFt??aircraft.AltitudeFt??0)*.3048;
        renderer.FocusHeight=(float)Math.Max(0,altitude*(aircraft.IsGround?renderer.Style.TerrainScale:renderer.Style.AltitudeScale));
        renderer.LookUp=0;
        double pitchRad=Math.Clamp(pitch*Math.PI/180,.015,1.31);
        if(mode=="朝日" || mode=="夕日")
        {
            var time=OrbitSun(lat,lon,renderer.FocusHeight.Value+distance*Math.Sin(pitchRad),mode);
            renderer.SolarTime=time;
            var (elevation,sun)=FlightLighting.Sun(time,lat,lon);
            yaw=(float)-Math.Atan2(sun.X,sun.Y);
            double fov=Math.Atan(Math.Tan(Math.PI/6)/Math.Max(1,renderer.Aspect));
            pitchRad=Math.Clamp(Math.Min(pitchRad,fov*.8-elevation*Math.PI/180),.015,1.31);
        }
        else
        {
            if(orbitSolarTime.HasValue){orbitSolarTime=null;solarMode=null;renderer.SolarTime=realSolarTime;}
            if(automatic)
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
        view=targetView;
        if(now-lastFlightTerrain>=1 && pending==null && (displayed==null || displayed.Value.Level!=targetView.Level ||
            Math.Abs(TerrainExtent.Offset(displayed.Value,targetView).East)>100 || Math.Abs(TerrainExtent.Offset(displayed.Value,targetView).North)>100))
        {
            lastFlightTerrain=now;Navigate(targetView, trackingFlight:true);
        }
        drawPending=true;Subscribe();
    }
}
