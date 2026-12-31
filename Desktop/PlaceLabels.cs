using System.IO;
using System.Text.Json;
using CommonGeoRenderer.Native;
using CommonGeoRenderer;
using Win_AirMap.Models;

namespace Win_JapanMap;

internal sealed partial class GeoPane
{
    private static readonly Lazy<PlaceCatalog> placeCatalog=new(()=>new PlaceCatalog());
    internal AppSettings? PlaceSettings { private get; set; }
    private TerrainView? lastPlaceView;
    private DateTime nextPlaceUpdate;
    private (bool Detail,int Count) lastPlaceSettings;
    private bool loadingPlaces;
    private bool showingPlaces;
    private bool ShowPlaces => PlaceSettings is { } s &&
        (ground.Steps>0 || tilt-renderer.LookUp<=.15f ? s.GroundMapLabelsEnableBit : s.EnableGeographicLabels);

    private static bool SamePlaceArea(TerrainView a,TerrainView b)
    {
        if(a.Level!=b.Level)return false;
        var (east,north)=TerrainExtent.Offset(a,b);
        return Math.Abs(east)<TerrainView.Size/3 && Math.Abs(north)<TerrainView.Size/3;
    }

    internal async void UpdatePlaceLabels()
    {
        if(!IsVisible || displayed==null || PlaceSettings is not { } settings)return;
        var config=(Detail:settings.FineMapLabelsEnableBit,Count:settings.FineMapLabelCount);
        if(renderer.Style.GeographicFont!=settings.GeographicLabelFontSize || renderer.Style.GeographicLabelLimit!=config.Count)
        {
            renderer.Style=renderer.Style with { GeographicFont=settings.GeographicLabelFontSize,GeographicLabelLimit=config.Count };
            drawPending=true;Subscribe();
        }
        showingPlaces=ShowPlaces;
        if(!showingPlaces)
        {
            if(renderer.Places.Count>0){renderer.Places=[];drawPending=true;Subscribe();}
            lastPlaceView=null;
            return;
        }
        // A camera cut must not keep the previous region for the normal refresh interval.
        if(lastPlaceView is { } old && !SamePlaceArea(old,view))
        {
            renderer.Places=[];
            lastPlaceView=null;
            drawPending=true;Subscribe();
        }
        if(loadingPlaces)return;
        if(lastPlaceSettings==config && lastPlaceView is { } previous &&
           (previous==view || DateTime.UtcNow<nextPlaceUpdate))return;
        var target=view;
        loadingPlaces=true;
        try
        {
            var labels=await Task.Run(()=>placeCatalog.Value.Near(target,config.Detail,config.Count));
            if(closed || !ShowPlaces || settings.FineMapLabelsEnableBit!=config.Detail ||
               settings.FineMapLabelCount!=config.Count || !SamePlaceArea(target,view))return;
            lastPlaceView=target;
            lastPlaceSettings=config;
            nextPlaceUpdate=DateTime.UtcNow.AddSeconds(settings.FineMapLabelsUpdateIntervalSeconds);
            renderer.Places=labels;
            drawPending=true;Subscribe();
        }
        catch(Exception ex){DesktopApp.Log("Place labels "+ex.Message);}
        finally{loadingPlaces=false;}
    }
}

internal sealed class PlaceCatalog
{
    private static readonly string Root=Path.Combine(AppContext.BaseDirectory,"JapanMap","place-labels");
    private static bool Preferred(JsonElement row,int index)=>row.GetArrayLength()>index && row[index].GetInt32()==1;

    internal MapPlace[] Near(TerrainView target,bool detail,int limit)
    {
        double degrees=target.Distance/111000;
        double cosine=Math.Cos(target.Latitude*Math.PI/180);
        bool Inside(double lat,double lon,double radius)=>Math.Abs(lat-target.Latitude)<=radius &&
            Math.Abs(lon-target.Longitude)*cosine<=radius;
        var result=new List<MapPlace>();
        foreach(var place in CityLabels.All.Value)
            if(Inside(place.Latitude,place.Longitude,4*degrees))result.Add(place);
        if(detail && target.Level>=9)
        {
            // Thin dense neighbourhood data geographically before the per-frame projection.
            // Keep priority landmarks even if another place occupies the same cell.
            double radius=1.5*degrees,lonRadius=radius/cosine;
            double step=degrees/(2*Math.Sqrt(limit));
            var cells=new Dictionary<(int,int),MapPlace>();
            for(int lat=(int)Math.Floor(target.Latitude-radius);lat<=(int)Math.Floor(target.Latitude+radius);lat++)
            for(int lon=(int)Math.Floor(target.Longitude-lonRadius);lon<=(int)Math.Floor(target.Longitude+lonRadius);lon++)
            {
                var path=Path.Combine(Root,$"{lat}-{lon}.json.gz");
                if(!File.Exists(path))continue;
                using var file=File.OpenRead(path);
                using var gzip=new System.IO.Compression.GZipStream(file,System.IO.Compression.CompressionMode.Decompress);
                using var doc=JsonDocument.Parse(gzip);
                foreach(var category in doc.RootElement.EnumerateObject())
                {
                    if(category.Name=="detailCells" && target.Level<12)continue;
                    bool landmark=category.Name=="landmarks";
                    var priority=landmark ? PlaceRank.Landmark : category.Name=="cells" ? PlaceRank.District : PlaceRank.Block;
                    foreach(var cell in category.Value.EnumerateObject())
                    foreach(var row in cell.Value.EnumerateArray())
                    {
                        double y=row[1].GetDouble(),x=row[2].GetDouble();
                        if(!Inside(y,x,radius))continue;
                        if(Preferred(row,landmark?4:3))
                        {
                            result.Add(new(row[0].GetString()!,y,x,PlaceRank.Featured));
                            continue;
                        }
                        var key=((int)(y/step),(int)(x*cosine/step));
                        if(!cells.TryGetValue(key,out var old) || old.Priority>priority)
                            cells[key]=new(row[0].GetString()!,y,x,priority);
                    }
                }
            }
            result.AddRange(cells.Values);
        }
        // The display cap applies only after projection, clipping and collision checks.
        return result.OrderBy(p=>p.Icon == null).ThenBy(p=>p.Priority).ToArray();
    }
}
