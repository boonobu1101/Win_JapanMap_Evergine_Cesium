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
        if(!settings.EnableGeographicLabels)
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
            if(closed || !settings.EnableGeographicLabels || settings.FineMapLabelsEnableBit!=config.Detail ||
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
    // The source lists wards individually. Use the central ward's coordinates at regional scales.
    private static readonly HashSet<string> CentralWards =
    [
        "新宿区","札幌市中央区","仙台市青葉区","さいたま市浦和区","千葉市中央区","横浜市中区","川崎市川崎区",
        "相模原市中央区","新潟市中央区","静岡市葵区","浜松市中央区","名古屋市中区","京都市中京区",
        "大阪市北区","堺市堺区","神戸市中央区","岡山市北区","広島市中区","北九州市小倉北区","福岡市中央区","熊本市中央区"
    ];
    private static readonly HashSet<string> OtherCapitals =
    [
        "青森市","盛岡市","秋田市","山形市","福島市","水戸市","宇都宮市","前橋市","富山市","金沢市","福井市",
        "甲府市","長野市","岐阜市","津市","大津市","奈良市","和歌山市","鳥取市","松江市","山口市","徳島市",
        "高松市","松山市","高知市","佐賀市","長崎市","大分市","宮崎市","鹿児島市","那覇市"
    ];
    private readonly MapPlace[] municipalities;
    internal PlaceCatalog()
    {
        using var stream=File.OpenRead(Path.Combine(Root,"municipalities.json"));
        using var doc=JsonDocument.Parse(stream);
        municipalities=doc.RootElement.EnumerateArray().Select(row=>
        {
            string name=row[0].GetString()!;
            var priority=name switch
            {
                "札幌市中央区" or "仙台市青葉区" or "新宿区" or "名古屋市中区" or
                "大阪市北区" or "広島市中区" or "福岡市中央区" => PlaceRank.MajorCity,
                _ when CentralWards.Contains(name) || OtherCapitals.Contains(name) => PlaceRank.RegionalCenter,
                _ when Preferred(row,3) => PlaceRank.Featured,
                _ when name.EndsWith('市') || name.EndsWith('区') => PlaceRank.City,
                _ => PlaceRank.Town
            };
            return new MapPlace(name,row[1].GetDouble(),row[2].GetDouble(),priority);
        }).ToArray();
    }
    private static bool Preferred(JsonElement row,int index)=>row.GetArrayLength()>index && row[index].GetInt32()==1;

    internal MapPlace[] Near(TerrainView target,bool detail,int limit)
    {
        double degrees=target.Distance/111000;
        double cosine=Math.Cos(target.Latitude*Math.PI/180);
        bool Inside(double lat,double lon,double radius)=>Math.Abs(lat-target.Latitude)<=radius &&
            Math.Abs(lon-target.Longitude)*cosine<=radius;
        var result=new List<MapPlace>();
        foreach(var place in municipalities)
        {
            if(!Inside(place.Latitude,place.Longitude,4*degrees))continue;
            if(target.Level<=10 && place.Name.EndsWith('区'))
            {
                if(!CentralWards.Contains(place.Name))continue;
                string city=place.Name=="新宿区" ? "東京" : place.Name[..(place.Name.LastIndexOf('市')+1)];
                result.Add(place with { Name=city });
            }
            else result.Add(place);
        }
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
        return result.OrderBy(p=>p.Priority).ThenBy(p=>p.Name,StringComparer.Ordinal).ToArray();
    }
}
