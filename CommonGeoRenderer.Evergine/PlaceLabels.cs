using System.Numerics;
using CommonGeoRenderer;

namespace CommonGeoRenderer.Native;

public sealed record MapPlace(string Name,double Latitude,double Longitude);

internal sealed partial class TerrainPass
{
    private IReadOnlyList<MapPlace> places=[];
    internal void SetPlaces(IReadOnlyList<MapPlace> value)
    {
        if(ReferenceEquals(value,places))return;
        places=value;
        dirtyAircraft=true;
    }
    private void AddPlaces(Matrix4x4 matrix,float scale)
    {
        var view=surface.View;
        var origin=TileRenderer.Ecef(view.Camera,0);
        var (sl,cl)=Math.SinCos(view.Longitude*Math.PI/180);
        var (sp,cp)=Math.SinCos(view.Latitude*Math.PI/180);
        foreach(var label in places)
        {
            var point=TileRenderer.Ecef(new GeoCamera(label.Longitude,label.Latitude,view.Level),0);
            double x=point.X-origin.X,y=point.Y-origin.Y,z=point.Z-origin.Z;
            double radial=cl*x+sl*y;
            var position=new Vector3((float)(cl*y-sl*x),(float)(cp*z-sp*radial),(float)(cp*radial+sp*z));
            var (east,north)=TerrainExtent.Offset(view,new(label.Longitude,label.Latitude,view.Level));
            int ix=GridIndex(east),iy=GridIndex(-north);
            if(ix<0||iy<0)continue;
            position.Z+=surface.Points[iy*surface.Width+ix].W*scale+30;
            var state=new Vector4(position,0);
            var clip=Vector4.Transform(new Vector4(position,1),matrix);
            if(clip.W<=0||Math.Abs(clip.X)>clip.W||Math.Abs(clip.Y)>clip.W||clip.Z<0||clip.Z>clip.W)continue;
            AddLabel("place:"+label.Name,new(label.Name,new(.90f,.96f,1,1),null,null,default,0,.9f,false),state,state,0,clip,geographic:true);
        }
    }
}
