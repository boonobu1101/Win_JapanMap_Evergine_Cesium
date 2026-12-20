using System.IO;
using System.Text.Json;
using CommonGeoRenderer.Native;
using CommonGeoRenderer;
using Win_AirMap.Models;

namespace Win_JapanMap;

internal sealed partial class GeoPane
{
    private static readonly Lazy<PlaceCatalog> placeCatalog=new(()=>new PlaceCatalog());
    private TerrainView? lastPlaceView;
    private DateTime nextPlaceUpdate;
    private (bool Enabled,bool Detail,int Count,int FontSize) lastPlaceSettings;
    private bool loadingPlaces;
    internal async void UpdatePlaceLabels(AppSettings settings)
    {
        if(!IsVisible || displayed==null)return;
        if (renderer.Style.GeographicFont != settings.GeographicLabelFontSize)
        {
            renderer.Style = renderer.Style with { GeographicFont = settings.GeographicLabelFontSize };
            drawPending = true; Subscribe();
        }
        var config=(settings.EnableGeographicLabels,settings.FineMapLabelsEnableBit,settings.FineMapLabelCount,settings.GeographicLabelFontSize);
        if(!config.EnableGeographicLabels)
        {
            if(renderer.Places.Count>0){renderer.Places=[];drawPending=true;Subscribe();}
            lastPlaceView=null;
            return;
        }
        if(loadingPlaces || (lastPlaceView==view && lastPlaceSettings==config) || (lastPlaceSettings==config && DateTime.UtcNow<nextPlaceUpdate))return;
        var target=view;
        nextPlaceUpdate=DateTime.UtcNow.AddSeconds(settings.FineMapLabelsUpdateIntervalSeconds);
        lastPlaceView=target;lastPlaceSettings=config;loadingPlaces=true;
        try
        {
            var labels=await Task.Run(()=>placeCatalog.Value.Near(target,config.FineMapLabelsEnableBit,config.FineMapLabelCount));
            if(!closed && settings.EnableGeographicLabels)
            {
                renderer.Places=labels;
                drawPending=true;Subscribe();
            }
        }
        catch(Exception ex){DesktopApp.Log("Place labels "+ex.Message);}
        finally{loadingPlaces=false;}
    }
}

internal sealed class PlaceCatalog
{
    private static readonly string Root=Path.Combine(AppContext.BaseDirectory,"JapanMap","place-labels");
    private readonly MapPlace[] municipalities;
    internal PlaceCatalog()
    {
        using var stream=File.OpenRead(Path.Combine(Root,"municipalities.json"));
        using var doc=JsonDocument.Parse(stream);
        municipalities=Read(doc.RootElement).ToArray();
    }
    private static IEnumerable<MapPlace> Read(JsonElement rows)
    {
        foreach(var row in rows.EnumerateArray())yield return new(row[0].GetString()!,row[1].GetDouble(),row[2].GetDouble());
    }
    internal MapPlace[] Near(TerrainView target,bool detail,int limit)
    {
        double radius=Math.Clamp(target.Distance*3/111000,.025,8);
        double lonRadius=radius/Math.Max(.3,Math.Cos(target.Latitude*Math.PI/180));
        var result=new List<MapPlace>();
        bool Inside(MapPlace p)=>Math.Abs(p.Latitude-target.Latitude)<=radius && Math.Abs(p.Longitude-target.Longitude)<=lonRadius;
        result.AddRange(municipalities.Where(Inside));
        if(detail && target.Level>=9)
        {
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
                    foreach(var cell in category.Value.EnumerateObject())
                    foreach(var place in Read(cell.Value))
                        if(Inside(place))result.Add(place);
                }
            }
        }
        return result.OrderBy(p=>Math.Pow(p.Latitude-target.Latitude,2)+Math.Pow((p.Longitude-target.Longitude)*.8,2))
            .DistinctBy(p=>(p.Name,p.Latitude,p.Longitude)).Take(limit).ToArray();
    }
}
