using System.Numerics;
using CommonGeoRenderer;

namespace CommonGeoRenderer.Native;

public enum PlaceRank { MajorCity, RegionalCenter, Featured, City, Town, Landmark, District, Block }
public sealed record MapPlace(string Name,double Latitude,double Longitude,PlaceRank Priority=PlaceRank.City);

internal sealed partial class TerrainPass
{
    private IReadOnlyList<MapPlace> places=[];
    private readonly List<(MapPlace Label,Vector3 Position,float Elevation)> localPlaces=[];
    private readonly List<Vector2> placeAnchors=[];
    private readonly HashSet<string> placeNames=[];
    private bool placesPrepared;
    internal void SetPlaces(IReadOnlyList<MapPlace> value)
    {
        if(ReferenceEquals(value,places))return;
        places=value;
        localPlaces.Clear();
        placeNames.Clear();
        placesPrepared=false;
        dirtyAircraft=true;
    }
    private void PreparePlaces()
    {
        localPlaces.Clear();
        var view=surface.View;
        var origin=TileRenderer.Ecef(view.Camera,0);
        var (sl,cl)=Math.SinCos(view.Longitude*Math.PI/180);
        var (sp,cp)=Math.SinCos(view.Latitude*Math.PI/180);
        foreach(var label in places)
        {
            var (east,north)=TerrainExtent.Offset(view,new(label.Longitude,label.Latitude,view.Level));
            int ix=GridIndex(east),iy=GridIndex(-north);
            if(ix<0||iy<0)continue;
            var point=TileRenderer.Ecef(new GeoCamera(label.Longitude,label.Latitude,view.Level),0);
            double x=point.X-origin.X,y=point.Y-origin.Y,z=point.Z-origin.Z;
            double radial=cl*x+sl*y;
            var position=new Vector3((float)(cl*y-sl*x),(float)(cp*z-sp*radial),(float)(cp*radial+sp*z));
            localPlaces.Add((label,position,surface.Points[iy*surface.Width+ix].W));
        }
        placesPrepared=true;
    }
    private void AddPlaces(Matrix4x4 matrix,float scale)
    {
        if(places.Count==0 || Rasterize==null)return;
        if(!placesPrepared)PreparePlaces();
        placeAnchors.Clear();
        placeNames.Clear();
        int limit=Math.Clamp(Style.GeographicLabelLimit,10,1000);
        float pitch=MathF.Sqrt((float)size*height/limit);
        float font=Math.Clamp(Style.GeographicFont,4,40);
        foreach(var (label,local,elevation) in localPlaces)
        {
            var position=local;
            position.Z+=elevation*scale+30;
            var clip=Vector4.Transform(new Vector4(position,1),matrix);
            if(clip.W<=0||Math.Abs(clip.X)>clip.W||Math.Abs(clip.Y)>clip.W||clip.Z<0||clip.Z>clip.W)continue;
            if(placeNames.Contains(label.Name))continue;
            // Space anchors in screen pixels, including in oblique views where distant towns overlap.
            var anchor=new Vector2(clip.X/clip.W*size*.5f,clip.Y/clip.W*height*.5f);
            float gap=label.Priority<=PlaceRank.Featured ? pitch*.55f : pitch;
            float dx=Math.Max(font*5,gap),dy=Math.Max(font*2.2f,gap*.62f);
            bool crowded=false;
            foreach(var other in placeAnchors)
                if(Math.Abs(other.X-anchor.X)<dx && Math.Abs(other.Y-anchor.Y)<dy){crowded=true;break;}
            if(crowded)continue;
            int before=LabelCount;
            var state=new Vector4(position,0);
            AddLabel("place:"+label.Name,new(label.Name,new(.90f,.96f,1,1),null,null,default,0,.9f,false),state,state,0,clip,geographic:true);
            if(LabelCount==before)continue;
            placeAnchors.Add(anchor);
            placeNames.Add(label.Name);
            if(placeAnchors.Count>=limit)break;
        }
    }
}
