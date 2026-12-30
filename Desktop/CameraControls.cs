using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CommonGeoRenderer;
using Win_AirMap.Models;

namespace Win_JapanMap;

internal sealed partial class GeoPane
{
    private sealed record Bookmark(string Name,TerrainView View,float Yaw,float Tilt,float Scale,float LookUp=0,int Slot=-1,GroundCamera Ground=default)
    {
        public override string ToString()=>Name;
    }
    private readonly List<Bookmark> bookmarks=[];
    private readonly ComboBox saved=new(){Width=132,ToolTip="保存した視点"};
    private string CameraPath=>Path.Combine(DesktopApp.Root,role+"-cameras.json");
    internal void InitBookmarks(IReadOnlyList<ViewpointRecord?> imported)
    {
        if(File.Exists(CameraPath))
        {
            try{bookmarks.AddRange(JsonSerializer.Deserialize<Bookmark[]>(File.ReadAllText(CameraPath))??[]);}
            catch(JsonException ex){DesktopApp.Log(ex.Message);}
        }
        int index=0;
        foreach(var p in imported)
        {
            index++;
            if(p==null || p.Latitude is <19 or >47 || p.Longitude is <120 or >155)continue;
            double heading=p.HeadingDeg*Math.PI/180;
            float angle=Math.Clamp((float)(Math.Abs(p.PitchDeg)*Math.PI/180),.15f,1.54f);
            double range=Math.Max(1,p.HeightMeters)/Math.Sin(angle);
            double ground=range*Math.Cos(angle);
            var v=new TerrainView(p.Longitude+Math.Sin(heading)*ground/(111320*Math.Cos(p.Latitude*Math.PI/180)),
                p.Latitude+Math.Cos(heading)*ground/111320,9);
            saved.Items.Add(new Bookmark($"{ViewpointGrid.GetLabel(index-1)}",(v with{Zoom=9+Math.Log2(v.Distance/range)}).Clamp(),-(float)heading,angle,1,0,index-1));
        }
        foreach(var b in bookmarks)saved.Items.Add(b);
        if(saved.Items.Count>0)saved.SelectedIndex=0;
    }
    private void AddCameraControls(StackPanel panel)
    {
        var line=new WrapPanel{Margin=new Thickness(0,0,0,4),Children={saved}};
        void Add(string label,Action action){
            var b=new Button{Content=label,Padding=new Thickness(6,1,6,1)};
            b.Click+=(_,_)=>{Focus();action();};
            line.Children.Add(b);
        }
        void Store()=>File.WriteAllText(CameraPath,JsonSerializer.Serialize(bookmarks));
        Add("保存",()=>{
            var b=new Bookmark($"{DateTime.Now:MM/dd HH:mm:ss}",view,yaw,tilt,scale,renderer.LookUp,Ground:ground);
            bookmarks.Add(b);saved.Items.Add(b);saved.SelectedItem=b;Store();
        });
        Add("移動",()=>{
            if(saved.SelectedItem is not Bookmark b)return;
            follow.IsChecked=false;
            ground=b.Ground;
            renderer.LookUp=b.LookUp;yaw=b.Yaw;tilt=b.Tilt;scale=renderer.Style.TerrainScale;SetCenter(b.View);
        });
        Add("削除",()=>{
            if(saved.SelectedItem is Bookmark b && bookmarks.Remove(b)){saved.Items.Remove(b);Store();}
        });
        var orbit=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(33)};
        var toggle=new CheckBox{Content="旋回",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(7,0,0,0)};
        double previous=0;
        toggle.Click+=(_,_)=>{previous=Now;orbit.IsEnabled=toggle.IsChecked==true;};
        orbit.Tick+=(_,_)=>{
            var now=Now;
            if(!closed && owner.WindowState!=WindowState.Minimized){
                yaw+=(float)((now-previous)*Math.Tau/Math.Max(5,OrbitSeconds()));
                Draw();
            }
            previous=now;
        };
        owner.Closed+=(_,_)=>orbit.Stop();
        line.Children.Add(toggle);panel.Children.Add(line);
    }
    internal Func<double> OrbitSeconds {get;set;}=()=>60;
}
