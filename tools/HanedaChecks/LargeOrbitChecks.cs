using Win_AirMap.Models;
using Win_JapanMap.Services;

internal static partial class Program
{
    private static void TestSolarPalette()
    {
        const int w=640,h=360;
        using var window=new System.Windows.Interop.HwndSource(
            new System.Windows.Interop.HwndSourceParameters("SolarPalette",w,h){WindowStyle=0});
        using var renderer=new CommonGeoRenderer.Native.TileRenderer();
        var view=new CommonGeoRenderer.TerrainView(143.67108,38.24359,14);
        renderer.Initialize(window.Handle,w,h);
        renderer.Aspect=(float)w/h;
        renderer.FocusHeight=9;
        renderer.LookUp=.079f;
        renderer.Style=new() { Atmosphere=true, CacheBackground=true, MapQualityPercent=200 };
        // Use zero elevation on the open Pacific so the sea mask is active.
        const int n=CommonGeoRenderer.TerrainExtent.Width;
        renderer.Upload(CommonGeoRenderer.Native.TerrainMesh.Build(view,new float[n*n],n,default),
            Enumerable.Repeat((byte)45,n*n*4).ToArray());
        static int Channel(uint pixel,int shift)=>(int)((pixel>>shift)&255);
        static double Mean(uint[] pixels,int left,int top,int width,int height,int shift)
        {
            double sum=0;
            for(int y=top;y<top+height;y++)
            for(int x=left;x<left+width;x++)sum+=Channel(pixels[y*w+x],shift);
            return sum/(width*height);
        }
        var day=new DateTimeOffset(2026,12,31,12,0,0,TimeSpan.FromHours(9));
        double morningBlue=0;
        foreach(bool rising in new[]{true,false})
        {
            var sun=SolarFollow.Preview(day,view.Latitude,view.Longitude,9,rising);
            uint[] Frame(DateTimeOffset time,bool enabled)
            {
                var pose=SolarFollow.Pose(time,1,view.Latitude,view.Longitude,9);
                renderer.SolarEffects=enabled;
                renderer.SolarTime=time;
                renderer.CaptureResolved((float)pose.Yaw,0,10,1);
                return renderer.VerifiedPixels.ToArray();
            }
            var time=sun.Reference.AddMinutes(rising?14:-14);
            var baseline=Frame(time,false);
            var pixels=Frame(time,true);
            double blue=Mean(pixels,120,182,80,26,16);
            if(rising)morningBlue=blue;
            else Check(morningBlue-blue>20,"Distinct rose dawn and vermilion dusk");
            Check(Mean(pixels,120,20,80,30,8)-Mean(pixels,120,182,80,26,8)>55,"Gold to coral sky");
            double Glint(int top,int height) => Mean(pixels,305,top,30,height,8)-Mean(pixels,120,top,30,height,8);
            double distant=Glint(240,40), foreground=Glint(320,40);
            Console.WriteLine($"Sea reflection {sun.Name} distant={distant:F1} foreground={foreground:F1}");
            Check(Glint(250,80)>20,"Solar reflection on sea");
            Check(distant>25 && Math.Abs(foreground)<distant*.35,"Glitter path must fade before the foreground");
            int BrightDisc(uint[] image)=>image.Take(w*220).Count(p=>Channel(p,0)>248 &&
                Channel(p,8)>240 && Channel(p,16)>215);
            Check(BrightDisc(pixels)>100 && BrightDisc(Frame(sun.Reference.AddMinutes(rising?-14:14),true))==0,"Disc visibility at horizon");
            Check(baseline.SequenceEqual(Frame(time,false)),"Solar palette restoration");
            // Above the colour band the normal sky shader must keep the enlarged disc.
            var daylight=sun.Reference.AddMinutes(rising?75:-75);
            var small=Frame(daylight,false);
            var large=Frame(daylight,true);
            // Daylight is tinted by atmospheric extinction. Measure the changed
            // disc area against the ordinary small disc instead of assuming white.
            int changed=Enumerable.Range(0,220*w).Count(i=>
                Math.Abs(Channel(large[i],0)-Channel(small[i],0))>20);
            Console.WriteLine($"Daylight disc {sun.Name} changed={changed}");
            Check(changed>100 && changed<3000,"Full-size sun in ordinary daylight");
        }
        Console.WriteLine("PASS DX11 dawn/dusk gradients, sea reflection, visible and submerged disc, OFF restoration");
    }

    private static void CheckSolarGlow(CommonGeoRenderer.Native.TileRenderer renderer,float yaw,float pitch,string name,DateTimeOffset hiddenSun)
    {
        uint[] Draw(bool effect,float direction)
        {
            renderer.SolarEffects=effect;
            renderer.Draw(direction,pitch,600,1,true,seconds:75);
            return renderer.VerifiedPixels.ToArray();
        }
        static int Warmth(uint pixel)=>(int)(pixel&255)-(int)((pixel>>16)&255);
        static double Gain(uint[] normal,uint[] red)
        {
            double sum=0;
            int count=0;
            // Above the horizon and outside the white disc, on both sides of the aircraft.
            for(int y=90;y<150;y++)
            for(int x=250;x<518;x++)
            {
                if(Math.Abs(x-384)<40)continue;
                int i=y*768+x;
                sum+=Warmth(red[i])-Warmth(normal[i]);
                count++;
            }
            return sum/count;
        }
        var normal=Draw(false,yaw);
        var warm=Draw(true,yaw);
        double clearGain=Gain(normal,warm);
        // Measure the added light only inside the aircraft coverage mask.
        // Retain unlit panels and the exact silhouette even at the brightest time.
        static (int count,int warm,int shade,int peak) Reflection(uint[] before,uint[] after)
        {
            int count=0,warm=0,shade=0,peak=0;
            for(int i=0;i<before.Length;i++)
            {
                bool body=(before[i]>>24)==253;
                Check(body==((after[i]>>24)==253),"Solar reflection changed silhouette");
                if(!body)continue;
                int red=(int)(after[i]&255)-(int)(before[i]&255);
                if(Warmth(after[i])-Warmth(before[i])>12)warm++;
                if(red<5)shade++;
                peak=Math.Max(peak,red);
                count++;
            }
            return (count,warm,shade,peak);
        }
        var airframe=Reflection(normal,warm);
        Check(airframe.count>100 && clearGain>15,"Solar horizon warmth "+clearGain);
        Check(airframe.warm>airframe.count/20 && airframe.shade>airframe.count/20 && airframe.peak>80,
            "Expected highlights and shadow on aircraft "+airframe);
        var current=renderer.SolarTime;
        renderer.SolarTime=hiddenSun;
        var submerged=Reflection(Draw(false,yaw),Draw(true,yaw));
        Check(submerged.peak+30<airframe.peak,"Direct glint must fade below horizon "+submerged);
        renderer.SolarTime=current;
        var opposite=Draw(false,yaw+MathF.PI);
        var oppositeLit=Draw(true,yaw+MathF.PI);
        for(int i=0;i<opposite.Length;i++)
            if((opposite[i]>>24)!=253)Check(opposite[i]==oppositeLit[i],"Glow must not tint opposite sky");
        renderer.SetHimawariClouds(new(134,30,146,41,1,1,[164,96,255,255],DateTimeOffset.UnixEpoch),1);
        var deck=Draw(false,yaw);
        double cloudGain=Gain(deck,Draw(true,yaw));
        Check(Different(deck,normal)>500 && cloudGain>10,"Clouds in the solar glow "+cloudGain);
        renderer.SetHimawariClouds(null,0);
        Check(normal.SequenceEqual(Draw(false,yaw)),"Restored sky after solar follow");
        renderer.SolarEffects=true;
        Console.WriteLine($"PASS solar {name} red-blue gain sky={clearGain:F1}, cloud={cloudGain:F1}, aircraft warm={airframe.warm}/{airframe.count}, peak={airframe.peak}, submerged={submerged.peak}");
    }

    private static void TestLargeOrbitFrames(CommonGeoRenderer.Native.TileRenderer renderer, Win_JapanMap.Aircraft.GeoAircraftAdapter adapter)
    {
        var original=renderer.Style;
        renderer.Style=new() { FarPixels=48, GroundShadows=false, Atmosphere=true };
        var plane=adapter.ConvertFrame([new RenderedAircraft {
            Key="ANA793",Flight="ANA793",TypeCode="B763",Lat=35.55,Lon=139.78,
            TrackDeg=255,AltitudeFt=31875,GroundSpeedKt=374
        }],true,renderer.Style).Single();
        renderer.UpdateAircraft([plane]);
        renderer.FocusHeight=(float)plane.HeightMetres;
        renderer.LargeOrbitTargetKey=plane.Key;
        renderer.LargeOrbitBaseDistance=12000;
        var previousTime=renderer.SolarTime;
        var oldAspect=renderer.Aspect;
        renderer.Aspect=1.5f;
        Check(renderer.SolarEffects,"Ordinary views must use the same solar palette");
        foreach(bool rising in new[]{true,false})
        {
            var sun=SolarFollow.Preview(new DateTimeOffset(2026,12,31,12,0,0,TimeSpan.FromHours(9)),35.55,139.78,plane.HeightMetres,rising);
            var time=sun.Reference.AddMinutes(rising?5:-5);
            var pose=SolarFollow.Pose(time,1,35.55,139.78,plane.HeightMetres);
            int previousY=0;
            foreach(double seconds in new[]{60d,75,80,90})
            {
                renderer.SolarTime=time;
                if(seconds==75) CheckSolarGlow(renderer,(float)pose.Yaw,(float)(pose.Pitch*Math.PI/180),
                    sun.Name,sun.Reference.AddMinutes(rising?-14:14));
                renderer.Draw((float)pose.Yaw,(float)(pose.Pitch*Math.PI/180),600,1,true,seconds:seconds);
                Check(renderer.AircraftPixels>100 && Math.Abs(renderer.AircraftCentre.X-384)<16 &&
                    Math.Abs(renderer.AircraftCentre.Y-256)<16,"Solar tracking target framing");
                // The disc is the brightest small area above the centred aircraft.
                int best=0,yMax=0;
                for(int y=45;y<165;y++)
                {
                    int brightness=0;
                    for(int x=382;x<386;x++)
                    {
                        uint pixel=renderer.VerifiedPixels[y*768+x];
                        brightness+=(int)((pixel & 255)+((pixel>>8)&255)+((pixel>>16)&255));
                    }
                    if(brightness>best){best=brightness;yMax=y;}
                }
                Console.WriteLine($"solar {sun.Name} t={seconds} y={yMax} peak={best}");
                Check(best>2400 && (previousY==0 || yMax==previousY),
                    "Elapsed camera time must not move the solar disc at a fixed observation time");
                previousY=yMax;
            }
        }
        renderer.Aspect=oldAspect;
        renderer.SolarTime=previousTime;
        Console.WriteLine("PASS DX11 solar follow target framing");
        TestCinematicFrames(renderer);
        TestOrbitTraffic(renderer,plane);
        var masks=new HashSet<uint>();
        foreach(double t in new[]{0d,30,60,90,120,150,180})
        {
            var p=LargeAircraftOrbitPath.Sample(t,255,12000,1,60);
            renderer.Draw((float)p.Yaw,(float)(p.Pitch*Math.PI/180),(float)p.Distance,1,true,seconds:t);
            var centre=renderer.AircraftCentre;
            if(p.Distance==800)
            {
                int left=768,right=0,top=512,bottom=0;
                var pixels=renderer.VerifiedPixels;
                for(int i=0;i<pixels.Length;i++)
                {
                    if((pixels[i]>>24)!=253) continue;
                    left=Math.Min(left,i%768);right=Math.Max(right,i%768);
                    top=Math.Min(top,i/768);bottom=Math.Max(bottom,i/768);
                }
                Console.WriteLine($"Orbit 800m t={t}: bounds {left},{top}..{right},{bottom} centre {centre}");
                Check(left>38 && right<730 && top>26 && bottom<486 &&
                    left<384 && right>384 && top<256 && bottom>256 &&
                    Math.Abs(centre.X-384)<(right-left)*.25 && Math.Abs(centre.Y-256)<(bottom-top)*.25,
                    "Close orbit framing and five percent margin");
            }
            else Check(renderer.AircraftPixels>5 && Math.Abs(centre.X-384)<12 &&
                Math.Abs(centre.Y-256)<12,$"Orbit framing t={t} {centre} px={renderer.AircraftPixels}");
            masks.Add(renderer.AircraftMask);
        }
        Check(masks.Count>=5,"Aircraft aspect must change during orbit");
        for(int direction=0;direction<9;direction++)
        {
            foreach(double pitch in new[]{0d,17d})
            {
                var follow=new LargeAircraftFollowPath(direction,pitch,500);
                uint mask=0;
                foreach(double time in new[]{60d,89.99})
                {
                    var p=follow.Sample(time,255);
                    renderer.Draw((float)p.Yaw,(float)(p.Pitch*Math.PI/180),(float)p.Distance,1,true,seconds:time);
                    Check(renderer.AircraftPixels>100,"Large follow target missing");
                    var pixels=renderer.VerifiedPixels;
                    for(int i=0;i<pixels.Length;i++)
                        if((pixels[i]>>24)==253)
                            Check(i%768 is > 15 and < 753 && i/768 is > 10 and < 502,"Large follow aircraft clipped");
                    if(time==60) mask=renderer.AircraftMask;
                    else Check(mask==renderer.AircraftMask,"Large follow camera moved during hold");
                }
            }
        }
        Console.WriteLine("PASS DX11 large follow: 9 directions, 0/17 degree pitch at 500m, stable hold");
        // Hold bearing constant to isolate the visible change in projected size.
        renderer.Draw(0,.1f,12000,1,true);
        int outer=renderer.AircraftPixels;
        renderer.Draw(0,.1f,6000,1,true);
        int inner=renderer.AircraftPixels;
        Check(outer>5 && inner>outer*3,"Tracked aircraft must grow during approach");
        Console.WriteLine($"PASS orbit approach: {outer} to {inner} aircraft pixels");
        // The ground map offset is rounded to a grid cell, while the moving aircraft is not.
        // Hold bearing and attitude constant to isolate translation at closest approach.
        var origin=new CommonGeoRenderer.TerrainView(plane.Longitude,plane.Latitude,14);
        renderer.UpdateAircraft([plane]);
        var previous=System.Numerics.Vector2.Zero;
        float maxStep=0, maxDrift=0;
        var initial=previous;
        for(int segment=0;segment<6;segment++)
        {
            var end=plane with { Longitude=plane.Longitude+.00052*(segment+1),
                Latitude=plane.Latitude+.00021*(segment+1), HeightMetres=plane.HeightMetres+2*(segment+1) };
            renderer.TransitionAircraft([end],segment*.2,.2);
            for(int frame=0;frame<12;frame++)
            {
                double now=segment*.2+frame/60d;
                var sample=renderer.SampleAircraft(plane.Key,now)!.Value;
                var (east,north)=CommonGeoRenderer.TerrainExtent.Offset(origin,new(sample.Longitude,sample.Latitude,14));
                renderer.FocusHeight=(float)sample.HeightMetres;
                renderer.Draw(.3f,.08726646f,500,1,true,east,north,now);
                Check(renderer.AircraftPixels>100,"Moving orbit target missing");
                var centre=renderer.AircraftCentre;
                if(segment==0 && frame==0) initial=previous=centre;
                maxStep=Math.Max(maxStep,System.Numerics.Vector2.Distance(previous,centre));
                maxDrift=Math.Max(maxDrift,System.Numerics.Vector2.Distance(initial,centre));
                previous=centre;
            }
        }
        Console.WriteLine($"Orbit motion at 500m: max step {maxStep:F3}px, drift {maxDrift:F3}px");
        Check(maxStep<.5f && maxDrift<.5f,"Moving orbit jitter");
        renderer.FocusHeight=(float)plane.HeightMetres;
        renderer.LargeOrbitTargetKey=null;
        renderer.LargeOrbitBaseDistance=0;
        var raster=renderer.Rasterize;
        renderer.Rasterize=_=>new(Enumerable.Repeat((byte)255,1024).ToArray(),22);
        renderer.Style=renderer.Style with { Labels=true, Haze=new(0,1000,0,1000) };
        var subject=plane with { Decoration=new("ANA793",new System.Numerics.Vector4(1,0,1,1),null,null,default,0,1,false) };
        // A label-only aircraft behind the tracked jet projects onto the fuselage.
        renderer.LargeOrbitTargetKey=subject.Key;
        renderer.LargeOrbitBaseDistance=12000;
        var nearStyle=renderer.Style;
        renderer.Style=nearStyle with { Haze=original.Haze };
        var behind=subject with { Key="behind", Latitude=subject.Latitude+.001,
            HeightMetres=subject.HeightMetres-22, Decoration=subject.Decoration! with { LabelOnly=true, Label="BACKGROUND" } };
        renderer.UpdateAircraft([plane]);
        renderer.Draw(0,.05f,500,1,true);
        var bare=renderer.VerifiedPixels.ToArray();
        renderer.UpdateAircraft([behind,subject]);
        renderer.Draw(0,.05f,500,1,true);
        var labelled=renderer.VerifiedPixels.ToArray();
        int covered=Enumerable.Range(0,bare.Length).Count(i=>(bare[i]>>24)==253 && bare[i]!=labelled[i]);
        Console.WriteLine($"Orbit label overlap: {covered} covered aircraft pixels, {renderer.Labels} labels");
        Check(covered==0 && renderer.Labels==2,"Orbit text occluded aircraft or lost the subject label");
        // Align a city behind a low aircraft, leaving enough of the label visible to the right.
        var low=plane with { HeightMetres=80 };
        renderer.UpdateAircraft([low]);
        renderer.FocusHeight=80;
        renderer.Draw(0,.15f,500,1,true);
        var noCity=renderer.VerifiedPixels.ToArray();
        var atlas=new CommonGeoRenderer.Native.CityAtlas(512,40,Enumerable.Repeat((byte)255,512*40*4).ToArray());
        renderer.Places=[new CommonGeoRenderer.Native.MapPlace("City",low.Latitude+.00477,low.Longitude)
            { Icon=new(atlas,new(0,0,1,1),0) }];
        renderer.Draw(0,.15f,500,1,true);
        var city=renderer.VerifiedPixels.ToArray();
        int cityCovered=Enumerable.Range(0,city.Length).Count(i=>(noCity[i]>>24)==253 && noCity[i]!=city[i]);
        Check(renderer.Labels==1 && Different(noCity,city)>50 && cityCovered==0,"City should be behind aircraft");
        Console.WriteLine($"PASS orbit city label: {cityCovered} covered aircraft pixels");
        renderer.Places=[];
        renderer.FocusHeight=(float)plane.HeightMetres;
        renderer.LargeOrbitTargetKey=null;
        renderer.LargeOrbitBaseDistance=0;
        renderer.Style=nearStyle;
        renderer.UpdateAircraft([subject,subject with { Key="other", Longitude=139.80 }]);
        void Draw() => renderer.Draw(0,.1f,12000,1,true);
        Draw();
        Check(renderer.AircraftInstances==0 && renderer.Labels==0,"Full haze outside orbit");
        renderer.LargeOrbitTargetKey=subject.Key;
        Draw();
        Check(renderer.AircraftInstances==1 && renderer.Labels==1 && renderer.AircraftPixels>5 &&
            Math.Abs(renderer.AircraftCentre.X-384)<12,"Only orbit target and label exempt from haze");
        // Compare actual aircraft coverage and solid glyph pixels, not just draw counts.
        int Ink() => renderer.VerifiedPixels.ToArray().Count(p => (p & 0xffffff)==0xff00ff);
        var clearMask=renderer.AircraftMask;
        int clearInk=Ink();
        Check(clearInk>50,"Opaque label reference");
        var deck=new CommonGeoRenderer.HimawariClouds(138,34,142,38,1,1,[153,85,255,255],DateTimeOffset.UnixEpoch);
        renderer.SetHimawariClouds(deck,1);
        renderer.UpdateAircraft([subject with { Decoration=subject.Decoration! with { Opacity=.2f } }]);
        Draw();
        Console.WriteLine($"Orbit under clouds: mask {clearMask}/{renderer.AircraftMask}, label {clearInk}/{Ink()}");
        Check(renderer.AircraftMask==clearMask && Ink()==clearInk,"Orbit target faded through cloud or data opacity");
        renderer.LargeOrbitTargetKey=null;
        Draw();
        Check(renderer.AircraftInstances==0 && renderer.Labels==0,"Haze restored after orbit");
        renderer.Style=renderer.Style with { Haze=original.Haze };
        Draw();
        Check(renderer.AircraftMask!=clearMask && Ink()<clearInk,"Non-target cloud attenuation lost");
        renderer.SetHimawariClouds(null,0);
        renderer.Rasterize=raster;
        Console.WriteLine("PASS orbit target and label isolated from haze, restored on exit");
        renderer.FocusHeight=null;
        renderer.Style=original;
        renderer.UpdateAircraft([]);
        Console.WriteLine("PASS DX11 large orbit aircraft centred at seven camera positions");
    }

    private static void TestOrbitTraffic(CommonGeoRenderer.Native.TileRenderer renderer, CommonGeoRenderer.AircraftPose plane)
    {
        var traffic=new CommonGeoRenderer.Native.TerrainPass.OrbitTraffic(plane);
        CommonGeoRenderer.AircraftPose Other(double metres) => plane with {
            Key="other", Latitude=plane.Latitude+metres/111320 };
        Check(traffic.Opacity(Other(4900))==1 && Math.Abs(traffic.Opacity(Other(7500))-.5)<.001 &&
            traffic.Opacity(Other(10100))==0 && traffic.Opacity(plane with {HeightMetres=plane.HeightMetres+10500})==0,
            "Orbit traffic distance and altitude");
        float previous=1;
        for(int metres=0;metres<=11000;metres+=25)
        {
            float opacity=traffic.Opacity(Other(metres));
            Check(opacity<=previous && previous-opacity<.008,"Gradual orbit traffic fade");
            previous=opacity;
        }
        var far=Other(12000) with { Key="far" };
        renderer.UpdateAircraft([plane,far]);
        renderer.Draw(0,1.3f,100000,1,true);
        Check(renderer.AircraftInstances==1,"Hide distant traffic on first aerial frame");
        renderer.LargeOrbitTargetKey=null;
        renderer.Draw(0,1.3f,100000,1,true);
        Check(renderer.AircraftInstances==2,"Restore distant traffic outside tracking");
        renderer.LargeOrbitTargetKey=plane.Key;
        renderer.UpdateAircraft([plane,Other(3500),far]);
        foreach (var (tilt,distance) in new[]{(1.3f,100000f),(.3f,12000f),(.05f,500f)})
        {
            renderer.Draw(0,tilt,distance,1,true);
            Check(renderer.AircraftInstances==2,$"Orbit approach traffic {distance}: {renderer.AircraftInstances}");
        }
        renderer.UpdateAircraft([plane]);
        Console.WriteLine("PASS orbit traffic: nearby preserved, 5-10 km fade, distant absent from aerial through side view");
    }

    private static void TestOrbitCameraHeading()
    {
        var camera=new OrbitCameraHeading();
        var follow=new LargeAircraftFollowPath(2,10,600);
        foreach (int fps in new[]{30,60,120})
        {
            double dt=1d/fps, rawPeak=0, filteredPeak=0;
            camera.Reset(0);
            for (int frame=1; frame<=fps*10; frame++)
            {
                double time=frame*dt;
                double noisy=(360+Math.Sin(4*Math.PI*time))%360;
                double track=camera.Advance(noisy,dt);
                if (time<3) continue;
                double Yaw(double degrees)=>follow.Sample(60+time,degrees).Yaw*180/Math.PI;
                double Error(double degrees)=>Math.Abs(CommonGeoRenderer.AircraftSegment.Turn(Yaw(0),Yaw(degrees)));
                rawPeak=Math.Max(rawPeak,Error(noisy));
                filteredPeak=Math.Max(filteredPeak,Error(track));
            }
            Check(rawPeak>.98 && filteredPeak<.07,"Orbit heading jitter at "+fps);
            Console.WriteLine($"PASS orbit heading {fps}fps 2Hz yaw peak {rawPeak:F4} -> {filteredPeak:F4} deg");

            camera.Reset(355);
            double previous=355;
            for(int frame=1; frame<=fps*8; frame++)
            {
                double desired=355+Math.Min(15,frame*dt*3);
                double angle=camera.Advance(desired%360,dt);
                Check(angle>=previous-1e-7 && angle<=desired+.01 && desired-angle<2.6,"Follow real turn through north");
                previous=angle;
            }
            Check(Math.Abs(previous-370)<.16,"Orbit tracks a sustained heading change");
            camera.Reset(90);
            Check(camera.Advance(90.1,dt)==90 && camera.Advance(double.NaN,dt)==90,"Reset and reject small fluctuations");
            Check(Math.Abs(camera.Advance(255,dt)-90)<.04,"Bound one-frame heading spike");
        }
        camera.Reset(120);
        for(int i=0;i<300;i++)
        {
            double t=35+i/60d;
            var track=camera.Advance(120,1d/60);
            Check(LargeAircraftOrbitPath.Sample(t,track,12000,2,30)==LargeAircraftOrbitPath.Sample(t,120,12000,2,30),
                "Orbit speed and zoom preserved on steady track");
        }
    }

    private static void TestLargeOrbit()
    {
        TestOrbitCameraHeading();
        static RenderedAircraft Plane(string type, bool ground=false, double age=1,
            double? track=255, double opacity=1, double? altitude=31875, double? speed=374) => new()
        {
            Key="flight-"+type, Flight=type=="B763" ? "ANA793" : "JAL123", TypeCode=type,
            Lat=35.8, Lon=138.9, TrackDeg=track, AltitudeFt=altitude, GroundSpeedKt=speed,
            AgeSeconds=age, IsGround=ground, DisplayOpacity=opacity
        };
        var ana=Plane("B763");
        var other=Plane("A359");
        var random=new Random(793);
        RenderedAircraft[] excluded=[Plane("B738"),Plane("A321"),Plane(""),Plane("B77W",ground:true),
            Plane("B788",age:61),Plane("A388",track:null),Plane("B744",track:double.NaN),
            Plane("B789",opacity:0),Plane("B763",altitude:null),Plane("B763",speed:0)];
        Check(LargeAircraftSelector.IsEligible(ana,60) &&
            LargeAircraftSelector.Select(excluded,60,null,random)==null,"Large orbit target filtering");
        Check(LargeAircraftSelector.Select([..excluded,ana],60,null,random)==ana &&
            LargeAircraftSelector.Select([ana,other],60,ana.Key,random)==other &&
            LargeAircraftSelector.Select([ana],60,ana.Key,random)==ana,"Large orbit repeat avoidance");

        const double distance=12000, speed=1, approach=60;
        Check(LargeAircraftOrbitPath.Duration(approach,75)==180 &&
            LargeAircraftOrbitPath.Duration(approach,240)==240,"Large orbit duration");
        static (double Distance, double Pitch, double Yaw) Pose(double seconds, double track) =>
            LargeAircraftOrbitPath.Sample(seconds,track,distance,speed,approach);
        foreach(double track in new[]{0d,90,180,255,359.99})
        {
            var last=Pose(0,track);
            Check(last.Distance>=100000 && last.Pitch is >= 70 and < 90,"Large orbit aerial start");
            for(int frame=1;frame<=60*approach;frame++)
            {
                var p=Pose(frame/60d,track);
                Check(p.Distance<=last.Distance && p.Pitch<=last.Pitch && p.Yaw==last.Yaw,
                    "Large orbit descent before rotation");
                last=p;
            }
            // TerrainPass eye offset is (sin(yaw), -cos(yaw)); project onto the right wing.
            double heading=track*Math.PI/180;
            double side=Math.Sin(last.Yaw)*Math.Cos(heading)+Math.Cos(last.Yaw)*Math.Sin(heading);
            Check(side>.999999 && last.Distance==distance && last.Pitch is > 0 and < 10,
                "Large orbit side framing");
            for(int frame=1;frame<=180*60;frame++)
            {
                var p=Pose(approach+frame/60d,track);
                int phase=frame%(60*60);
                Check(p.Distance>=800 && p.Distance<=(frame<=1800 ? distance : 4500) &&
                    (phase>0 && phase<=1800 ? p.Distance<=last.Distance : p.Distance>=last.Distance),
                    "Orbit inward and outward travel");
                if(phase==1800) Check(p.Distance==800,"Orbit closest point");
                if(phase==0) Check(p.Distance==4500,"Orbit return point");
                Check(Math.Abs((last.Yaw-p.Yaw)*180/Math.PI-speed/60)<1e-8 && p.Pitch==5,"Steady orbit");
                last=p;
            }
        }
        Console.WriteLine("PASS large aircraft orbit: ANA793 B763, exclusions, descent, right wing and rotation");
    }
}
